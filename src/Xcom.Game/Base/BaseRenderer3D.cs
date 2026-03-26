using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Xcom.Engine.Renderer;
using Xcom.Engine.Renderer.Resources;

namespace Xcom.Game.Base;

public sealed class BaseRenderer3D : IDisposable
{
    // ── Shader-Quellcode ──────────────────────────────────────────────────────
    private const string ShaderHlsl = """
        cbuffer PerFrame  : register(b0) { row_major float4x4 viewProj; }
        cbuffer PerObject : register(b1) { row_major float4x4 world; float4 baseColor; }

        Texture2D    wallTex : register(t0);
        SamplerState wallSam : register(s0);

        struct VSIn { float3 pos:POSITION; float3 nrm:NORMAL; float2 uv:TEXCOORD0; float3 tan:TANGENT; };
        struct PSIn { float4 pos:SV_Position; float3 nrm:TEXCOORD0; float2 uv:TEXCOORD1; };

        PSIn VSMain(VSIn i)
        {
            PSIn o;
            float4 wp = mul(float4(i.pos, 1.0), world);
            o.pos = mul(wp, viewProj);
            o.nrm = normalize(mul((float3x3)world, i.nrm));
            o.uv  = i.uv;
            return o;
        }

        float4 PSMain(PSIn i) : SV_Target
        {
            float3 L   = normalize(float3(0.6, 1.0, 0.7));
            float  d   = saturate(dot(normalize(i.nrm), L)) * 0.7 + 0.3;
            float4 tex = wallTex.Sample(wallSam, i.uv);
            return float4(baseColor.rgb * tex.rgb * d, baseColor.a);
        }
        """;

    // ── Konstante-Buffer-Structs ──────────────────────────────────────────────
    [StructLayout(LayoutKind.Sequential)]
    private struct BaseFrameData  { public Matrix4x4 ViewProj; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BaseObjectData { public Matrix4x4 World; public Vector4 BaseColor; }

    // ── Farben ────────────────────────────────────────────────────────────────
    private static readonly Vector4 StoneColor    = new(0.55f, 0.55f, 0.57f, 1f);
    private static readonly Vector4 TopRoomColor  = new(0.05f, 0.14f, 0.06f, 1f);

    // ── D3D-Objekte ───────────────────────────────────────────────────────────
    private readonly ID3D11VertexShader          _vs;
    private readonly ID3D11PixelShader           _ps;
    private readonly ID3D11InputLayout           _layout;
    private readonly ID3D11RasterizerState       _rastState;
    private readonly ID3D11DepthStencilState     _depthState;
    private readonly ID3D11SamplerState          _sampler;
    private readonly ID3D11ShaderResourceView    _wallTexSrv;
    private readonly ID3D11ShaderResourceView    _whiteSrv;
    private readonly ConstantBuffer<BaseFrameData>  _frameCB;
    private readonly ConstantBuffer<BaseObjectData> _objectCB;

    // ── Meshes ────────────────────────────────────────────────────────────────
    private readonly MeshBuffer _facadeMesh   = new();
    private readonly MeshBuffer _topRoomMesh  = new();
    private readonly MeshBuffer _battleMesh   = new();
    private readonly MeshBuffer _towerLMesh   = new();
    private readonly MeshBuffer _towerRMesh   = new();
    private readonly MeshBuffer _roomMesh     = new();
    private readonly MeshBuffer _elevMesh     = new();

    // ── Kamera & Pan ─────────────────────────────────────────────────────────
    private Matrix4x4 _viewProj;
    private float     _lastAspect = -1f;
    private float     _lastPanX   = float.NaN;
    private float     _lastPanY   = float.NaN;
    private float     _lastZoom   = float.NaN;

    // Pan-Offset in Welt-Einheiten (von GameApplication gesteuert)
    public float PanX { get; set; } = 0f;
    public float PanY { get; set; } = 0f;
    public float Zoom { get; set; } = 9f;

    // Kamera-Grenzen (Welt-Einheiten)
    public const float PanXMax =  2.5f;
    public const float PanXMin = -2.5f;
    public const float PanYMax =  1.5f;
    public const float PanYMin = -1.0f;
    public const float ZoomMin =  5f;
    public const float ZoomMax = 14f;

    // ── Screen-Rects (Hit-Test) ───────────────────────────────────────────────
    private readonly (float X, float Y, float W, float H)[,] _screenRects =
        new (float, float, float, float)[BaseData.Cols, BaseData.Rows];

    // ─────────────────────────────────────────────────────────────────────────
    public BaseRenderer3D(ID3D11Device device, ID3D11DeviceContext context,
                          ShaderLibrary shaderLib, string wallTexturePath)
    {
        byte[] vsBytecode = shaderLib.CompileVertexShaderBytecode(ShaderHlsl, "VSMain", "BaseVS");
        _vs = shaderLib.CreateVertexShaderFromBytecode(vsBytecode);
        _ps = shaderLib.CompilePixelShader(ShaderHlsl, "PSMain", "BasePS");

        var inputElements = new[]
        {
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0,  0),
            new InputElementDescription("NORMAL",   0, Format.R32G32B32_Float, 12, 0),
            new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float,    24, 0),
            new InputElementDescription("TANGENT",  0, Format.R32G32B32_Float, 32, 0),
        };
        _layout = device.CreateInputLayout(inputElements, vsBytecode);

        _rastState = device.CreateRasterizerState(new RasterizerDescription
        {
            FillMode              = FillMode.Solid,
            CullMode              = CullMode.Back,
            FrontCounterClockwise = true,
        });
        _depthState = device.CreateDepthStencilState(
            new DepthStencilDescription(true, DepthWriteMask.All, ComparisonFunction.Less));

        _sampler = device.CreateSamplerState(new SamplerDescription
        {
            Filter        = Filter.Anisotropic,
            AddressU      = TextureAddressMode.Wrap,
            AddressV      = TextureAddressMode.Wrap,
            AddressW      = TextureAddressMode.Wrap,
            MaxAnisotropy = 8,
            MinLOD        = 0f,
            MaxLOD        = float.MaxValue,
        });

        _wallTexSrv = TextureLoader.LoadTexture2D(device, context, wallTexturePath);
        _whiteSrv   = TextureLoader.CreateSolidColorTexture(device, 255, 255, 255, 255);

        _frameCB  = new ConstantBuffer<BaseFrameData>(device);
        _objectCB = new ConstantBuffer<BaseObjectData>(device);

        // Meshes hochladen
        var (fv, fi) = BaseMeshBuilder.BuildFacade();
        _facadeMesh.Upload(fv, fi, device);

        var (tv, ti) = BaseMeshBuilder.BuildTopRooms();
        _topRoomMesh.Upload(tv, ti, device);

        var (bv, bi) = BaseMeshBuilder.BuildBattlements();
        _battleMesh.Upload(bv, bi, device);

        var (lv, li) = BaseMeshBuilder.BuildTower(false);
        _towerLMesh.Upload(lv, li, device);

        var (rv, ri) = BaseMeshBuilder.BuildTower(true);
        _towerRMesh.Upload(rv, ri, device);

        var (roomV, roomI) = BaseMeshBuilder.BuildRoomTemplate();
        _roomMesh.Upload(roomV, roomI, device);

        var (elevV, elevI) = BaseMeshBuilder.BuildElevatorTemplate();
        _elevMesh.Upload(elevV, elevI, device);
    }

    // ── Öffentliche Methoden ──────────────────────────────────────────────────

    public void Draw(ID3D11DeviceContext ctx, int screenW, int screenH,
                     BaseData data, int hovCol, int hovRow)
    {
        float aspect = (float)screenW / screenH;
        if (MathF.Abs(aspect - _lastAspect) > 0.001f ||
            MathF.Abs(PanX  - _lastPanX)   > 0.0001f ||
            MathF.Abs(PanY  - _lastPanY)   > 0.0001f ||
            MathF.Abs(Zoom  - _lastZoom)   > 0.0001f)
        {
            _lastAspect = aspect;
            _lastPanX   = PanX;
            _lastPanY   = PanY;
            _lastZoom   = Zoom;
            RebuildViewProj(aspect);
            UpdateScreenRects(screenW, screenH);
        }

        // Pipeline setzen
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.IASetInputLayout(_layout);
        ctx.VSSetShader(_vs);
        ctx.PSSetShader(_ps);
        ctx.RSSetState(_rastState);
        ctx.OMSetDepthStencilState(_depthState, 0u);

        // Frame-CB
        var fd = new BaseFrameData { ViewProj = _viewProj };
        _frameCB.Update(fd, ctx);
        _frameCB.VSBind(ctx, 0u);

        // ── Stein-Teile (mit Fels-Textur) ────────────────────────────────────
        ctx.PSSetShaderResource(0u, _wallTexSrv);
        ctx.PSSetSampler(0u, _sampler);
        DrawMesh(ctx, _facadeMesh,  Matrix4x4.Identity, StoneColor);
        DrawMesh(ctx, _battleMesh,  Matrix4x4.Identity, StoneColor);
        DrawMesh(ctx, _towerLMesh,  Matrix4x4.Identity, StoneColor);
        DrawMesh(ctx, _towerRMesh,  Matrix4x4.Identity, StoneColor);

        // ── 3 feste Top-Räume (weiße Textur = Farbe pur) ─────────────────────
        ctx.PSSetShaderResource(0u, _whiteSrv);
        DrawMesh(ctx, _topRoomMesh, Matrix4x4.Identity, TopRoomColor);

        // ── Gitter-Zellen (weiße Textur = Farbe pur) ─────────────────────────
        ctx.PSSetShaderResource(0u, _whiteSrv);
        for (int c = 0; c < BaseData.Cols; c++)
        for (int r = 0; r < BaseData.Rows; r++)
        {
            var room    = data.Rooms[c, r];
            bool isElev = c == BaseData.ElevatorCol;
            bool isHov  = c == hovCol && r == hovRow;
            Vector4 col = RoomColor(room, isElev);
            if (isHov) col *= 1.45f;
            col.W = 1f;

            var world = Matrix4x4.CreateTranslation(
                BaseMeshBuilder.ColCenter(c),
                BaseMeshBuilder.RowCenter(r),
                0f);

            DrawMesh(ctx, isElev ? _elevMesh : _roomMesh, world, col);
        }
    }

    public (int Col, int Row) HitTest(int mx, int my)
    {
        for (int c = 0; c < BaseData.Cols; c++)
        for (int r = 0; r < BaseData.Rows; r++)
        {
            var (x, y, w, h) = _screenRects[c, r];
            if (mx >= x && mx < x + w && my >= y && my < y + h)
                return (c, r);
        }
        return (-1, -1);
    }

    public (float X, float Y, float W, float H)[,] GetRoomScreenRects() => _screenRects;

    public void Dispose()
    {
        _facadeMesh.Dispose();
        _topRoomMesh.Dispose();
        _battleMesh.Dispose();
        _towerLMesh.Dispose();
        _towerRMesh.Dispose();
        _roomMesh.Dispose();
        _elevMesh.Dispose();
        _frameCB.Dispose();
        _objectCB.Dispose();
        _layout.Dispose();
        _rastState.Dispose();
        _depthState.Dispose();
        _sampler.Dispose();
        _wallTexSrv.Dispose();
        _whiteSrv.Dispose();
        // _vs und _ps werden von ShaderLibrary verwaltet
    }

    // ── Private Hilfsmethoden ─────────────────────────────────────────────────

    private void DrawMesh(ID3D11DeviceContext ctx, MeshBuffer mesh, Matrix4x4 world, Vector4 color)
    {
        var od = new BaseObjectData { World = world, BaseColor = color };
        _objectCB.Update(od, ctx);
        _objectCB.VSBind(ctx, 1u);
        _objectCB.PSBind(ctx, 1u);
        mesh.Draw(ctx);
    }

    private void RebuildViewProj(float aspect)
    {
        var camPos = new Vector3(PanX,  2.6f + PanY, Zoom);
        var target = new Vector3(PanX,  1.9f + PanY, 0f);
        Matrix4x4 view = Matrix4x4.CreateLookAt(camPos, target, Vector3.UnitY);
        Matrix4x4 proj = Matrix4x4.CreatePerspectiveFieldOfView(
            MathF.PI / 5.14f, aspect, 0.1f, 100f);
        _viewProj = view * proj;
    }

    private void UpdateScreenRects(int screenW, int screenH)
    {
        for (int c = 0; c < BaseData.Cols; c++)
        for (int r = 0; r < BaseData.Rows; r++)
        {
            float minSx = float.MaxValue, minSy = float.MaxValue;
            float maxSx = float.MinValue, maxSy = float.MinValue;

            Span<Vector3> corners =
            [
                new(BaseMeshBuilder.ColLeft(c),  BaseMeshBuilder.RowBottom(r), 0f),
                new(BaseMeshBuilder.ColRight(c), BaseMeshBuilder.RowBottom(r), 0f),
                new(BaseMeshBuilder.ColRight(c), BaseMeshBuilder.RowTop(r),    0f),
                new(BaseMeshBuilder.ColLeft(c),  BaseMeshBuilder.RowTop(r),    0f),
            ];

            foreach (var p in corners)
            {
                var clip = Vector4.Transform(new Vector4(p, 1f), _viewProj);
                if (clip.W == 0f) continue;
                float ndcX = clip.X / clip.W;
                float ndcY = clip.Y / clip.W;
                float sx = (ndcX + 1f) * 0.5f * screenW;
                float sy = (1f - ndcY) * 0.5f * screenH;
                if (sx < minSx) minSx = sx;
                if (sy < minSy) minSy = sy;
                if (sx > maxSx) maxSx = sx;
                if (sy > maxSy) maxSy = sy;
            }

            _screenRects[c, r] = (minSx, minSy, maxSx - minSx, maxSy - minSy);
        }
    }

    private static Vector4 RoomColor(BaseRoom room, bool isElevator) =>
        (isElevator, room) switch
        {
            (true,  { IsCleared: true })               => new(0.12f, 0.10f, 0.06f, 1f), // Aufzug offen
            (true,  { TurnsRemaining: > 0 })           => new(0.10f, 0.05f, 0.02f, 1f), // Aufzug wird geräumt
            (true,  _)                                 => new(0.07f, 0.04f, 0.02f, 1f), // Aufzug Schutt
            (false, { IsCleared: false, TurnsRemaining: > 0 }) => new(0.10f, 0.05f, 0.02f, 1f), // wird geräumt
            (false, { IsCleared: false })              => new(0.08f, 0.05f, 0.03f, 1f), // Schutt
            (false, { IsUnderConstr: true })           => new(0.12f, 0.07f, 0.00f, 1f), // im Bau
            (false, { IsComplete: true })              => new(0.04f, 0.06f, 0.14f, 1f), // gebaut
            _                                          => new(0.04f, 0.04f, 0.08f, 1f), // leer/verfügbar
        };
}
