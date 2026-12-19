using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using EmptyDemo.ViewModels;
using HelixToolkit.SharpDX;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;

namespace EmptyDemo.Views;

public partial class PointCloudView : UserControl
{
    private const double ClickMoveThresholdDip = 5.0;

    private PointCloudViewModel? _subscribedVm;
    private TopLevel? _topLevel;
    private Point? _leftButtonDownPos;

    public PointCloudView()
    {
        InitializeComponent();

        viewport.AddHandler(PointerPressedEvent, OnViewportPointerPressed, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        viewport.AddHandler(PointerReleasedEvent, OnViewportPointerReleased, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        viewport.SizeChanged += OnViewportSizeChanged;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        UnsubscribeViewModel();

        if (DataContext is PointCloudViewModel vm)
        {
            _subscribedVm = vm;
            vm.ZoomExtentsRequested += OnZoomExtentsRequested;
            vm.RenderRequested += OnRenderRequested;
            if (IsAttachedToVisualTree())
            {
                SyncDpiAndSize();
                vm.SetActive(true);
            }
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel is not null)
        {
            _topLevel.ScalingChanged += OnTopLevelScalingChanged;
        }

        SyncDpiAndSize();
        _subscribedVm?.SetActive(true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _subscribedVm?.SetActive(false);

        if (_topLevel is not null)
        {
            _topLevel.ScalingChanged -= OnTopLevelScalingChanged;
            _topLevel = null;
        }

        _leftButtonDownPos = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void UnsubscribeViewModel()
    {
        if (_subscribedVm is not null)
        {
            _subscribedVm.ZoomExtentsRequested -= OnZoomExtentsRequested;
            _subscribedVm.RenderRequested -= OnRenderRequested;
            _subscribedVm = null;
        }
    }

    private void OnZoomExtentsRequested(object? sender, EventArgs e)
    {
        if (viewport.RenderHost is not null)
        {
            viewport.ZoomExtents(150);
            viewport.InvalidateRender();
        }
    }

    private void OnRenderRequested(object? sender, EventArgs e)
    {
        viewport.InvalidateRender();
    }

    private void OnTopLevelScalingChanged(object? sender, EventArgs e)
    {
        SyncDpiAndSize();
    }

    private void OnViewportSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        SyncDpiAndSize();
    }

    private void SyncDpiAndSize()
    {
        var scale = (_topLevel ?? TopLevel.GetTopLevel(this))?.RenderScaling ?? 1.0;
        if (scale <= 0)
        {
            scale = 1.0;
        }

        if (Math.Abs(viewport.DpiScale - scale) > 1e-4)
        {
            viewport.DpiScale = scale;
            viewport.InvalidateRender();
        }

        _subscribedVm?.UpdateViewportMetrics(scale, viewport.Bounds.Width, viewport.Bounds.Height);
    }

    private void OnViewportPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(viewport);
        if (point.Properties.IsLeftButtonPressed && e.KeyModifiers == KeyModifiers.None)
        {
            _leftButtonDownPos = point.Position;
        }
        else
        {
            _leftButtonDownPos = null;
        }
    }

    private void OnViewportPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_leftButtonDownPos is null || e.InitialPressMouseButton != MouseButton.Left)
        {
            return;
        }

        var downPos = _leftButtonDownPos.Value;
        _leftButtonDownPos = null;

        if (DataContext is not PointCloudViewModel vm || vm.PointGeometry is null)
        {
            return;
        }

        var upPos = e.GetPosition(viewport);
        var dx = upPos.X - downPos.X;
        var dy = upPos.Y - downPos.Y;
        if (dx * dx + dy * dy > ClickMoveThresholdDip * ClickMoveThresholdDip)
        {
            return;
        }

        var hits = new List<HitTestResult>();
        var sw = Stopwatch.StartNew();
        viewport.FindHits(new Vector2((float)upPos.X, (float)upPos.Y), ref hits);
        sw.Stop();
        var pickMs = sw.Elapsed.TotalMilliseconds;

        var hit = hits.FirstOrDefault(h =>
            h.IsValid &&
            (ReferenceEquals(h.ModelHit, pointCloudModel) || ReferenceEquals(h.Geometry, vm.PointGeometry)));

        if (hit is not null)
        {
            var index = hit.Tag is int idx ? idx : hit.IndiceStartLocation;
            vm.SetHitResult(index, hit.PointHit, upPos, pickMs);
        }
        else
        {
            vm.ClearHitResult(upPos, pickMs);
        }
    }

    private bool IsAttachedToVisualTree() => TopLevel.GetTopLevel(this) is not null;
}
