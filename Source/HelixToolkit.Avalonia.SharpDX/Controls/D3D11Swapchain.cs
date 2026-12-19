using Avalonia;
using Avalonia.Rendering.Composition;
using SharpDX.Direct3D11;
using D3DDevice = SharpDX.Direct3D11.Device;

namespace HelixToolkit.Avalonia.SharpDX.Controls;

internal sealed class D3D11Swapchain : IDisposable
{
    private const int MaxImages = 3;

    private readonly D3DDevice _device;
    private readonly ICompositionGpuInterop _interop;
    private readonly CompositionDrawingSurface _target;
    private readonly List<D3D11SwapchainImage> _pendingImages = new();

    private PixelSize _size;
    private D3D11SwapchainImage? _currentImage;

    public D3D11Swapchain(D3DDevice device, ICompositionGpuInterop interop, CompositionDrawingSurface target)
    {
        _device = device;
        _interop = interop;
        _target = target;
    }

    public RenderTargetView? RenderTargetView => _currentImage?.RenderTargetView;

    public Texture2D? Texture => _currentImage?.Texture;

    public void Dispose()
    {
        _size = default;
        _currentImage?.Dispose();
        _currentImage = null;

        foreach (var image in _pendingImages)
        {
            image.Dispose();
        }
        _pendingImages.Clear();
    }

    public void Resize(PixelSize size)
    {
        Dispose();
        _size = size;
    }

    public bool BeginDraw(PixelSize size)
    {
        if (_size != size)
        {
            Resize(size);
        }

        if (_currentImage is not null)
        {
            return true;
        }

        // Prune faulted images and recycle any completed image without blocking the UI thread.
        for (var i = _pendingImages.Count - 1; i >= 0; i--)
        {
            var candidate = _pendingImages[i];
            if (candidate.IsFaulted || candidate.Size != size)
            {
                _pendingImages.RemoveAt(i);
                candidate.Dispose();
                continue;
            }

            if (!candidate.IsPending && candidate.BeginDraw())
            {
                _pendingImages.RemoveAt(i);
                _currentImage = candidate;
                return true;
            }
        }

        if (_pendingImages.Count >= MaxImages)
        {
            return false;
        }

        var created = new D3D11SwapchainImage(_device, size, _interop, _target);
        if (!created.BeginDraw())
        {
            created.Dispose();
            return false;
        }

        _currentImage = created;
        return true;
    }

    public void EndDraw()
    {
        if (_currentImage is null)
        {
            return;
        }

        var image = _currentImage;
        _currentImage = null;
        image.EndDraw();
        _pendingImages.Add(image);
    }
}
