using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace Xcom.Engine.Renderer;

/// <summary>
/// DXGI flip-model swap chain with a back-buffer render target and depth buffer.
/// Supports resize for window size changes.
/// </summary>
public sealed class GameSwapChain : IDisposable
{
    private readonly RenderDevice _device;
    private IDXGISwapChain1 _swapChain = null!;
    private ID3D11RenderTargetView _rtv = null!;
    private ID3D11Texture2D _depthTexture = null!;
    private ID3D11DepthStencilView _dsv = null!;

    public ID3D11RenderTargetView RenderTargetView => _rtv;
    public ID3D11DepthStencilView DepthStencilView => _dsv;
    public int Width { get; private set; }
    public int Height { get; private set; }

    public GameSwapChain(RenderDevice device, Platform.Win32Window window)
    {
        _device = device;
        Width = window.Width;
        Height = window.Height;

        CreateSwapChain(window.Handle, window.Width, window.Height);
        CreateTargets();
    }

    private void CreateSwapChain(IntPtr hwnd, int width, int height)
    {
        using var dxgiDevice = _device.Device.QueryInterface<IDXGIDevice1>();
        using var dxgiAdapter = dxgiDevice.GetParent<IDXGIAdapter>();
        using var dxgiFactory = dxgiAdapter.GetParent<IDXGIFactory2>();

        var desc = new SwapChainDescription1
        {
            Width = (uint)width,
            Height = (uint)height,
            Format = Format.B8G8R8A8_UNorm,
            Stereo = false,
            SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Usage.RenderTargetOutput,
            BufferCount = 2,
            Scaling = Scaling.None,
            SwapEffect = SwapEffect.FlipDiscard,
            AlphaMode = AlphaMode.Unspecified,
            Flags = SwapChainFlags.None,
        };

        _swapChain = dxgiFactory.CreateSwapChainForHwnd(
            _device.Device,
            hwnd,
            desc,
            null,
            null);

        dxgiFactory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAltEnter);
    }

    private void CreateTargets()
    {
        CreateRtv();
        CreateDsv();
    }

    private void CreateRtv()
    {
        using var backBuffer = _swapChain.GetBuffer<ID3D11Texture2D>(0);
        _rtv = _device.Device.CreateRenderTargetView(backBuffer, null);
    }

    private void CreateDsv()
    {
        var depthDesc = new Texture2DDescription(
            Format.D24_UNorm_S8_UInt,
            (uint)Width,
            (uint)Height,
            1,
            1,
            BindFlags.DepthStencil,
            ResourceUsage.Default,
            CpuAccessFlags.None,
            1,
            0,
            ResourceOptionFlags.None);

        _depthTexture = _device.Device.CreateTexture2D(depthDesc, Array.Empty<SubresourceData>());
        _dsv = _device.Device.CreateDepthStencilView(_depthTexture, null);
    }

    /// <summary>Called when the window is resized.</summary>
    public void Resize(int newWidth, int newHeight)
    {
        if (newWidth == Width && newHeight == Height) return;

        _device.Context.ClearState();
        DisposeTargets();

        _swapChain.ResizeBuffers(0u, (uint)newWidth, (uint)newHeight, Format.Unknown, SwapChainFlags.None);

        Width = newWidth;
        Height = newHeight;

        CreateTargets();
    }

    /// <summary>Clear the back buffer and depth buffer.</summary>
    public void Clear(Color4 color)
    {
        _device.Context.ClearRenderTargetView(_rtv, color);
        _device.Context.ClearDepthStencilView(_dsv, DepthStencilClearFlags.Depth | DepthStencilClearFlags.Stencil, 1.0f, 0);
    }

    /// <summary>Bind the back buffer and depth buffer as active targets.</summary>
    public void Bind()
    {
        _device.Context.OMSetRenderTargets(_rtv, _dsv);
    }

    /// <summary>Present the frame. syncInterval=1 enables vsync.</summary>
    public void Present(int syncInterval = 1)
    {
        _swapChain.Present((uint)syncInterval, PresentFlags.None);
    }

    public void Dispose()
    {
        DisposeTargets();
        _swapChain.Dispose();
    }

    private void DisposeTargets()
    {
        _dsv?.Dispose();
        _depthTexture?.Dispose();
        _rtv?.Dispose();
    }
}
