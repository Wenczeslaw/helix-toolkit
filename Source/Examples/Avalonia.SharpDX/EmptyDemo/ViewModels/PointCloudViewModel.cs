using Avalonia;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HelixToolkit;
using HelixToolkit.Avalonia.SharpDX;
using HelixToolkit.Geometry;
using HelixToolkit.Maths;
using HelixToolkit.SharpDX;
using HelixToolkit.SharpDX.Model;
using System;
using System.Diagnostics;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using MeshGeometry3D = HelixToolkit.SharpDX.MeshGeometry3D;

namespace EmptyDemo.ViewModels;

public readonly record struct PointCloudBuildResult(
    int BatchNumber,
    int PointCount,
    PointGeometry3D Geometry,
    double BuildMs,
    double OctreeMs);

public sealed partial class PointCloudViewModel : ViewModelBase, IDisposable
{
    public const int TargetPointCount = 600_000;
    public const int AutoRefreshIntervalSeconds = 12;

    private const int GridWidth = 1000;
    private const int GridHeight = 600;

    private readonly DispatcherTimer _refreshTimer;
    private readonly object _cancelLock = new();
    private CancellationTokenSource? _pendingCts;
    private bool _isActive;
    private bool _isDisposed;
    private bool _hasCompletedInitialLoad;
    private int _nextBatchNumber;

    public EffectsManager EffectsManager { get; }

    public Camera Camera { get; }

    public Vector3 KeyLightDirection { get; } = Vector3.Normalize(new Vector3(-1f, -1f, -1.2f));

    public MeshGeometry3D HighlightSphereGeometry { get; }

    public PointGeometry3D HighlightPointGeometry { get; }

    public PhongMaterial HighlightMaterial { get; }

    public event EventHandler? ZoomExtentsRequested;

    public event EventHandler? RenderRequested;

    [ObservableProperty]
    private PointGeometry3D? _pointGeometry;

    [ObservableProperty]
    private double _pointSize = 2.0;

    [ObservableProperty]
    private Size _pointSizeValue = new(2.0, 2.0);

    [ObservableProperty]
    private double _hitTestThickness = 6.0;

    [ObservableProperty]
    private bool _autoRefreshEnabled = true;

    [ObservableProperty]
    private bool _isGenerating;

    [ObservableProperty]
    private int _pointCount;

    [ObservableProperty]
    private int _batchNumber;

    [ObservableProperty]
    private double _buildMs;

    [ObservableProperty]
    private double _octreeMs;

    [ObservableProperty]
    private double _uiSwapMs;

    [ObservableProperty]
    private string _statusText = "正在后台初始化 60 万点云...";

    [ObservableProperty]
    private double _dpiScale = 1.0;

    [ObservableProperty]
    private string _dpiScaleText = "1.00 (100%)";

    [ObservableProperty]
    private string _viewportSizeText = "-";

    [ObservableProperty]
    private bool _highlightVisible;

    [ObservableProperty]
    private Matrix4x4 _highlightTransform = Matrix4x4.Identity;

    [ObservableProperty]
    private string _hitIndexText = "未命中";

    [ObservableProperty]
    private string _hitPositionText = "-";

    [ObservableProperty]
    private string _screenPositionText = "-";

    [ObservableProperty]
    private string _pickDurationText = "-";

    public PointCloudViewModel()
    {
        EffectsManager = new DefaultEffectsManager();
        Camera = new PerspectiveCamera
        {
            Position = new Vector3(0f, -135f, 92f),
            LookDirection = new Vector3(0f, 135f, -88f),
            UpDirection = new Vector3(0f, 0f, 1f),
            NearPlaneDistance = 0.5,
            FarPlaneDistance = 2000,
        };

        var sphereBuilder = new MeshBuilder(false, false);
        sphereBuilder.AddSphere(Vector3.Zero, 0.85f, 20, 14);
        HighlightSphereGeometry = sphereBuilder.ToMeshGeometry3D();

        HighlightPointGeometry = new PointGeometry3D
        {
            Positions = new Vector3Collection { Vector3.Zero },
            Colors = new Color4Collection { new Color4(1.0f, 0.92f, 0.15f, 1.0f) },
        };
        HighlightPointGeometry.UpdateBounds();

        HighlightMaterial = new PhongMaterial
        {
            DiffuseColor = new Color4(1.0f, 0.22f, 0.08f, 1.0f),
            AmbientColor = new Color4(0.6f, 0.12f, 0.04f, 1.0f),
            EmissiveColor = new Color4(0.95f, 0.25f, 0.05f, 1.0f),
            SpecularColor = new Color4(1.0f, 0.95f, 0.8f, 1.0f),
            SpecularShininess = 40f,
        };

        _refreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(AutoRefreshIntervalSeconds),
        };
        _refreshTimer.Tick += OnRefreshTimerTick;
    }

    partial void OnPointSizeChanged(double value)
    {
        var clamped = Math.Clamp(value, 1.0, 12.0);
        PointSizeValue = new Size(clamped, clamped);
    }

    partial void OnAutoRefreshEnabledChanged(bool value)
    {
        UpdateTimerState();
        if (!IsGenerating)
        {
            StatusText = value
                ? $"已开启自动刷新（每 {AutoRefreshIntervalSeconds} 秒），空闲时按需渲染。"
                : "已暂停自动刷新，空闲时按需渲染。";
        }
    }

    public void SetActive(bool isActive)
    {
        if (_isDisposed)
        {
            return;
        }

        _isActive = isActive;
        UpdateTimerState();

        if (isActive && !_hasCompletedInitialLoad && !IsGenerating)
        {
            _ = RefreshInternalAsync();
        }
    }

    public void UpdateViewportMetrics(double dpiScale, double logicalWidth, double logicalHeight)
    {
        var safeScale = dpiScale > 0 ? dpiScale : 1.0;
        DpiScale = safeScale;
        DpiScaleText = $"{safeScale:F2} ({safeScale * 100:F0}%)";

        if (logicalWidth > 0 && logicalHeight > 0)
        {
            var pxW = (int)Math.Round(logicalWidth * safeScale);
            var pxH = (int)Math.Round(logicalHeight * safeScale);
            ViewportSizeText = $"{logicalWidth:F0} × {logicalHeight:F0} DIP ({pxW} × {pxH} px)";
        }
        else
        {
            ViewportSizeText = "-";
        }
    }

    public void SetHitResult(int pointIndex, Vector3 worldPosition, Point screenPosition, double pickMs)
    {
        HighlightTransform = Matrix4x4.CreateTranslation(worldPosition);
        HighlightVisible = true;
        HitIndexText = $"#{pointIndex:N0}";
        HitPositionText = $"({worldPosition.X:F3}, {worldPosition.Y:F3}, {worldPosition.Z:F3})";
        ScreenPositionText = $"({screenPosition.X:F1}, {screenPosition.Y:F1}) DIP";
        PickDurationText = $"{pickMs:F2} ms";
        StatusText = $"已拾取点 #{pointIndex:N0}（FindHits 耗时 {pickMs:F2} ms）。";
        RenderRequested?.Invoke(this, EventArgs.Empty);
    }

    public void ClearHitResult(Point screenPosition, double pickMs)
    {
        HighlightVisible = false;
        HitIndexText = "未命中";
        HitPositionText = "-";
        ScreenPositionText = $"({screenPosition.X:F1}, {screenPosition.Y:F1}) DIP";
        PickDurationText = $"{pickMs:F2} ms";
        StatusText = $"未命中点云（FindHits 耗时 {pickMs:F2} ms），可尝试增大点大小或拾取容差。";
        RenderRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task RefreshNowAsync()
    {
        if (_isDisposed)
        {
            return;
        }

        if (_refreshTimer.IsEnabled)
        {
            // Restart countdown so auto-refresh stays spaced after a manual trigger.
            _refreshTimer.Stop();
            _refreshTimer.Start();
        }

        await RefreshInternalAsync();
    }

    [RelayCommand]
    private void ZoomExtents()
    {
        ZoomExtentsRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnRefreshTimerTick(object? sender, EventArgs e)
    {
        if (_isDisposed || !_isActive || !AutoRefreshEnabled || IsGenerating)
        {
            return;
        }

        _ = RefreshInternalAsync();
    }

    private void UpdateTimerState()
    {
        if (_isActive && AutoRefreshEnabled && !_isDisposed)
        {
            if (!_refreshTimer.IsEnabled)
            {
                _refreshTimer.Start();
            }
        }
        else if (_refreshTimer.IsEnabled)
        {
            _refreshTimer.Stop();
        }
    }

    private async Task RefreshInternalAsync()
    {
        CancellationTokenSource cts;
        int batch;
        lock (_cancelLock)
        {
            if (_isDisposed)
            {
                return;
            }

            _pendingCts?.Cancel();
            _pendingCts?.Dispose();
            cts = new CancellationTokenSource();
            _pendingCts = cts;
            batch = ++_nextBatchNumber;
        }

        var token = cts.Token;
        IsGenerating = true;
        StatusText = $"正在后台生成批次 #{batch}（{TargetPointCount:N0} 点 + 八叉树）...";

        try
        {
            var result = await Task.Run(
                () => GeneratePointCloud(batch, GridWidth, GridHeight, token),
                token);

            if (token.IsCancellationRequested || _isDisposed)
            {
                result.Geometry.ClearOctree();
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested || _isDisposed)
                {
                    result.Geometry.ClearOctree();
                    return;
                }

                var oldGeometry = PointGeometry;
                var swapSw = Stopwatch.StartNew();
                PointGeometry = result.Geometry;
                swapSw.Stop();

                if (oldGeometry is not null)
                {
                    // Release the largest managed structure (octree index array + octants)
                    // once the new geometry has replaced it.
                    oldGeometry.ClearOctree();
                }

                PointCount = result.PointCount;
                BatchNumber = result.BatchNumber;
                BuildMs = result.BuildMs;
                OctreeMs = result.OctreeMs;
                UiSwapMs = swapSw.Elapsed.TotalMilliseconds;
                StatusText =
                    $"批次 #{result.BatchNumber} 已就绪：{result.PointCount:N0} 点（构造 {result.BuildMs:F1} ms / 八叉树 {result.OctreeMs:F1} ms / 替换 {UiSwapMs:F2} ms）。";

                if (!_hasCompletedInitialLoad)
                {
                    _hasCompletedInitialLoad = true;
                    ZoomExtentsRequested?.Invoke(this, EventArgs.Empty);
                }
                else
                {
                    RenderRequested?.Invoke(this, EventArgs.Empty);
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer refresh request or view disposal.
        }
        catch (Exception ex)
        {
            StatusText = $"点云生成失败：{ex.Message}";
        }
        finally
        {
            bool isCurrent;
            lock (_cancelLock)
            {
                isCurrent = ReferenceEquals(_pendingCts, cts);
                if (isCurrent)
                {
                    _pendingCts = null;
                }
            }

            cts.Dispose();
            if (isCurrent && !_isDisposed)
            {
                IsGenerating = false;
            }
        }
    }

    public static PointCloudBuildResult GeneratePointCloud(
        int batchNumber,
        int gridWidth = GridWidth,
        int gridHeight = GridHeight,
        CancellationToken cancellationToken = default)
    {
        var count = checked(gridWidth * gridHeight);
        var buildSw = Stopwatch.StartNew();

        var positions = new Vector3Collection(count);
        var colors = new Color4Collection(count);

        const float width = 120f;
        const float height = 72f;
        const float halfW = width * 0.5f;
        const float halfH = height * 0.5f;
        const float minZ = -8.0f;
        const float maxZ = 22.0f;
        const float invZSpan = 1.0f / (maxZ - minZ);

        var dx = width / (gridWidth - 1);
        var dy = height / (gridHeight - 1);
        var phase = batchNumber * 0.85f;
        var bossShiftX = MathF.Sin(batchNumber * 0.6f) * 8.0f;
        var bossShiftY = MathF.Cos(batchNumber * 0.45f) * 4.5f;
        var batchSeed = unchecked((uint)(batchNumber * 747796405));

        for (var iy = 0; iy < gridHeight; iy++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var y = -halfH + iy * dy;
            var ny = y / halfH; // [-1, 1]
            var onBorderY = iy < 5 || iy >= gridHeight - 5;

            for (var ix = 0; ix < gridWidth; ix++)
            {
                var x = -halfW + ix * dx;
                var nx = x / halfW; // [-1, 1]

                // Base warped surface with traveling waves so refreshes are immediately visible.
                var r = MathF.Sqrt(nx * nx * 1.4f + ny * ny);
                var z = MathF.Sin(nx * 5.2f + phase) * MathF.Cos(ny * 4.0f - phase * 0.7f) * 3.8f
                        + MathF.Sin(r * 9.0f - phase * 1.3f) * 2.2f;

                // Raised rectangular workpiece plateau on the left side.
                var inLeftBoss = x > -46f && x < -12f && y > -20f && y < 20f;
                if (inLeftBoss)
                {
                    var edgeX = MathF.Min(x - (-46f), -12f - x);
                    var edgeY = MathF.Min(y - (-20f), 20f - y);
                    var bevel = System.Math.Clamp(MathF.Min(edgeX, edgeY) * 0.35f, 0f, 1f);
                    z += 7.5f * bevel;
                }

                // Cylindrical dome shifting slightly between refreshes.
                var dxDome = x - (20f + bossShiftX);
                var dyDome = y - bossShiftY;
                var distDomeSq = dxDome * dxDome + dyDome * dyDome;
                if (distDomeSq < 289f) // radius 17
                {
                    var t = 1f - distDomeSq / 289f;
                    z += 11.5f * MathF.Sqrt(t);
                }

                // Machined circular recess on the upper-center.
                var dxHole = x - 0f;
                var dyHole = y - 16f;
                var distHoleSq = dxHole * dxHole + dyHole * dyHole;
                if (distHoleSq < 100f) // radius 10
                {
                    z -= 5.0f * (1f - distHoleSq / 100f);
                }

                // Crisp elevated frame rim along the outer boundary.
                if (onBorderY || ix < 5 || ix >= gridWidth - 5)
                {
                    z += 4.5f;
                }

                // Subtle deterministic scan noise.
                var h = unchecked((uint)(iy * gridWidth + ix) * 1664525u + batchSeed + 1013904223u);
                h ^= h >> 15;
                var jitter = ((h & 0x3FFu) / 1023.0f - 0.5f) * 0.14f;
                z += jitter;

                positions.Add(new Vector3(x, y, z));

                var norm = System.Math.Clamp((z - minZ) * invZSpan, 0f, 1f);
                colors.Add(EvaluatePseudoColor(norm));
            }
        }

        var geometry = new PointGeometry3D
        {
            Positions = positions,
            Colors = colors,
        };
        geometry.UpdateBounds();
        buildSw.Stop();

        cancellationToken.ThrowIfCancellationRequested();

        var octreeSw = Stopwatch.StartNew();
        geometry.UpdateOctree(force: true);
        octreeSw.Stop();

        return new PointCloudBuildResult(
            batchNumber,
            count,
            geometry,
            buildSw.Elapsed.TotalMilliseconds,
            octreeSw.Elapsed.TotalMilliseconds);
    }

    private static Color4 EvaluatePseudoColor(float t)
    {
        // Blue -> Cyan -> Green -> Yellow -> Red
        float r, g, b;
        if (t < 0.25f)
        {
            var k = t * 4f;
            r = 0.08f;
            g = 0.20f + 0.80f * k;
            b = 0.95f;
        }
        else if (t < 0.5f)
        {
            var k = (t - 0.25f) * 4f;
            r = 0.08f + 0.12f * k;
            g = 1.0f;
            b = 0.95f * (1f - k) + 0.15f * k;
        }
        else if (t < 0.75f)
        {
            var k = (t - 0.5f) * 4f;
            r = 0.20f + 0.80f * k;
            g = 1.0f - 0.08f * k;
            b = 0.15f * (1f - k);
        }
        else
        {
            var k = (t - 0.75f) * 4f;
            r = 1.0f;
            g = 0.92f * (1f - k) + 0.15f * k;
            b = 0.08f * k;
        }

        return new Color4(r, g, b, 1.0f);
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _isActive = false;
        _refreshTimer.Stop();
        _refreshTimer.Tick -= OnRefreshTimerTick;

        lock (_cancelLock)
        {
            _pendingCts?.Cancel();
            _pendingCts?.Dispose();
            _pendingCts = null;
        }

        PointGeometry?.ClearOctree();
        HighlightSphereGeometry.ClearOctree();
        HighlightPointGeometry.ClearOctree();
        EffectsManager.Dispose();
    }
}
