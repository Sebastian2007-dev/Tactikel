using System.Runtime.InteropServices;
using ImageMagick;
using ImageMagick.Drawing;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Xcom.Engine.Renderer.Resources;

/// <summary>D3D11 texture + dimensions produced from a text render.</summary>
public readonly struct TextSrv : IDisposable
{
    public readonly ID3D11ShaderResourceView Srv;
    public readonly int Width;
    public readonly int Height;

    public TextSrv(ID3D11ShaderResourceView srv, int width, int height)
    {
        Srv    = srv;
        Width  = width;
        Height = height;
    }

    public void Dispose() => Srv?.Dispose();
}

/// <summary>
/// Renders text via Magick.NET into immutable D3D11 textures.
/// Uses the same vertical-flip convention as <see cref="TextureLoader"/> so
/// UV (0,0) is at the top-left of the rendered image.
/// </summary>
public static class TextRenderer
{
    /// <summary>Renders text auto-sized to fit, on a transparent background.</summary>
    public static TextSrv RenderText(
        ID3D11Device device,
        string       text,
        string       fontPath,
        double       fontSize,
        MagickColor  textColor,
        int          paddingX = 16,
        int          paddingY = 8)
    {
        using var probe = new MagickImage(MagickColors.Transparent, 1, 1);
        probe.Settings.Font           = fontPath;
        probe.Settings.FontPointsize  = fontSize;
        var m = probe.FontTypeMetrics(text)
            ?? throw new InvalidOperationException($"FontTypeMetrics returned null for '{text}'");

        int w = (int)Math.Ceiling(m.TextWidth)  + paddingX * 2;
        int h = (int)Math.Ceiling(m.TextHeight) + paddingY * 2;
        if (w < 1) w = 1;
        if (h < 1) h = 1;

        using var image = new MagickImage(MagickColors.Transparent, (uint)w, (uint)h);
        image.Settings.Font          = fontPath;
        image.Settings.FontPointsize = fontSize;
        image.Settings.FillColor     = textColor;
        image.Annotate(text, Gravity.Center);
        image.Flip();

        return Upload(device, image, w, h);
    }

    /// <summary>
    /// Renders text centered inside a fixed-size image with a solid background and optional border.
    /// </summary>
    public static TextSrv RenderFixed(
        ID3D11Device device,
        string       text,
        string       fontPath,
        double       fontSize,
        MagickColor  textColor,
        MagickColor  bgColor,
        int          width,
        int          height,
        MagickColor? borderColor = null)
    {
        using var image = new MagickImage(bgColor, (uint)width, (uint)height);

        if (borderColor is not null)
        {
            image.Draw(new Drawables()
                .StrokeColor(borderColor)
                .StrokeWidth(1)
                .FillColor(MagickColors.Transparent)
                .Rectangle(0, 0, width - 1, height - 1));
        }

        image.Settings.Font          = fontPath;
        image.Settings.FontPointsize = fontSize;
        image.Settings.FillColor     = textColor;
        image.Annotate(text, Gravity.Center);
        image.Flip();

        return Upload(device, image, width, height);
    }

    private static unsafe TextSrv Upload(ID3D11Device device, MagickImage image, int w, int h)
    {
        byte[] pixels = image.GetPixels().ToByteArray(PixelMapping.RGBA)
            ?? throw new InvalidOperationException("Failed to extract RGBA pixels from text image");

        GCHandle handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            var desc = new Texture2DDescription(
                Format.R8G8B8A8_UNorm,
                (uint)w, (uint)h,
                1, 1,
                BindFlags.ShaderResource,
                ResourceUsage.Immutable,
                CpuAccessFlags.None,
                1, 0,
                ResourceOptionFlags.None);

            var data = new SubresourceData(handle.AddrOfPinnedObject(), (uint)(w * 4), 0u);
            using var tex = device.CreateTexture2D(desc, [data]);
            return new TextSrv(device.CreateShaderResourceView(tex), w, h);
        }
        finally
        {
            handle.Free();
        }
    }
}
