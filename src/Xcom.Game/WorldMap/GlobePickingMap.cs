using System.Numerics;
using System.Runtime.InteropServices;
using ImageMagick;
using ImageMagick.Drawing;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Xcom.Game.WorldMap;

/// <summary>
/// Bakes two textures from GeoJSON polygon data at startup:
///   1. CPU picking array — byte[] where each cell = country ID (0 = ocean)
///   2. GPU border overlay SRV — RGBA white lines on transparent background
///
/// PickCountry() does a fast CPU lookup: normalized sphere hit-point → row/col → ID.
/// </summary>
public sealed class GlobePickingMap : IDisposable
{
    public const int W = 2048;
    public const int H = 1024;

    // CPU: [row * W + col] = country ID byte (0 = ocean)
    private readonly byte[] _pickingArray;

    // GPU: white border lines on transparent, ready to composite over earth texture
    public ID3D11ShaderResourceView BorderOverlaySrv { get; }

    public GlobePickingMap(
        ID3D11Device        device,
        ID3D11DeviceContext ctx,
        IReadOnlyList<CountryInfo> countries)
    {
        var (pickArr, borderBytes) = BakeTextures(countries);
        _pickingArray    = pickArr;
        BorderOverlaySrv = UploadTexture(device, borderBytes);
    }

    /// <summary>
    /// Maps a normalised world-space sphere point (after inverse globe rotation) to a country ID.
    /// Returns 0 if the point is over the ocean or outside any polygon.
    /// </summary>
    public uint PickCountry(Vector3 hitPoint)
    {
        float phi   = MathF.Acos(Math.Clamp(hitPoint.Y, -1f, 1f));
        float theta = MathF.Atan2(-hitPoint.Z, hitPoint.X);
        if (theta < 0) theta += 2 * MathF.PI;

        int row = Math.Clamp((int)(phi   / MathF.PI       * H), 0, H - 1);
        int col = Math.Clamp((int)(theta / (2 * MathF.PI) * W), 0, W - 1);

        return _pickingArray[row * W + col];
    }

    public void Dispose() => BorderOverlaySrv.Dispose();

    // ---- Baking ----

    private static (byte[] pickArr, byte[] borderBytes) BakeTextures(
        IReadOnlyList<CountryInfo> countries)
    {
        // Picking: R channel encodes country ID (1-177, 0=ocean).
        // Linear color space ensures ID bytes round-trip without gamma distortion.
        using var pickImg = new MagickImage(MagickColors.Black, (uint)W, (uint)H);
        pickImg.ColorSpace = ColorSpace.RGB;

        // Border: white lines on transparent background.
        using var borderImg = new MagickImage(MagickColors.Transparent, (uint)W, (uint)H);

        // Semi-transparent white for the border lines
        var borderStroke = new MagickColor("#FFFFFFB0"); // ~69 % opacity

        foreach (var country in countries)
        {
            if (country.Polygons.Count == 0) continue;

            // Encode ID as hex color — #RRGGBB, R = country id byte (1-177)
            byte id = (byte)Math.Clamp((int)country.Id, 1, 255);
            var fillColor = new MagickColor($"#{id:X2}0000");

            foreach (var polygon in country.Polygons)
            {
                if (polygon.Count < 3) continue;

                var points = polygon
                    .Select(p => new PointD(
                        (p.Lon + 180.0) / 360.0 * W,
                        (90.0 - p.Lat)  / 180.0 * H))
                    .ToList();

                // Picking fill — no stroke so polygon edges stay clean
                pickImg.Draw(new Drawables()
                    .FillColor(fillColor)
                    .StrokeColor(MagickColors.None)
                    .StrokeWidth(0)
                    .Polygon(points));

                // Border outline only
                borderImg.Draw(new Drawables()
                    .StrokeColor(borderStroke)
                    .StrokeWidth(1.5)
                    .FillColor(MagickColors.None)
                    .Polygon(points));
            }
        }

        // Extract picking — R channel only (IDs fit in 1 byte)
        byte[] pickRaw = pickImg.GetPixels().ToByteArray(PixelMapping.RGBA)
            ?? throw new InvalidOperationException("Failed to extract picking pixels");
        byte[] pickArr = new byte[W * H];
        for (int i = 0; i < W * H; i++)
            pickArr[i] = pickRaw[i * 4]; // R channel

        // Extract border RGBA — flip to match LoadTexture2D / sphere UV convention
        borderImg.Flip();
        byte[] borderBytes = borderImg.GetPixels().ToByteArray(PixelMapping.RGBA)
            ?? throw new InvalidOperationException("Failed to extract border pixels");

        return (pickArr, borderBytes);
    }

    // ---- GPU upload ----

    private static ID3D11ShaderResourceView UploadTexture(
        ID3D11Device device, byte[] rgba)
    {
        var desc = new Texture2DDescription(
            Format.R8G8B8A8_UNorm,
            (uint)W, (uint)H,
            1, 1,
            BindFlags.ShaderResource,
            ResourceUsage.Immutable,
            CpuAccessFlags.None,
            1, 0,
            ResourceOptionFlags.None);

        GCHandle handle = GCHandle.Alloc(rgba, GCHandleType.Pinned);
        try
        {
            var subData = new SubresourceData(handle.AddrOfPinnedObject(), (uint)(W * 4), 0u);
            using var tex = device.CreateTexture2D(desc, [subData]);
            return device.CreateShaderResourceView(tex);
        }
        finally
        {
            handle.Free();
        }
    }
}
