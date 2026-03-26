using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using SharpGen.Runtime;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace Xcom.Engine.Renderer.Resources;

/// <summary>
/// Compiles HLSL shaders from source strings and caches the bytecode to disk.
/// Uses Vortice.D3DCompiler.Compiler.Compile internally.
/// </summary>
public sealed class ShaderLibrary : IDisposable
{
    private readonly ID3D11Device      _device;
    private readonly string            _cacheDir;
    private readonly List<IDisposable> _owned = new();

    public ShaderLibrary(ID3D11Device device)
    {
        _device   = device;
        _cacheDir = Path.Combine(AppContext.BaseDirectory, "ShaderCache");
        Directory.CreateDirectory(_cacheDir);
    }

    // ---- Public API ----

    public ID3D11VertexShader CompileVertexShader(string hlslSource, string entryPoint = "VSMain",
        string? debugName = null)
    {
        byte[] bytecode = CompileOrLoad(hlslSource, entryPoint, "vs_5_0", debugName ?? entryPoint);
        var shader = CreateVertexShader(bytecode);
        _owned.Add(shader);
        return shader;
    }

    public ID3D11PixelShader CompilePixelShader(string hlslSource, string entryPoint = "PSMain",
        string? debugName = null)
    {
        byte[] bytecode = CompileOrLoad(hlslSource, entryPoint, "ps_5_0", debugName ?? entryPoint);
        var shader = CreatePixelShader(bytecode);
        _owned.Add(shader);
        return shader;
    }

    public ID3D11ComputeShader CompileComputeShader(string hlslSource, string entryPoint = "CSMain",
        string? debugName = null)
    {
        byte[] bytecode = CompileOrLoad(hlslSource, entryPoint, "cs_5_0", debugName ?? entryPoint);
        var shader = CreateComputeShader(bytecode);
        _owned.Add(shader);
        return shader;
    }

    /// <summary>
    /// Compiles a vertex shader and returns the raw bytecode.
    /// Use when you also need the bytecode for CreateInputLayout.
    /// </summary>
    public byte[] CompileVertexShaderBytecode(string hlslSource, string entryPoint = "VSMain",
        string? debugName = null)
        => CompileOrLoad(hlslSource, entryPoint, "vs_5_0", debugName ?? entryPoint);

    /// <summary>
    /// Creates a vertex shader from pre-compiled bytecode (e.g. from CompileVertexShaderBytecode).
    /// The returned shader is owned by the caller — ShaderLibrary does NOT track it for disposal.
    /// </summary>
    public ID3D11VertexShader CreateVertexShaderFromBytecode(byte[] bytecode)
        => CreateVertexShader(bytecode);

    // ---- Unsafe shader object creation ----

    private unsafe ID3D11VertexShader CreateVertexShader(byte[] bytecode)
    {
        fixed (byte* ptr = bytecode)
            return _device.CreateVertexShader((void*)ptr, new PointerUSize((nuint)bytecode.Length), null);
    }

    private unsafe ID3D11PixelShader CreatePixelShader(byte[] bytecode)
    {
        fixed (byte* ptr = bytecode)
            return _device.CreatePixelShader((void*)ptr, new PointerUSize((nuint)bytecode.Length), null);
    }

    private unsafe ID3D11ComputeShader CreateComputeShader(byte[] bytecode)
    {
        fixed (byte* ptr = bytecode)
            return _device.CreateComputeShader((void*)ptr, new PointerUSize((nuint)bytecode.Length), null);
    }

    // ---- Compilation with disk cache ----

    private byte[] CompileOrLoad(string hlslSource, string entryPoint, string profile, string debugName)
    {
        string cacheKey  = ComputeHash(hlslSource + entryPoint + profile);
        string cachePath = Path.Combine(_cacheDir, $"{SanitizeName(debugName)}_{cacheKey}.fxo");

        if (File.Exists(cachePath))
        {
            Console.WriteLine($"[ShaderLibrary] Cache hit: {debugName} ({profile})");
            return File.ReadAllBytes(cachePath);
        }

        Console.WriteLine($"[ShaderLibrary] Compiling: {debugName} ({profile})");
        byte[] bytecode = Compile(hlslSource, entryPoint, profile, debugName);
        File.WriteAllBytes(cachePath, bytecode);
        return bytecode;
    }

    private static byte[] Compile(string hlslSource, string entryPoint, string profile, string sourceName)
    {
        // Signature: Compile(string source, string entryPoint, string sourceName, string profile,
        //                    out Blob bytecodeBlob, out Blob errorBlob) : Result
        Result result = Compiler.Compile(
            hlslSource,
            entryPoint,
            sourceName,
            profile,
            out Blob? bytecodeBlob,
            out Blob? errorBlob);

        if (result.Failure)
        {
            string errors = BlobToString(errorBlob) ?? "(no error message)";
            errorBlob?.Dispose();
            bytecodeBlob?.Dispose();
            throw new InvalidOperationException(
                $"Shader compilation failed [{sourceName} / {entryPoint} / {profile}]:\n{errors}");
        }

        byte[] bytes = BlobToBytes(bytecodeBlob!);
        bytecodeBlob?.Dispose();
        errorBlob?.Dispose();
        return bytes;
    }

    private static byte[] BlobToBytes(Blob blob)
    {
        nuint size = (nuint)blob.BufferSize;
        var bytes = new byte[(int)size];
        Marshal.Copy(blob.BufferPointer, bytes, 0, (int)size);
        return bytes;
    }

    private static string? BlobToString(Blob? blob)
    {
        if (blob == null) return null;
        nuint size = (nuint)blob.BufferSize;
        var bytes = new byte[(int)size];
        Marshal.Copy(blob.BufferPointer, bytes, 0, (int)size);
        return Encoding.UTF8.GetString(bytes).TrimEnd('\0');
    }

    private static string ComputeHash(string input)
    {
        byte[] hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hashBytes)[..12];
    }

    private static string SanitizeName(string name) =>
        string.Concat(name.Where(c => char.IsLetterOrDigit(c) || c == '_'));

    public void Dispose()
    {
        foreach (var obj in _owned)
            obj.Dispose();
        _owned.Clear();
    }
}
