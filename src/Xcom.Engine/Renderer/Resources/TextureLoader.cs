using System.Runtime.InteropServices;
using ImageMagick;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Xcom.Engine.Renderer.Resources;

public static class TextureLoader
{
    public static unsafe ID3D11ShaderResourceView LoadTexture2D(ID3D11Device device, ID3D11DeviceContext context, string path)
    {
        LoadedPixelData pixelData = Path.GetExtension(path).Equals(".exr", StringComparison.OrdinalIgnoreCase)
            ? LoadExrPixels(path)
            : LoadImageSharpPixels(path);

        GCHandle handle = GCHandle.Alloc(pixelData.Pixels, GCHandleType.Pinned);
        try
        {
            var textureDesc = new Texture2DDescription(
                Format.R8G8B8A8_UNorm,
                (uint)pixelData.Width,
                (uint)pixelData.Height,
                1,
                0,
                BindFlags.ShaderResource | BindFlags.RenderTarget,
                ResourceUsage.Default,
                CpuAccessFlags.None,
                1,
                0,
                ResourceOptionFlags.GenerateMips);

            using ID3D11Texture2D texture = device.CreateTexture2D(textureDesc, Array.Empty<SubresourceData>());
            ID3D11ShaderResourceView srv = device.CreateShaderResourceView(texture);
            context.UpdateSubresource(texture, 0u, null, handle.AddrOfPinnedObject(), (uint)(pixelData.Width * 4), 0u);
            context.GenerateMips(srv);
            return srv;
        }
        finally
        {
            handle.Free();
        }
    }

    public static ID3D11ShaderResourceView CreateSolidColorTexture(ID3D11Device device, byte r, byte g, byte b, byte a = 255)
    {
        Rgba32[] pixels = [new Rgba32(r, g, b, a)];
        GCHandle handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            var textureDesc = new Texture2DDescription(
                Format.R8G8B8A8_UNorm,
                1,
                1,
                1,
                1,
                BindFlags.ShaderResource,
                ResourceUsage.Immutable,
                CpuAccessFlags.None,
                1,
                0,
                ResourceOptionFlags.None);

            var data = new SubresourceData(handle.AddrOfPinnedObject(), 4u, 0u);
            using ID3D11Texture2D texture = device.CreateTexture2D(textureDesc, [data]);
            return device.CreateShaderResourceView(texture);
        }
        finally
        {
            handle.Free();
        }
    }

    private static LoadedPixelData LoadImageSharpPixels(string path)
    {
        using Image<Rgba32> image = Image.Load<Rgba32>(path);
        image.Mutate(ctx => ctx.Flip(FlipMode.Vertical));

        byte[] pixels = new byte[image.Width * image.Height * 4];
        image.CopyPixelDataTo(pixels);
        return new LoadedPixelData(image.Width, image.Height, pixels);
    }

    private static LoadedPixelData LoadExrPixels(string path)
    {
        using var image = new MagickImage(path);
        image.ColorSpace = ColorSpace.sRGB;
        image.Depth = 8;

        byte[] pixels = image.GetPixels().ToByteArray(PixelMapping.RGBA)
            ?? throw new InvalidOperationException($"Failed to extract RGBA pixels from EXR texture '{path}'.");
        return new LoadedPixelData((int)image.Width, (int)image.Height, pixels);
    }

    private readonly record struct LoadedPixelData(int Width, int Height, byte[] Pixels);
}
