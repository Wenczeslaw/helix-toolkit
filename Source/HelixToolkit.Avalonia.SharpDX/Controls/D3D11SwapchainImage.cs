using Avalonia;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using D3DDevice = SharpDX.Direct3D11.Device;
using DxgiResource = SharpDX.DXGI.Resource;

namespace HelixToolkit.Avalonia.SharpDX.Controls;

internal sealed class D3D11SwapchainImage : IDisposable
{
    private const int WaitAbandoned = 0x00000080;

    public PixelSize Size { get; }
    private readonly ICompositionGpuInterop _interop;
    private readonly CompositionDrawingSurface _target;
    private readonly Texture2D _texture;
    private readonly KeyedMutex _mutex;
    private readonly IntPtr _handle;
    private PlatformGraphicsExternalImageProperties _properties;
    private ICompositionImportedGpuImage? _imported;
    private bool _acquired;
    private bool _disposed;

    public Task? LastPresent { get; private set; }
    public bool IsPending => LastPresent is { IsCompleted: false };
    public bool IsFaulted => LastPresent is { IsFaulted: true } or { IsCanceled: true };
    public RenderTargetView RenderTargetView { get; }
    public Texture2D Texture => _texture;

    public D3D11SwapchainImage(D3DDevice device, PixelSize size,
        ICompositionGpuInterop interop,
        CompositionDrawingSurface target)
    {
        Size = size;
        _interop = interop;
        _target = target;

        _texture = new Texture2D(device,
            new Texture2DDescription
            {
                Format = Format.B8G8R8A8_UNorm,
                Width = size.Width,
                Height = size.Height,
                ArraySize = 1,
                MipLevels = 1,
                SampleDescription = new SampleDescription { Count = 1, Quality = 0 },
                CpuAccessFlags = CpuAccessFlags.None,
                OptionFlags = ResourceOptionFlags.SharedKeyedmutex,
                BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource
            });

        _mutex = _texture.QueryInterface<KeyedMutex>();

        using (var res = _texture.QueryInterface<DxgiResource>())
            _handle = res.SharedHandle;

        _properties = new PlatformGraphicsExternalImageProperties
        {
            Width = size.Width,
            Height = size.Height,
            Format = PlatformGraphicsExternalImageFormat.B8G8R8A8UNorm,
            TopLeftOrigin = true
        };

        RenderTargetView = new RenderTargetView(device, _texture);
    }

    public bool BeginDraw()
    {
        // Use a non-blocking acquire so the UI thread never stalls waiting for the
        // compositor to finish reading this shared texture (which would otherwise block
        // the composition batch commit and cause 1000ms WAIT_TIMEOUT deadlocks).
        var rc = _mutex.Acquire(0, 0);
        _acquired = rc.Code == 0 || rc.Code == WaitAbandoned;
        return _acquired;
    }

    public void EndDraw()
    {
        if (!_acquired)
        {
            return;
        }

        _acquired = false;
        try
        {
            _mutex.Release(1);
            _imported ??= _interop.ImportImage(
                new PlatformHandle(_handle, KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureGlobalSharedHandle),
                _properties);
            LastPresent = _target.UpdateWithKeyedMutexAsync(_imported, 1, 0);
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_acquired)
        {
            _acquired = false;
            try
            {
                _mutex.Release(0);
            }
            catch
            {
            }
        }

        // Never block the UI thread waiting for an in-flight compositor present.
        // Defer GPU resource release until LastPresent finishes to avoid both
        // UI/compositor deadlocks and use-after-free on the shared texture.
        var present = LastPresent;
        if (present is not null && !present.IsCompleted)
        {
            _ = present.ContinueWith(_ => ReleaseResources(), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return;
        }

        ReleaseResources();
    }

    private void ReleaseResources()
    {
        if (_imported is not null)
        {
            // Server-side dispose of the imported GPU image; Avalonia marshals this to
            // the render thread. Leaving it to the GC would dispose GPU resources on
            // the finalizer thread (AvaloniaUI/Avalonia#21865).
            _ = _imported.DisposeAsync();
            _imported = null;
        }

        RenderTargetView.Dispose();
        _mutex.Dispose();
        _texture.Dispose();
    }
}
