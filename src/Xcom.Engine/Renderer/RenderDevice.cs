using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Xcom.Engine.Renderer;

/// <summary>
/// Owns the ID3D11Device and immediate context.
/// All other renderer types receive a reference to this.
/// </summary>
public sealed class RenderDevice : IDisposable
{
    public ID3D11Device        Device  { get; private set; }
    public ID3D11DeviceContext Context { get; private set; }
    public FeatureLevel        FeatureLevel { get; private set; }

    public RenderDevice()
    {
        var featureLevels = new[]
        {
            FeatureLevel.Level_11_1,
            FeatureLevel.Level_11_0,
        };

        DeviceCreationFlags flags = DeviceCreationFlags.BgraSupport;

        // Try to enable the D3D11 debug layer in debug builds.
        // Requires "Graphics Tools" optional Windows feature — fall back silently if missing.
#if DEBUG
        var debugResult = D3D11.D3D11CreateDevice(
            null, DriverType.Hardware,
            flags | DeviceCreationFlags.Debug,
            featureLevels,
            out ID3D11Device  debugDevice,
            out FeatureLevel  debugFeatureLevel,
            out ID3D11DeviceContext debugContext);

        if (debugResult.Success)
        {
            Device = debugDevice; Context = debugContext; FeatureLevel = debugFeatureLevel;
            Console.WriteLine($"[RenderDevice] Debug device. Feature level: {debugFeatureLevel}");
            return;
        }

        Console.WriteLine("[RenderDevice] Debug layer unavailable (install 'Graphics Tools' optional feature). Falling back to release device.");
#endif

        var result = D3D11.D3D11CreateDevice(
            adapter       : null,
            driverType    : DriverType.Hardware,
            flags         : flags,
            featureLevels : featureLevels,
            out ID3D11Device  device,
            out FeatureLevel  featureLevel,
            out ID3D11DeviceContext context);

        if (result.Failure)
            throw new InvalidOperationException($"D3D11CreateDevice failed: {result}");

        Device       = device;
        Context      = context;
        FeatureLevel = featureLevel;

        Console.WriteLine($"[RenderDevice] D3D11 device created. Feature level: {featureLevel}");
    }

    public void Dispose()
    {
        Context.Dispose();
        Device.Dispose();
    }
}
