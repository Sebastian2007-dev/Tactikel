using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Xcom.Engine.Platform;
using Xcom.Engine.Renderer;
using Xcom.Engine.Renderer.Resources;
using Xcom.Engine.Scene;
using Xcom.Game.MapGen;
using Xcom.Game.UI;
using Xcom.Game.Save;
using Xcom.Game.WorldMap;
using Xcom.Game.Base;
using ObjLoader = Xcom.Engine.Renderer.Resources.ObjLoader;

namespace Xcom.Game;

[StructLayout(LayoutKind.Sequential)]
struct PerFrameData
{
    public Matrix4x4 ViewProj;
}

[StructLayout(LayoutKind.Sequential)]
struct PerObjectData
{
    public Matrix4x4 World;
    public Vector4 Color;
}

[StructLayout(LayoutKind.Sequential)]
struct SkyFrameData
{
    public Matrix4x4 InverseViewProjection;
    public Vector4 CameraPosition;
}

[StructLayout(LayoutKind.Sequential)]
struct GlobeParamsData
{
    public Vector3 SunDir;
    public float   CloudUvOffsetU;   // Wolken-UV-Versatz für Zeit-Sprint
    public Vector3 CameraPos;        // Kameraposition in World-Space für korrekte Specular
    public float   Pad;
}

[StructLayout(LayoutKind.Sequential)]
struct InstanceData
{
    public Matrix4x4 World;  // 64 bytes
    public Vector4   Color;  // 16 bytes — Gesamt: 80 bytes
}

public sealed partial class GameApplication : IDisposable
{
    private static readonly string AssetsRoot = Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory,
        "..", "..", "..", "..", "..",
        "assets"));

    private static readonly string TerrainDiffuseTexturePath = Path.Combine(
        AssetsRoot, "tactical", "textures", "tarain", "forrest_ground", "textures", "forrest_ground_01_diff_4k.jpg");
    private static readonly string SkyTextureDirectory = Path.Combine(
        AssetsRoot, "tactical", "textures", "skybox");

    // Foliage-Meshes (OBJ, exportiert aus Blender mit Forward=-Z, Up=Y)
    private static readonly string TreeObjPath     = Path.Combine(
        AssetsRoot, "tactical", "models", "foliage", "tree_small", "tree_small_02_4k.obj");
    private static readonly string BoulderObjPath  = Path.Combine(
        AssetsRoot, "tactical", "models", "foliage", "stone", "namaqualand_boulder_05_4k.obj");

    // Foliage-Texturen (Diffuse)
    private static readonly string TreeDiffusePath    = Path.Combine(
        AssetsRoot, "tactical", "models", "foliage", "tree_small", "textures", "tree_small_02_diff_4k.jpg");
    private static readonly string BoulderDiffusePath = Path.Combine(
        AssetsRoot, "tactical", "models", "foliage", "stone", "textures", "namaqualand_boulder_05_diff_4k.jpg");
    private static readonly string EarthDayPath    = Path.Combine(AssetsRoot, "tactical", "textures", "earth", "8k_earth_daymap.jpg");
    private static readonly string EarthNightPath  = Path.Combine(AssetsRoot, "tactical", "textures", "earth", "8k_earth_nightmap.jpg");
    private static readonly string EarthCloudsPath = Path.Combine(AssetsRoot, "tactical", "textures", "earth", "8k_earth_clouds.jpg");
    private static readonly string EarthSpecPath   = Path.Combine(AssetsRoot, "tactical", "textures", "earth", "8k_earth_specular_map.tif");
    private static readonly string GeoJsonPath = Path.Combine(
        AssetsRoot, "data", "ne_110m_admin_0_countries.geojson");
    private static readonly string CountryDataPath = Path.Combine(
        AssetsRoot, "data", "country_data.json");

    private const int EnemyMoveStepBudget = 4;
    private const int MoveStepsPerAction = 4;
    private const float EnemyActionDelay = 0.35f;
    private const int TerrainWidth = 64;
    private const int TerrainHeight = 64;
    private const float TerrainUvTiling = 0.12f;
    private const float ShootButtonWidth = 112f;
    private const float ShootButtonHeight = 112f;
    private const float ShootButtonBottomMargin = 28f;
    private const float UiDepth = 0.5f;
    private const float GlobeRadius = 3.5f;
    private const float GlobeDefaultLongitudeDeg = 15f;
    private const float GlobeDefaultLatitudeDeg = 50f;
    private const float GlobePitchLimit = MathF.PI * 0.49f;

    private static readonly Quaternion GlobeDefaultRotation =
        CreateGlobeRotation(GlobeDefaultLongitudeDeg, GlobeDefaultLatitudeDeg);

    private Win32Window _window = null!;
    private RenderDevice _device = null!;
    private GameSwapChain _swapChain = null!;
    private ShaderLibrary _shaderLib = null!;
    private GameLoop _loop = null!;
    private InputSystem _input = null!;

    private Camera _camera = new();
    private TacticalGrid _grid = null!;
    private MapData? _mapData;
    private List<SceneObject> _staticSceneObjects = [];
    private List<SceneObject> _overlayObjects = [];
    private List<SceneObject> _uiObjects = [];
    private HashSet<GridCoord> _blockedCells = [];
    private List<Unit> _units = [];
    private Unit? _selectedUnit;
    private GridCoord? _hoveredCell;
    private GridCoord? _selectedCell;
    private List<GridCoord> _previewPath = [];
    private TurnPhase _turnPhase = TurnPhase.Player;
    private float _enemyActionDelayTimer;
    private bool _isShootMode;

    private ID3D11VertexShader? _vs;
    private ID3D11PixelShader? _ps;
    private ID3D11VertexShader? _skyVs;
    private ID3D11PixelShader? _skyPs;
    private ID3D11InputLayout? _inputLayout;
    private ID3D11RasterizerState? _rasterizerState;
    private ID3D11RasterizerState? _skyRasterizerState;
    private ID3D11RasterizerState? _uiRasterizerState;   // CW front-face für ortho-UI
    private ID3D11DepthStencilState? _worldDepthState;
    private ID3D11DepthStencilState? _overlayDepthState;
    private ID3D11SamplerState? _terrainSampler;
    private ID3D11ShaderResourceView? _whiteTextureSrv;
    private ID3D11ShaderResourceView? _terrainTextureSrv;
    private ID3D11ShaderResourceView? _skyTextureSrv;
    private ConstantBuffer<PerFrameData>? _perFrameCB;
    private ConstantBuffer<PerObjectData>? _perObjectCB;
    private ConstantBuffer<SkyFrameData>? _skyFrameCB;
    private MeshBuffer _cubeMesh    = new();
    private MeshBuffer _globeMesh   = new();
    private MeshBuffer _treeMesh    = new();
    private MeshBuffer _boulderMesh = new();
    private MeshBuffer _terrainMesh = new();
    private bool _hasTerrainMesh;
    private bool _hasTreeMesh;
    private bool _hasBoulderMesh;

    private ID3D11ShaderResourceView? _treeDiffuseSrv;
    private ID3D11ShaderResourceView? _boulderDiffuseSrv;
    private ID3D11ShaderResourceView? _earthDaySrv;
    private ID3D11ShaderResourceView? _earthNightSrv;
    private ID3D11ShaderResourceView? _earthCloudsSrv;
    private ID3D11ShaderResourceView? _earthSpecSrv;
    private ConstantBuffer<GlobeParamsData>? _globeParamsCB;

    private enum AppState { StartScreen, WorldMap, InGame, MissionVictory, MissionDefeat, PauseMenu, SaveScreen, LoadScreen, BaseView }

    // 2-D unlit shader (Startbildschirm + UI ohne Beleuchtung)
    private ID3D11VertexShader? _ui2dVs;
    private ID3D11PixelShader?  _ui2dPs;

    // Startbildschirm
    private AppState   _appState = AppState.StartScreen;
    private string     _fontBold  = "";
    private StartScreen? _startScreen;

    // Pause / Speichern / Laden
    private AppState       _pauseReturnState;
    private PauseScreen?   _pauseScreen;
    private SaveLoadScreen? _saveLoadScreen;
    private readonly List<(Matrix4x4 World, Vector4 Color, ID3D11ShaderResourceView? Srv)>
        _overlayScreenElements = [];
    private readonly Xcom.Game.Save.SaveManager _saveManager = new();

    // Basis-Verwaltung
    private readonly BaseData _baseData = new();
    private BaseScreen?       _baseScreen;
    private BaseRenderer3D?   _baseRenderer3D;
    private float             _basePanX  = 0f;
    private float             _basePanY  = 0f;
    private float             _baseZoom  = 9f;
    private int               _lastBaseTurnDay = 0;  // Spieltag beim letzten AdvanceTurn
    private readonly List<(Matrix4x4 World, Vector4 Color, ID3D11ShaderResourceView? Srv)>
        _baseScreenElements = [];

    // Aktive Mission-Kontext (für Save/Load)
    private Xcom.Game.MapGen.MissionContext? _currentMissionContext;

    // Kampf-Ergebnis-Overlay
    private TextSrv? _victoryOverlaySrv;
    private TextSrv? _defeatOverlaySrv;
    private TextSrv? _victoryHintSrv;
    private TextSrv? _defeatHintSrv;
    private readonly List<(Matrix4x4 World, Vector4 Color, ID3D11ShaderResourceView? Srv)>
        _startScreenElements = [];

    // Strategische Weltkarte
    private WorldMapScreen?  _worldMapScreen;
    private WorldMapManager? _worldMapManager;
    private WorldMapData?    _worldMapData;
    private readonly List<(Matrix4x4 World, Vector4 Color, ID3D11ShaderResourceView? Srv)>
        _worldMapElements = [];

    // Globus-Kamera-State
    // Startet mit Europa zentriert (lon=10°E, lat=50°N).
    // Rotationsachse = P × (0,0,-1) mit P = Kugelvektor für 10°E/50°N;
    // Winkel = acos(P · (0,0,-1)) ≈ 83.6° ≈ 1.459 rad.
    private Quaternion _globeRotation = GlobeDefaultRotation;
    private float      _globeYaw;
    private float      _globePitch;
    private float      _globeCamDist   = 5f;
    private int        _globeDragLastX;
    private int        _globeDragLastY;

    // ── Zeit-System ─────────────────────────────────────────────────────────────
    // _gameWorldSec zählt Spielwelt-Sekunden (1 Spieltag = 86 400 Spielwelt-s).
    // Pro Echtzeit-Sekunde bei 1x läuft die Uhr um 86400/RealSecsPerDay vor.
    // Space togglet Sprint (SprintTimeScale×).
    //
    // Sonne: sub-solar Längengrad aus Tageszeit → noon = 0°E, midnight = 180°E
    // Uhr: GameStartDate + TimeSpan.FromSeconds(_gameWorldSec)
    private const double RealSecsPerDay  = 86400.0; // 1x Tempo: Echtzeit (kaum Bewegung)
    private const float  SprintTimeScale = 8640f;  // Sprint: 1 Spieltag = 10 Echtsekunden

    private float  _timeScale    = 1f;
    private double _gameWorldSec = 0.0;   // Spielwelt-Sekunden seit GameStartDate
    private bool   _timeSprintOn = false;

    private float _sunLongitudeDeg = 0f;
    private float _cloudUvOffsetU  = 0f;

    // Globus-Picking + Ländergrenzen
    private ID3D11VertexShader? _globeVs;
    private ID3D11PixelShader?  _globePs;
    private GlobePickingMap?    _globePickingMap;
    private CountryDatabase?    _countryDb;
    private uint                _selectedCountryId;
    private Matrix4x4           _globeViewProj;
    private bool                _globeLmbWasDown;
    private bool                _globeIsDragging;
    private int                 _globeClickOriginX;
    private int                 _globeClickOriginY;

    // Auto-Rotation + Mission-Spawn
    private Quaternion          _globeBaseRotation    = GlobeDefaultRotation;
    private Quaternion?         _globeRotationTarget  = null;
    private readonly List<ActiveMission> _activeMissions = new();
    private ActiveMission?      _selectedMission;
    private double              _missionCooldownGameSec  = 0.0;           // verbleibende Cooldown-Zeit in Spielsekunden
    private const double        MissionAvgInterval       = 5  * 86400.0; // Ø 5 Spieltage zwischen Missionen
    private const double        MissionCooldownInterval  = 25 * 86400.0; // Ø 25 Spieltage während Cooldown
    private const double        MissionCooldownDuration  = 7  * 86400.0; // 7 Spieltage Cooldown nach Einsatz
    private const int           MaxActiveMissions     = 3;
    private const float         AutoRotateSpeed       = 1.5f;

    // Instanced rendering — ein Draw Call pro Mesh-Typ
    private ID3D11VertexShader?  _instancedVs;
    private ID3D11PixelShader?   _instancedPs;
    private ID3D11InputLayout?   _instancedInputLayout;
    private ID3D11Buffer?        _cubeInstanceBuffer;
    private ID3D11Buffer?        _treeInstanceBuffer;
    private ID3D11Buffer?        _boulderInstanceBuffer;
    private int                  _cubeInstanceCount;
    private int                  _treeInstanceCount;
    private int                  _boulderInstanceCount;

    private const string MeshShaderHlsl = """
        cbuffer PerFrame  : register(b0) { row_major float4x4 viewProj; }
        cbuffer PerObject : register(b1) { row_major float4x4 world; float4 baseColor; }

        struct VSIn  { float3 pos : POSITION; float3 nrm : NORMAL; float2 uv : TEXCOORD0; float3 tan : TANGENT; };
        struct PSIn  { float4 pos : SV_Position; float3 nrm : TEXCOORD0; float3 wpos : TEXCOORD1; float2 uv : TEXCOORD2; };
        Texture2D albedoTex : register(t0);
        SamplerState terrainSampler : register(s0);

        PSIn VSMain(VSIn i) {
            PSIn o;
            float4 wp  = mul(float4(i.pos, 1.0f), world);
            o.pos  = mul(wp, viewProj);
            o.wpos = wp.xyz;
            o.nrm  = normalize(mul(i.nrm, (float3x3)world));
            o.uv   = i.uv;
            return o;
        }

        float4 PSMain(PSIn i) : SV_Target {
            float3 n       = normalize(i.nrm);
            float3 sunDir  = normalize(float3(0.6f, 1.0f, 0.4f));
            float  ndotl   = saturate(dot(n, sunDir));
            float3 tex     = albedoTex.Sample(terrainSampler, i.uv).rgb;
            float3 col     = (baseColor.rgb * tex) * (0.25f + ndotl * 0.75f);
            float  top     = pow(saturate(dot(n, float3(0, 1, 0))), 4.0f) * 0.10f;
            return float4(col + top, 1.0f);
        }
        """;

    private const string InstancedMeshShaderHlsl = """
        cbuffer PerFrame : register(b0) { row_major float4x4 viewProj; }

        struct VSIn {
            float3 pos    : POSITION;
            float3 nrm    : NORMAL;
            float2 uv     : TEXCOORD0;
            float3 tan    : TANGENT;
            float4 iWld0  : INST_WORLD0;
            float4 iWld1  : INST_WORLD1;
            float4 iWld2  : INST_WORLD2;
            float4 iWld3  : INST_WORLD3;
            float4 iColor : INST_COLOR;
        };
        struct PSIn {
            float4 pos   : SV_Position;
            float3 nrm   : TEXCOORD0;
            float2 uv    : TEXCOORD1;
            float4 color : TEXCOORD2;
        };

        Texture2D albedoTex : register(t0);
        SamplerState terrainSampler : register(s0);

        PSIn VSMain(VSIn i) {
            float4x4 world = float4x4(i.iWld0, i.iWld1, i.iWld2, i.iWld3);
            float4 wp = mul(float4(i.pos, 1.0f), world);
            PSIn o;
            o.pos   = mul(wp, viewProj);
            o.nrm   = normalize(mul(i.nrm, (float3x3)world));
            o.uv    = i.uv;
            o.color = i.iColor;
            return o;
        }

        float4 PSMain(PSIn i) : SV_Target {
            float3 n      = normalize(i.nrm);
            float3 sunDir = normalize(float3(0.6f, 1.0f, 0.4f));
            float  ndotl  = saturate(dot(n, sunDir));
            float3 tex    = albedoTex.Sample(terrainSampler, i.uv).rgb;
            float3 col    = (i.color.rgb * tex) * (0.25f + ndotl * 0.75f);
            float  top    = pow(saturate(dot(n, float3(0, 1, 0))), 4.0f) * 0.10f;
            return float4(col + top, 1.0f);
        }
        """;

    private const string Ui2dShaderHlsl = """
        cbuffer PerFrame  : register(b0) { row_major float4x4 viewProj; }
        cbuffer PerObject : register(b1) { row_major float4x4 world; float4 baseColor; }

        struct VSIn { float3 pos:POSITION; float3 nrm:NORMAL; float2 uv:TEXCOORD0; float3 tan:TANGENT; };
        struct PSIn { float4 pos:SV_Position; float2 uv:TEXCOORD0; float4 col:TEXCOORD1; };

        Texture2D    tex  : register(t0);
        SamplerState samp : register(s0);

        PSIn VSMain(VSIn i) {
            float4 wp = mul(float4(i.pos, 1), world);
            PSIn o;
            o.pos = mul(wp, viewProj);
            o.uv  = i.uv;
            o.col = baseColor;
            return o;
        }

        float4 PSMain(PSIn i) : SV_Target {
            return float4(i.col.rgb * tex.Sample(samp, i.uv).rgb, 1);
        }
        """;

    private const string GlobeShaderHlsl = """
        cbuffer PerFrame    : register(b0) { row_major float4x4 viewProj; }
        cbuffer PerObject   : register(b1) { row_major float4x4 world; float4 baseColor; }
        cbuffer GlobeParams : register(b2) {
            float3 sunDir; float cloudUvOffsetU;
            float3 cameraPos; float _pad;
        }

        struct VSIn { float3 pos:POSITION; float3 nrm:NORMAL; float2 uv:TEXCOORD0; float3 tan:TANGENT; };
        struct PSIn {
            float4 pos      : SV_Position;
            float2 uv       : TEXCOORD0;
            float3 worldNrm : TEXCOORD1;
            float3 worldPos : TEXCOORD2;
        };

        Texture2D    dayTex    : register(t0);   // 8k_earth_daymap
        Texture2D    nightTex  : register(t1);   // 8k_earth_nightmap (Stadtlichter)
        Texture2D    cloudTex  : register(t2);   // 8k_earth_clouds
        Texture2D    specTex   : register(t3);   // 8k_earth_specular_map (Ozean=hell, Land=dunkel)
        Texture2D    borderTex : register(t4);   // Ländergrenzen-Overlay
        SamplerState samp      : register(s0);

        PSIn VSMain(VSIn i) {
            PSIn o;
            float4 wp  = mul(float4(i.pos, 1), world);
            o.pos      = mul(wp, viewProj);
            o.uv       = i.uv;
            o.worldNrm = mul(float4(i.nrm, 0), world).xyz;
            o.worldPos = wp.xyz;
            return o;
        }

        float4 PSMain(PSIn i) : SV_Target {
            float3 n     = normalize(i.worldNrm);
            float  ndotl = dot(n, normalize(sunDir));

            // Tag/Nacht-Übergang (weicher Terminator)
            float dayFactor = smoothstep(-0.12, 0.12, ndotl);

            float3 day   = dayTex.Sample(samp, i.uv).rgb;
            float3 night = nightTex.Sample(samp, i.uv).rgb;
            float2 cloudUv = float2(frac(i.uv.x + cloudUvOffsetU), i.uv.y);
            float  cloud = cloudTex.Sample(samp, cloudUv).r;
            float  spec  = specTex.Sample(samp, i.uv).r;

            // Tagseite: diffus beleuchtet, leichtes Ambient
            float  diff    = max(0.0, ndotl);
            float3 dayLit  = day * (diff * 1.2 + 0.04);

            // Wolken über der Tagseite (weiß, abhängig von Sonneneinfallswinkel)
            float cloudMask = cloud * dayFactor;
            float3 dayFinal = lerp(dayLit, float3(1,1,1) * (diff * 1.1 + 0.07), cloudMask);

            // Nachtseite: Stadtlichter nur auf der Schattenseite
            float nightMask = 1.0 - saturate(ndotl * 5.0 + 1.0);
            float3 lights   = night * nightMask * 2.2;

            // Spezieller Glanz (Ozean) auf der Tagseite – echte Kamerarichtung pro Fragment
            float3 viewDir   = normalize(cameraPos - i.worldPos);
            float3 halfVec   = normalize(normalize(sunDir) + viewDir);
            float  specPow   = pow(max(0.0, dot(n, halfVec)), 80.0) * spec * dayFactor * 0.6;

            float3 col = dayFinal + lights + float3(specPow, specPow, specPow);

            // Ländergrenzen-Overlay
            float4 border = borderTex.Sample(samp, i.uv);
            col = lerp(col, border.rgb, border.a * 0.85);

            return float4(col, 1.0);
        }
        """;

    private const string SkyShaderHlsl = """
        cbuffer SkyFrame : register(b0)
        {
            row_major float4x4 inverseViewProjection;
            float4 cameraPosition;
        }

        Texture2D skyTexture : register(t0);
        SamplerState skySampler : register(s0);

        struct VSOut
        {
            float4 pos : SV_Position;
            float2 clipUv  : TEXCOORD0;
        };

        VSOut VSMain(uint vertexId : SV_VertexID)
        {
            VSOut o;
            float2 pos = float2((vertexId << 1) & 2, vertexId & 2);
            o.clipUv = pos * float2(2.0f, -2.0f) + float2(-1.0f, 1.0f);
            o.pos = float4(o.clipUv, 0.0f, 1.0f);
            return o;
        }

        float2 DirectionToEquirectUv(float3 dir)
        {
            const float invTwoPi = 0.15915494f;
            const float invPi = 0.31830989f;
            float2 uv;
            uv.x = atan2(dir.z, dir.x) * invTwoPi + 0.5f;
            uv.y = 0.5f - asin(clamp(dir.y, -1.0f, 1.0f)) * invPi;
            return uv;
        }

        float4 PSMain(VSOut input) : SV_Target
        {
            float4 nearPoint = mul(float4(input.clipUv, 0.0f, 1.0f), inverseViewProjection);
            float3 world = nearPoint.xyz / nearPoint.w;
            float3 dir = normalize(world - cameraPosition.xyz);
            float2 uv = DirectionToEquirectUv(dir);
            float3 color = skyTexture.Sample(skySampler, uv).rgb;
            color *= 1.8f;
            color = color / (1.0f + color);
            color = pow(saturate(color), 1.0f / 2.2f);
            return float4(color, 1.0f);
        }
        """;

    public void Run()
    {
        Initialize();
        _loop.Run(Update, Render);
        Shutdown();
    }

    private void Initialize()
    {
        _window = new Win32Window("Tactikal", 1280, 720);
        _device = new RenderDevice();
        _swapChain = new GameSwapChain(_device, _window);
        _shaderLib = new ShaderLibrary(_device.Device);
        _input = new InputSystem(_window);
        _loop = new GameLoop(_window);
        _grid = new TacticalGrid(TerrainWidth, TerrainHeight, 1f);

        _window.Resized += (w, h) => _swapChain.Resize(w, h);

        byte[] vsBytecode = _shaderLib.CompileVertexShaderBytecode(MeshShaderHlsl, "VSMain", "MeshVS");
        _vs = _shaderLib.CreateVertexShaderFromBytecode(vsBytecode);
        _ps = _shaderLib.CompilePixelShader(MeshShaderHlsl, "PSMain", "MeshPS");
        _skyVs = _shaderLib.CompileVertexShader(SkyShaderHlsl, "VSMain", "SkyVS");
        _skyPs = _shaderLib.CompilePixelShader(SkyShaderHlsl, "PSMain", "SkyPS");

        // 2-D unlit shader (Startbildschirm)
        _ui2dVs = _shaderLib.CompileVertexShader(Ui2dShaderHlsl, "VSMain", "Ui2dVS");
        _ui2dPs = _shaderLib.CompilePixelShader(Ui2dShaderHlsl, "PSMain", "Ui2dPS");

        // Globe shader (Erde + Ländergrenzen-Overlay, zwei Texturen t0/t1)
        byte[] globeVsBytecode = _shaderLib.CompileVertexShaderBytecode(GlobeShaderHlsl, "VSMain", "GlobeVS");
        _globeVs = _shaderLib.CreateVertexShaderFromBytecode(globeVsBytecode);
        _globePs = _shaderLib.CompilePixelShader(GlobeShaderHlsl, "PSMain", "GlobePS");

        // Instanced Shader (ein Draw Call pro Mesh-Typ)
        byte[] instancedVsBytecode = _shaderLib.CompileVertexShaderBytecode(InstancedMeshShaderHlsl, "VSMain", "InstancedMeshVS");
        _instancedVs = _shaderLib.CreateVertexShaderFromBytecode(instancedVsBytecode);
        _instancedPs = _shaderLib.CompilePixelShader(InstancedMeshShaderHlsl, "PSMain", "InstancedMeshPS");

        var inputElements = new[]
        {
            new InputElementDescription("POSITION",   0, Format.R32G32B32_Float, 0,  0),
            new InputElementDescription("NORMAL",     0, Format.R32G32B32_Float, 12, 0),
            new InputElementDescription("TEXCOORD",   0, Format.R32G32_Float,    24, 0),
            new InputElementDescription("TANGENT",    0, Format.R32G32B32_Float, 32, 0),
        };
        _inputLayout = _device.Device.CreateInputLayout(inputElements, vsBytecode);

        // Input Layout für Instanced Shader: Slot 0 = per-Vertex (Vertex struct), Slot 1 = per-Instance (InstanceData)
        // Vertex-Struct: Position(0) Normal(12) TexCoord(24) Tangent(32) — 44 bytes
        // InstanceData:  World[0](0) World[1](16) World[2](32) World[3](48) Color(64) — 80 bytes
        var instancedInputElements = new[]
        {
            new InputElementDescription("POSITION",   0, Format.R32G32B32_Float,     0,  0, InputClassification.PerVertexData,   0),
            new InputElementDescription("NORMAL",     0, Format.R32G32B32_Float,     12, 0, InputClassification.PerVertexData,   0),
            new InputElementDescription("TEXCOORD",   0, Format.R32G32_Float,        24, 0, InputClassification.PerVertexData,   0),
            new InputElementDescription("TANGENT",    0, Format.R32G32B32_Float,     32, 0, InputClassification.PerVertexData,   0),
            new InputElementDescription("INST_WORLD", 0, Format.R32G32B32A32_Float,  0, 1, InputClassification.PerInstanceData, 1),
            new InputElementDescription("INST_WORLD", 1, Format.R32G32B32A32_Float, 16, 1, InputClassification.PerInstanceData, 1),
            new InputElementDescription("INST_WORLD", 2, Format.R32G32B32A32_Float, 32, 1, InputClassification.PerInstanceData, 1),
            new InputElementDescription("INST_WORLD", 3, Format.R32G32B32A32_Float, 48, 1, InputClassification.PerInstanceData, 1),
            new InputElementDescription("INST_COLOR", 0, Format.R32G32B32A32_Float, 64, 1, InputClassification.PerInstanceData, 1),
        };
        _instancedInputLayout = _device.Device.CreateInputLayout(instancedInputElements, instancedVsBytecode);

        _rasterizerState = _device.Device.CreateRasterizerState(new RasterizerDescription
        {
            FillMode = FillMode.Solid,
            CullMode = CullMode.Back,
            FrontCounterClockwise = true,
        });
        _skyRasterizerState = _device.Device.CreateRasterizerState(new RasterizerDescription
        {
            FillMode = FillMode.Solid,
            CullMode = CullMode.None,
            FrontCounterClockwise = true,
        });
        // Die orthographische Projektion kehrt Y um → Wickelreihenfolge invertiert.
        // FrontCCW=false (Standard-D3D: CW=Vorderseite) kompensiert das, damit die +Z-Würfelseite sichtbar ist.
        _uiRasterizerState = _device.Device.CreateRasterizerState(new RasterizerDescription
        {
            FillMode = FillMode.Solid,
            CullMode = CullMode.Back,
            FrontCounterClockwise = false,
        });
        _worldDepthState = _device.Device.CreateDepthStencilState(
            new DepthStencilDescription(true, DepthWriteMask.All, ComparisonFunction.Less));
        _overlayDepthState = _device.Device.CreateDepthStencilState(
            new DepthStencilDescription(false, DepthWriteMask.Zero, ComparisonFunction.Always));
        _terrainSampler = _device.Device.CreateSamplerState(new SamplerDescription
        {
            Filter = Filter.Anisotropic,
            AddressU = TextureAddressMode.Wrap,
            AddressV = TextureAddressMode.Wrap,
            AddressW = TextureAddressMode.Wrap,
            MaxAnisotropy = 8,
            MipLODBias = 0f,
            MinLOD = 0f,
            MaxLOD = float.MaxValue,
        });

        _perFrameCB    = new ConstantBuffer<PerFrameData>(_device.Device);
        _perObjectCB   = new ConstantBuffer<PerObjectData>(_device.Device);
        _skyFrameCB    = new ConstantBuffer<SkyFrameData>(_device.Device);
        _globeParamsCB = new ConstantBuffer<GlobeParamsData>(_device.Device);

        _cubeMesh.Upload(BuildCubeVertices(), BuildCubeIndices(), _device.Device);
        _globeMesh.Upload(BuildSphereVertices(), BuildSphereIndices(), _device.Device);
        _whiteTextureSrv = TextureLoader.CreateSolidColorTexture(_device.Device, 255, 255, 255, 255);
        _terrainTextureSrv = File.Exists(TerrainDiffuseTexturePath)
            ? TextureLoader.LoadTexture2D(_device.Device, _device.Context, TerrainDiffuseTexturePath)
            : _whiteTextureSrv;
        string? skyTexturePath = FindSkyTexturePath();
        _skyTextureSrv = skyTexturePath is not null
            ? TextureLoader.LoadTexture2D(_device.Device, _device.Context, skyTexturePath)
            : _whiteTextureSrv;

        // Foliage-Meshes laden (optional — Fallback auf Würfel wenn OBJ noch nicht exportiert)
        LoadFoliageMesh(TreeObjPath,    ref _treeMesh,    ref _hasTreeMesh);
        LoadFoliageMesh(BoulderObjPath, ref _boulderMesh, ref _hasBoulderMesh);
        _treeDiffuseSrv    = LoadTextureOrFallback(TreeDiffusePath);
        _boulderDiffuseSrv = LoadTextureOrFallback(BoulderDiffusePath);
        _earthDaySrv    = LoadTextureOrFallback(EarthDayPath);
        _earthNightSrv  = LoadTextureOrFallback(EarthNightPath);
        _earthCloudsSrv = LoadTextureOrFallback(EarthCloudsPath);
        _earthSpecSrv   = LoadTextureOrFallback(EarthSpecPath);

        // Länderdatenbank + CPU-Picking + GPU-Ländergrenzen backen (ca. 1-2 s beim ersten Start)
        if (File.Exists(GeoJsonPath))
        {
            _countryDb       = CountryDatabase.Load(GeoJsonPath, CountryDataPath);
            _globePickingMap = new GlobePickingMap(_device.Device, _device.Context, _countryDb.All);
        }

        // Lade eine Debug-Mission vor, damit Ressourcen beim ersten Start bereit sind
        StartNewMission(MissionContext.CreateDebug(BiomeType.Forest, seed: 12345));

        // 2D-UI (Startbildschirm + Weltkarte) erstellen
        _fontBold         = Path.Combine(AssetsRoot, "tactical", "fonts", "roboto", "ttf", "roboto-latin-700-normal.ttf");
        string fontBold   = _fontBold;
        string fontNormal = Path.Combine(AssetsRoot, "tactical", "fonts", "roboto", "ttf", "roboto-latin-400-normal.ttf");
        _startScreen    = new StartScreen(_device.Device, fontBold, fontNormal, _saveManager.HasAnySave());
        _pauseScreen    = new PauseScreen(_device.Device, fontBold);
        _saveLoadScreen = new SaveLoadScreen(_device.Device, fontBold, fontNormal, _saveManager);
        _baseScreen     = new BaseScreen(_device.Device, fontBold, fontNormal, _baseData);
        _baseRenderer3D = new BaseRenderer3D(
            _device.Device, _device.Context, _shaderLib,
            Path.Combine(AssetsRoot, "tactical", "textures", "rock_wall", "textures", "rock_wall_08_diff_4k.jpg"));

        _worldMapManager = new WorldMapManager();
        _worldMapData    = _worldMapManager.Initialize(seed: 42);
        _worldMapScreen  = new WorldMapScreen(_device.Device, _worldMapData, fontBold, fontNormal);

        _appState = AppState.StartScreen;
    }

    private void Update(float dt)
    {
        _input.BeginFrame();

        if (_appState == AppState.StartScreen)
        {
            _input.CaptureMouse = false;
            var action = _startScreen!.Update(_input.MouseX, _input.MouseY, _input.IsKeyJustDown(Keys.MouseLeft));
            if (action == StartScreenAction.NewGame)
                _appState = AppState.WorldMap;
            else if (action == StartScreenAction.Load)
            {
                _pauseReturnState = AppState.StartScreen;
                _saveLoadScreen!.Open(SaveLoadMode.Load);
                _appState = AppState.LoadScreen;
            }
            else if (action == StartScreenAction.Quit)
                _window.RequestClose();
            _input.EndFrame();
            return;
        }

        if (_appState == AppState.WorldMap)
        {
            _input.CaptureMouse = false;

            // Auto-Rotation per Slerp, oder normale Drag-Rotation
            if (_globeRotationTarget is { } rotTarget)
            {
                float step = Math.Min(AutoRotateSpeed * dt, 1f);
                _globeRotation = Quaternion.Slerp(_globeRotation, rotTarget, step);
                float angle = MathF.Acos(Math.Clamp(MathF.Abs(Quaternion.Dot(_globeRotation, rotTarget)), 0f, 1f)) * 2f;
                if (angle < 0.01f)
                {
                    _globeRotation      = rotTarget;
                    _globeBaseRotation  = rotTarget;
                    _globeYaw           = 0f;
                    _globePitch         = 0f;
                    _globeRotationTarget = null;
                }
            }
            else
            {
                _globeRotation = ComposeGlobeRotationFromBase(_globeYaw, _globePitch);
            }

            bool lmbDown        = _input.IsKeyDown(Keys.MouseLeft);
            bool lmbJustReleased = _globeLmbWasDown && !lmbDown;

            if (lmbDown)
            {
                // Merke Startpunkt beim ersten Frame des Drückens
                if (!_globeLmbWasDown)
                {
                    _globeClickOriginX = _input.MouseX;
                    _globeClickOriginY = _input.MouseY;
                    _globeIsDragging   = false;
                }

                // Schwellwert überschritten → jetzt Drag
                int totalDX = _input.MouseX - _globeClickOriginX;
                int totalDY = _input.MouseY - _globeClickOriginY;
                if (MathF.Sqrt(totalDX * totalDX + totalDY * totalDY) > 4f)
                {
                    // Drag bricht laufende Auto-Rotation ab
                    if (!_globeIsDragging && _globeRotationTarget.HasValue)
                    {
                        _globeBaseRotation   = _globeRotation;
                        _globeYaw            = 0f;
                        _globePitch          = 0f;
                        _globeRotationTarget = null;
                    }
                    _globeIsDragging = true;
                }

                if (_globeIsDragging)
                {
                    int dx = _input.MouseX - _globeDragLastX;
                    int dy = _input.MouseY - _globeDragLastY;
                    float speed = 0.001f * (_globeCamDist * _globeCamDist) / (5f * 5f);
                    _globeYaw += dx * speed;
                    _globePitch = Math.Clamp(_globePitch - dy * speed, -GlobePitchLimit, GlobePitchLimit);
                    _globeRotation = ComposeGlobeRotationFromBase(_globeYaw, _globePitch);
                }
            }
            else if (lmbJustReleased && !_globeIsDragging)
            {
                int mx = _input.MouseX, my = _input.MouseY;

                // "Einsatz annehmen"-Button hat höchste Priorität
                if (_selectedMission != null
                    && _worldMapScreen!.IsAcceptMissionClick(mx, my, _swapChain.Height))
                {
                    AcceptMission(_selectedMission);
                    _input.EndFrame();
                    return;
                }

                // Klick ins Mission-Panel (aber nicht auf den Button) → Panel offen lassen
                if (_worldMapScreen!.IsInsideMissionPanel(mx, my, _swapChain.Height))
                {
                    // kein Globus-Picking, keine Deselect-Logik
                }
                else
                {
                    // Dann Mission-Icons prüfen
                    const int IconRadius = 20;
                    var missionClicked = _activeMissions.FirstOrDefault(m =>
                        m.Visible &&
                        MathF.Abs(m.ScreenX - mx) < IconRadius &&
                        MathF.Abs(m.ScreenY - my) < IconRadius);

                    if (missionClicked != null)
                    {
                        _selectedMission   = missionClicked == _selectedMission ? null : missionClicked;
                        _selectedCountryId = 0;
                    }
                    else
                    {
                        _selectedMission = null;
                        if (TryPickGlobe(mx, my, out uint pickedId))
                            _selectedCountryId = pickedId == _selectedCountryId ? 0u : pickedId;
                    }
                }
            }

            _globeLmbWasDown = lmbDown;
            _globeDragLastX  = _input.MouseX;
            _globeDragLastY  = _input.MouseY;

            // Zoom per Mausrad
            _globeCamDist -= _input.MouseScrollDelta * 0.6f;
            _globeCamDist  = Math.Clamp(_globeCamDist, 4.2f, 10f);

            // Zeit-Sprint: Space togglet zwischen Normal und schnell
            if (_input.IsKeyJustDown(Keys.Space))
            {
                _timeSprintOn = !_timeSprintOn;
                _timeScale    = _timeSprintOn ? SprintTimeScale : 1f;
            }

            // Spielzeit antreiben
            // Spielwelt-Zeit vorantreiben: 1 Echtzeit-s = 86400/RealSecsPerDay Spielwelt-s
            _gameWorldSec += dt * _timeScale * (86400.0 / RealSecsPerDay);

            // Sonne: sub-solar Längengrad aus Tageszeit.
            // noon (12:00) → sunGeoLon=0°E → sunLonDeg=180°; midnight → 0°/360°
            double todFraction = (_gameWorldSec % 86400.0) / 86400.0;
            _sunLongitudeDeg = (float)((0.5 - todFraction) * 360.0 + 180.0 + 360.0) % 360f;

            // Wolken: driften westwärts (~0.04 UV pro Spieltag)
            _cloudUvOffsetU = (float)((_gameWorldSec / 86400.0) * 0.04 % 1.0);

            // Basis: einmal pro Spieltag AdvanceTurn
            int currentDay = (int)(_gameWorldSec / 86400.0);
            if (currentDay > _lastBaseTurnDay)
            {
                _lastBaseTurnDay = currentDay;
                _baseData.AdvanceTurn();
                _baseScreen?.Refresh(_baseData);
            }

            // Mission spawnen wenn fällig
            // Poisson-Prozess: jedes Frame kleine Spawn-Chance proportional zur Spielzeit
            double gameSecsDt = dt * _timeScale;
            if (_missionCooldownGameSec > 0)
                _missionCooldownGameSec = Math.Max(0.0, _missionCooldownGameSec - gameSecsDt);

            if (_activeMissions.Count < MaxActiveMissions)
            {
                double avgInterval = _missionCooldownGameSec > 0
                    ? MissionCooldownInterval
                    : MissionAvgInterval;
                if (Random.Shared.NextDouble() < gameSecsDt / avgInterval)
                    TrySpawnMission();
            }

            // B → Basis-Verwaltung
            if (_input.IsKeyJustDown(Keys.B))
            {
                _baseScreen!.Refresh(_baseData);
                _basePanX = 0f; _basePanY = 0f; _baseZoom = 9f;
                _appState = AppState.BaseView;
                _input.EndFrame();
                return;
            }

            // ESC → Pause-Menü
            if (_input.IsKeyJustDown(Keys.Escape))
            {
                _pauseReturnState = AppState.WorldMap;
                _appState = AppState.PauseMenu;
                _input.EndFrame();
                return;
            }

            // Ausgewähltes Land an den WorldMapScreen übergeben
            CountryInfo? sel = _selectedCountryId > 0
                ? _countryDb?.ById.GetValueOrDefault(_selectedCountryId)
                : null;
            _worldMapScreen!.SetSelectedCountry(sel, _countryDb);
            _worldMapScreen.Update(_input.MouseX, _input.MouseY, false, false);
            _input.EndFrame();
            return;
        }

        // Kampfergebnis-Screen: beliebige Taste → zurück zur Weltkarte
        if (_appState is AppState.MissionVictory or AppState.MissionDefeat)
        {
            _input.CaptureMouse = false;
            if (_input.IsKeyJustDown(Keys.MouseLeft) || _input.IsKeyJustDown(Keys.Escape)
                || _input.IsKeyJustDown(Keys.Space)  || _input.IsKeyJustDown(Keys.Enter))
            {
                _baseData.AdvanceTurn();
                _baseScreen?.Refresh(_baseData);
                _appState = AppState.WorldMap;
            }
            _input.EndFrame();
            return;
        }

        // ── Pause-Menü ───────────────────────────────────────────────────────
        if (_appState == AppState.PauseMenu)
        {
            _input.CaptureMouse = false;
            var action = _pauseScreen!.Update(_input.MouseX, _input.MouseY,
                                              _input.IsKeyJustDown(Keys.MouseLeft));
            if (action == PauseScreenAction.Resume || _input.IsKeyJustDown(Keys.Escape))
                _appState = _pauseReturnState;
            else if (action == PauseScreenAction.Save)
            {
                _saveLoadScreen!.Open(SaveLoadMode.Save);
                _appState = AppState.SaveScreen;
            }
            else if (action == PauseScreenAction.Load)
            {
                _saveLoadScreen!.Open(SaveLoadMode.Load);
                _appState = AppState.LoadScreen;
            }
            else if (action == PauseScreenAction.MainMenu)
                _appState = AppState.StartScreen;
            _input.EndFrame();
            return;
        }

        // ── Speichern / Laden ─────────────────────────────────────────────
        if (_appState is AppState.SaveScreen or AppState.LoadScreen)
        {
            _input.CaptureMouse = false;
            var action = _saveLoadScreen!.Update(_input.MouseX, _input.MouseY,
                             _input.IsKeyJustDown(Keys.MouseLeft),
                             out int outSlot, out var outEntry);
            if (action == SaveLoadAction.Back || _input.IsKeyJustDown(Keys.Escape))
            {
                _appState = _pauseReturnState == AppState.StartScreen
                    ? AppState.StartScreen : AppState.PauseMenu;
            }
            else if (action == SaveLoadAction.SaveToSlot && outSlot > 0)
            {
                SaveGame(outSlot);
                _saveLoadScreen.RefreshSlotCards();
            }
            else if (action == SaveLoadAction.LoadEntry && outEntry != null)
                LoadGame(outEntry);
            _input.EndFrame();
            return;
        }

        // ── Basis-Verwaltung ──────────────────────────────────────────────
        if (_appState == AppState.BaseView)
        {
            _input.CaptureMouse = false;

            // Edge-Scrolling (wie Anno)
            const int   EdgeZone  = 80;
            const float PanSpeed  = 4.0f;  // Welt-Einheiten / Sekunde
            int  sw = _swapChain.Width, sh = _swapChain.Height;
            int  mx = _input.MouseX,    my = _input.MouseY;
            float vx = 0f, vy = 0f;
            if (mx < EdgeZone)         vx = -(1f - mx / (float)EdgeZone) * PanSpeed;
            else if (mx > sw - EdgeZone) vx = (1f - (sw - mx) / (float)EdgeZone) * PanSpeed;
            if (my < EdgeZone)         vy =  (1f - my / (float)sh * EdgeZone / (float)EdgeZone) * PanSpeed;
            else if (my > sh - EdgeZone) vy = -(1f - (sh - my) / (float)EdgeZone) * PanSpeed;

            _basePanX = Math.Clamp(_basePanX + vx * dt, BaseRenderer3D.PanXMin, BaseRenderer3D.PanXMax);
            _basePanY = Math.Clamp(_basePanY + vy * dt, BaseRenderer3D.PanYMin, BaseRenderer3D.PanYMax);
            _baseZoom = Math.Clamp(_baseZoom - _input.MouseScrollDelta * 1.0f,
                                   BaseRenderer3D.ZoomMin, BaseRenderer3D.ZoomMax);
            _baseRenderer3D!.PanX = _basePanX;
            _baseRenderer3D.PanY  = _basePanY;
            _baseRenderer3D.Zoom  = _baseZoom;

            bool lmb = _input.IsKeyJustDown(Keys.MouseLeft);
            var (hCol, hRow) = _baseRenderer3D.HitTest(_input.MouseX, _input.MouseY);
            bool roomClick = lmb && hCol >= 0 && !_baseScreen!.IsOverlayOpen;

            var action = _baseScreen!.Update(_input.MouseX, _input.MouseY, lmb,
                             _baseData, hCol, hRow, roomClick,
                             out int bCol, out int bRow, out var facility);

            if (action == BaseScreenAction.Back || _input.IsKeyJustDown(Keys.Escape))
                _appState = AppState.WorldMap;
            else if (action == BaseScreenAction.Build)
            {
                var def = FacilityDefs.Get(facility);
                if (_baseData.Gold >= def.BuildCost)
                {
                    _baseData.Gold -= def.BuildCost;
                    _baseData.Rooms[bCol, bRow].Type           = facility;
                    _baseData.Rooms[bCol, bRow].TurnsRemaining = def.BuildTurns;
                    _baseScreen.Refresh(_baseData);
                }
            }
            else if (action == BaseScreenAction.ClearRoom)
            {
                if (_baseData.Gold >= BaseData.ClearCostGold)
                {
                    _baseData.Gold -= BaseData.ClearCostGold;
                    _baseData.Rooms[bCol, bRow].TurnsRemaining = BaseData.ClearTurns;
                    _baseScreen.Refresh(_baseData);
                }
            }
            _input.EndFrame();
            return;
        }

        // ── Escape aus dem Kampf → Pause-Menü ────────────────────────────
        if (_input.IsKeyJustDown(Keys.Escape))
        {
            _pauseReturnState = AppState.InGame;
            _appState = AppState.PauseMenu;
            _input.EndFrame();
            return;
        }

        if (_attackPresentation is null)
            _camera.Update(_input, dt);
        else
            _input.CaptureMouse = false;

        UpdateHoverState();
        UpdateSelectionAndCommands();
        UpdateUnits(dt);
        UpdateAttackPresentation(dt);
        UpdateTurnState(dt);
        UpdateFloatingPopups(dt);
        BuildOverlayObjects();
        BuildUiObjects();
        UpdateWindowTitle();
        _input.EndFrame();
    }

    private void UpdateHoverState()
    {
        if (_attackPresentation is not null || _turnPhase != TurnPhase.Player || _input.CaptureMouse || IsMouseOverShootButton())
        {
            _hoveredCell = null;
            _previewPath.Clear();
            _attackPreview = null;
            return;
        }

        _hoveredCell = TryPickGroundCell(out GridCoord coord) ? coord : null;

        if (_isShootMode)
        {
            _previewPath.Clear();
            _attackPreview = BuildHoveredAttackPreview();
            return;
        }

        _attackPreview = null;

        if (_selectedUnit is not null && _hoveredCell is GridCoord hovered && !_selectedUnit.IsMoving)
            _previewPath = TrimPathToActionBudget(BuildPath(_selectedUnit.GridPosition, hovered, _selectedUnit), _selectedUnit.Stats.ActionPoints.CurrentActionPoints, _selectedUnit.Stats.Mobility.MoveRange);
        else
            _previewPath.Clear();
    }

    private void UpdateSelectionAndCommands()
    {
        if (_turnPhase != TurnPhase.Player || _attackPresentation is not null)
            return;

        if ((_input.IsKeyJustDown(Keys.Enter) || _input.IsKeyJustDown(Keys.Space)) && !AnyUnitMoving())
        {
            BeginEnemyTurn();
            return;
        }

        if (!_input.IsKeyJustDown(Keys.MouseLeft) || _input.CaptureMouse)
            return;

        if (IsMouseOverShootButton())
        {
            ToggleShootMode();
            return;
        }

        if (_hoveredCell is not GridCoord clickedCell)
            return;

        Unit? clickedUnit = GetUnitAt(clickedCell);
        if (clickedUnit is not null)
        {
            _selectedCell = clickedCell;

            if (clickedUnit.Team == UnitTeam.Player)
            {
                SelectUnit(clickedUnit);
                return;
            }

            if (_isShootMode && _selectedUnit is not null && CanAttackTarget(_selectedUnit, clickedUnit))
            {
                StartAttackPresentation(_selectedUnit, clickedUnit);
                _isShootMode = false;
            }

            return;
        }

        if (_isShootMode)
            return;

        if (_selectedUnit is null || _selectedUnit.IsMoving || _selectedUnit.Stats.ActionPoints.CurrentActionPoints <= 0)
            return;

        List<GridCoord> path = TrimPathToActionBudget(BuildPath(_selectedUnit.GridPosition, clickedCell, _selectedUnit), _selectedUnit.Stats.ActionPoints.CurrentActionPoints, _selectedUnit.Stats.Mobility.MoveRange);
        if (path.Count <= 1)
        {
            _selectedCell = clickedCell;
            return;
        }

        int steps = path.Count - 1;
        int actionCost = Math.Max(1, (int)MathF.Ceiling(steps / (float)_selectedUnit.Stats.Mobility.MoveRange));
        if (!_selectedUnit.Stats.ActionPoints.TrySpend(actionCost))
            return;
        _selectedUnit.MovePath.Clear();
        foreach (GridCoord step in path.Skip(1))
            _selectedUnit.MovePath.Enqueue(step);

        _selectedCell = clickedCell;
    }

    private void UpdateUnits(float dt)
    {
        foreach (Unit unit in _units.ToList())
        {
            if (!unit.IsMoving)
                continue;

            GridCoord nextCoord = unit.MovePath.Peek();
            Vector3 targetWorld = GetUnitWorldPosition(nextCoord);

            // Measure horizontal-only distance so vertical terrain changes don't
            // affect movement speed or arrival detection.
            float dx = targetWorld.X - unit.WorldPosition.X;
            float dz = targetWorld.Z - unit.WorldPosition.Z;
            float flatDist = MathF.Sqrt(dx * dx + dz * dz);
            float maxStep = unit.Stats.Mobility.MoveSpeed * dt;

            Vector3 newPos;
            if (flatDist <= maxStep || flatDist <= 0.001f)
            {
                // Snap to exact cell position (height from grid)
                newPos = targetWorld;
                unit.GridPosition = nextCoord;
                unit.MovePath.Dequeue();
            }
            else
            {
                // Move horizontally, then snap Y to terrain surface
                float scale = maxStep / flatDist;
                float newX = unit.WorldPosition.X + dx * scale;
                float newZ = unit.WorldPosition.Z + dz * scale;
                float newY = SampleTerrainHeightAtWorld(newX, newZ);
                newPos = new Vector3(newX, newY, newZ);
            }

            unit.WorldPosition = newPos;
        }
    }

    private void UpdateTurnState(float dt)
    {
        if (_attackPresentation is not null)
            return;

        if (_turnPhase == TurnPhase.Player)
        {
            if (!AnyUnitMoving() && !AnyPlayerUnitCanAct())
                BeginEnemyTurn();
            return;
        }

        if (AnyUnitMoving())
            return;

        Unit? nextEnemy = _units.FirstOrDefault(unit => unit.Team == UnitTeam.Enemy && unit.IsAlive && unit.Stats.ActionPoints.CanAct);
        if (nextEnemy is null)
        {
            BeginPlayerTurn();
            return;
        }

        _enemyActionDelayTimer -= dt;
        if (_enemyActionDelayTimer > 0f)
            return;

        Unit? target = FindClosestPlayer(nextEnemy);
        if (target is not null)
            ExecuteEnemyAction(nextEnemy, target);

        _enemyActionDelayTimer = EnemyActionDelay;
    }

    private void BuildOverlayObjects()
    {
        _overlayObjects.Clear();

        foreach (Unit unit in _units.Where(u => u.IsSelected && u.IsAlive))
            _overlayObjects.Add(BuildUnitSelectionMarker(unit));

        // Hover cell indicator (white-blue tint)
        if (_hoveredCell is GridCoord hoveredCoord && !_isShootMode)
            _overlayObjects.Add(BuildCellMarker(hoveredCoord, 0.06f, new Vector4(0.80f, 0.88f, 1.00f, 1f)));

        // Walk path preview — skip index 0 (current unit cell), highlight remaining steps
        for (int i = 1; i < _previewPath.Count; i++)
        {
            // Gradient: first steps brighter, last step slightly dimmer
            float t = i / (float)MathF.Max(1, _previewPath.Count - 1);
            Vector4 stepColor = Vector4.Lerp(
                new Vector4(0.28f, 0.82f, 1.00f, 1f),  // start: bright cyan
                new Vector4(0.18f, 0.55f, 0.90f, 1f),  // end:   deeper blue
                t);
            _overlayObjects.Add(BuildCellMarker(_previewPath[i], 0.06f, stepColor));
        }

        BuildAttackOverlayObjects();
    }

    private void BuildUiObjects()
    {
        _uiObjects.Clear();

        (float left, float top, float width, float height) = GetShootButtonRect();
        bool available = CanUseShootUi();

        Vector4 panelColor = available
            ? (_isShootMode ? new Vector4(0.88f, 0.28f, 0.22f, 1f) : new Vector4(0.22f, 0.24f, 0.30f, 1f))
            : new Vector4(0.16f, 0.17f, 0.19f, 1f);

        _uiObjects.Add(BuildUiRect(left + width * 0.5f, top + height * 0.5f, width, height, panelColor));
        _uiObjects.Add(BuildUiRect(left + width * 0.5f, top + height * 0.5f + 8f, width * 0.62f, height * 0.56f, new Vector4(0.90f, 0.78f, 0.63f, 1f)));
        _uiObjects.Add(BuildUiRect(left + width * 0.5f, top + height * 0.5f - 18f, width * 0.70f, height * 0.24f, available ? new Vector4(0.18f, 0.40f, 0.74f, 1f) : new Vector4(0.26f, 0.28f, 0.32f, 1f)));
        _uiObjects.Add(BuildUiRect(left + width * 0.5f - 18f, top + height * 0.5f + 4f, width * 0.08f, height * 0.10f, new Vector4(0.08f, 0.10f, 0.12f, 1f)));
        _uiObjects.Add(BuildUiRect(left + width * 0.5f + 18f, top + height * 0.5f + 4f, width * 0.08f, height * 0.10f, new Vector4(0.08f, 0.10f, 0.12f, 1f)));
        _uiObjects.Add(BuildUiRect(left + width * 0.5f, top + height * 0.5f + 22f, width * 0.20f, height * 0.07f, new Vector4(0.52f, 0.24f, 0.22f, 1f)));
        BuildAttackUiObjects();
    }

    private void StartNewMission(MissionContext ctx)
    {
        // Alte Einheiten freigeben
        _units.Clear();
        _selectedUnit = null;

        _mapData = new MapGenerator(_grid, ctx).Generate();
        ApplyMapData(_mapData);
        BuildInstanceBuffers();
        _units        = BuildUnits(_mapData);
        _selectedUnit = _units.First(unit => unit.Team == UnitTeam.Player);
        _selectedUnit.IsSelected = true;
        _selectedCell = _selectedUnit.GridPosition;
        _turnPhase    = TurnPhase.Player;
        _isShootMode  = false;
        _attackPresentation = null;
        BeginPlayerTurn();
        UpdateWindowTitle();
    }

    private void Render(float alpha)
    {
        var ctx = _device.Context;
        int width  = _swapChain.Width;
        int height = _swapChain.Height;

        _swapChain.Clear(new Color4(0.04f, 0.04f, 0.09f, 1.0f));
        _swapChain.Bind();
        ctx.RSSetViewport(0, 0, width, height);
        ctx.RSSetState(_rasterizerState);

        if (_appState == AppState.StartScreen)
        {
            RenderStartScreenPass(ctx, width, height);
        }
        else if (_appState == AppState.WorldMap)
        {
            RenderWorldMapPass(ctx, width, height);
        }
        else if (_appState is AppState.MissionVictory or AppState.MissionDefeat)
        {
            bool won = _appState == AppState.MissionVictory;
            RenderInGamePass(ctx, width, height);
            RenderMissionResultOverlay(ctx, width, height, won);
        }
        else if (_appState == AppState.PauseMenu)
        {
            if (_pauseReturnState == AppState.WorldMap) RenderWorldMapPass(ctx, width, height);
            else RenderInGamePass(ctx, width, height);
            RenderOverlayScreenPass(ctx, width, height, isPause: true);
        }
        else if (_appState is AppState.SaveScreen or AppState.LoadScreen)
        {
            if (_pauseReturnState == AppState.WorldMap || _pauseReturnState == AppState.StartScreen)
                RenderWorldMapPass(ctx, width, height);
            else RenderInGamePass(ctx, width, height);
            RenderOverlayScreenPass(ctx, width, height, isPause: false);
        }
        else if (_appState == AppState.BaseView)
        {
            // Dunklerer Hintergrund für den Basis-Screen
            ctx.ClearRenderTargetView(_swapChain.RenderTargetView,
                new Color4(0.023f, 0.023f, 0.08f, 1f));
            RenderBaseScreenPass(ctx, width, height);
        }
        else
        {
            RenderInGamePass(ctx, width, height);
        }

        _swapChain.Present(1);
    }

    private void RenderStartScreenPass(ID3D11DeviceContext ctx, int width, int height)
    {
        ctx.RSSetState(_uiRasterizerState);
        ctx.OMSetDepthStencilState(_overlayDepthState, 0u);

        Matrix4x4 ortho = Matrix4x4.CreateOrthographicOffCenter(0f, width, height, 0f, 0f, 1f);
        _perFrameCB!.Update(new PerFrameData { ViewProj = ortho }, ctx);
        _perFrameCB.VSBind(ctx, 0u);

        ctx.IASetInputLayout(_inputLayout);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.VSSetShader(_ui2dVs);
        ctx.PSSetShader(_ui2dPs);
        ctx.PSSetSampler(0u, _terrainSampler);

        _startScreen!.BuildElements(width, height, _startScreenElements);
        foreach (var (world, color, srv) in _startScreenElements)
            DrawUiQuad(ctx, world, color, srv);
    }

    private void RenderWorldMapPass(ID3D11DeviceContext ctx, int width, int height)
    {
        // ---- 1. Globe: 3D-Kugel, unlit, kein Culling ----
        ctx.RSSetState(_skyRasterizerState);
        ctx.OMSetDepthStencilState(_worldDepthState, 0u);
        ctx.PSSetSampler(0u, _terrainSampler);

        float aspect = width / (float)height;
        Matrix4x4 globeView = Matrix4x4.CreateLookAt(
            new Vector3(0f, 0f, -_globeCamDist), Vector3.Zero, Vector3.UnitY);
        Matrix4x4 globeProj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3f, aspect, 0.1f, 100f);
        _globeViewProj = globeView * globeProj;    // gespeichert für TryPickGlobe()

        _perFrameCB!.Update(new PerFrameData { ViewProj = _globeViewProj }, ctx);
        _perFrameCB.VSBind(ctx, 0u);

        ctx.IASetInputLayout(_inputLayout);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);

        ctx.VSSetShader(_globeVs);
        ctx.PSSetShader(_globePs);

        // Sonnenrichtung rotiert in der Welt-XZ-Ebene (unabhängig von Kameraposition).
        // Keep the sun fixed relative to the earth surface. User drag rotates the view,
        // not the day/night terminator.
        float sunRad = _sunLongitudeDeg * MathF.PI / 180f;
        var   sunDirLocal = Vector3.Normalize(new Vector3(MathF.Cos(sunRad), 0.28f, MathF.Sin(sunRad)));
        var   sunDir = Vector3.Normalize(Vector3.Transform(sunDirLocal, _globeRotation));
        var cameraPos = new Vector3(0f, 0f, -_globeCamDist);
        _globeParamsCB!.Update(new GlobeParamsData { SunDir = sunDir, CloudUvOffsetU = _cloudUvOffsetU, CameraPos = cameraPos }, ctx);
        _globeParamsCB.PSBind(ctx, 2u);

        // Kugel: Quaternion → Matrix, dann skalieren
        Matrix4x4 globeWorld = Matrix4x4.CreateFromQuaternion(_globeRotation)
                             * Matrix4x4.CreateScale(GlobeRadius);
        _perObjectCB!.Update(new PerObjectData { World = globeWorld, Color = Vector4.One }, ctx);
        _perObjectCB.VSBind(ctx, 1u);

        // t0–t3: Erd-Texturen; t4: Ländergrenzen-Overlay
        ID3D11ShaderResourceView borderSrv = _globePickingMap?.BorderOverlaySrv ?? _whiteTextureSrv!;
        ctx.PSSetShaderResource(0u, _earthDaySrv!);
        ctx.PSSetShaderResource(1u, _earthNightSrv!);
        ctx.PSSetShaderResource(2u, _earthCloudsSrv!);
        ctx.PSSetShaderResource(3u, _earthSpecSrv!);
        ctx.PSSetShaderResource(4u, borderSrv);
        _globeMesh.Draw(ctx);
        // Slots nach dem Draw freigeben (vermeidet SRV-Konflikte im UI-Pass)
        ctx.PSSetShaderResource(1u, _whiteTextureSrv!);
        ctx.PSSetShaderResource(2u, _whiteTextureSrv!);
        ctx.PSSetShaderResource(3u, _whiteTextureSrv!);
        ctx.PSSetShaderResource(4u, _whiteTextureSrv!);

        // Mission-Icons: Screen-Koordinaten berechnen (für Klick-Detection im nächsten Frame)
        foreach (var m in _activeMissions)
        {
            m.Visible = false;
            var localDir = GeoToSphereDirection(m.Longitude, m.Latitude);
            var worldPos = Vector3.Transform(localDir * GlobeRadius, _globeRotation);
            if (worldPos.Z > 0f) continue;   // Rückseite: unsichtbar
            var clip = Vector4.Transform(new Vector4(worldPos, 1f), _globeViewProj);
            if (clip.W <= 0f) continue;
            m.ScreenX = (int)(( clip.X / clip.W + 1f) * 0.5f * width);
            m.ScreenY = (int)((-clip.Y / clip.W + 1f) * 0.5f * height);
            m.Visible = true;
        }

        // ---- 2. UI-Overlay: Header + Detail-Panel + Buttons ----
        ctx.RSSetState(_uiRasterizerState);
        ctx.OMSetDepthStencilState(_overlayDepthState, 0u);

        Matrix4x4 ortho = Matrix4x4.CreateOrthographicOffCenter(0f, width, height, 0f, 0f, 1f);
        _perFrameCB.Update(new PerFrameData { ViewProj = ortho }, ctx);
        _perFrameCB.VSBind(ctx, 0u);

        ctx.VSSetShader(_ui2dVs);
        ctx.PSSetShader(_ui2dPs);

        var clearingOps = new List<(string Label, int TurnsRem, int TurnsTotal)>();
        for (int c = 0; c < BaseData.Cols; c++)
        for (int r = 0; r < BaseData.Rows; r++)
        {
            var room = _baseData.Rooms[c, r];
            if (room.TurnsRemaining <= 0) continue;

            string lbl;
            if (!room.IsCleared)
            {
                lbl = c == BaseData.ElevatorCol
                    ? $"Aufzug Reihe {r + 1}"
                    : $"Freiräumen {c + 1}/{r + 1}";
            }
            else
            {
                lbl = $"{FacilityDefs.Get(room.Type).Name}";
            }
            clearingOps.Add((lbl, room.TurnsRemaining, BaseData.ClearTurns));
        }

        _worldMapScreen!.BuildElements(width, height, _worldMapElements,
            FormatGameClock(_gameWorldSec), _timeSprintOn, _activeMissions, _selectedMission,
            clearingOps);
        foreach (var (world, color, srv) in _worldMapElements)
            DrawUiQuad(ctx, world, color, srv);
    }

    private void RenderInGamePass(ID3D11DeviceContext ctx, int width, int height)
    {
        float aspect = width / (float)height;
        Matrix4x4 viewProj = GetRenderViewProjection(aspect);

        RenderSkyPass(ctx, viewProj, aspect);

        _perFrameCB!.Update(new PerFrameData { ViewProj = viewProj }, ctx);
        _perFrameCB.VSBind(ctx, 0u);
        _perFrameCB.PSBind(ctx, 0u);
        ctx.IASetInputLayout(_inputLayout);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.VSSetShader(_vs);
        ctx.PSSetShader(_ps);
        ctx.PSSetSampler(0u, _terrainSampler);
        RenderWorldPass(ctx, viewProj);
        RenderOverlayPass(ctx, viewProj);
        RenderUiPass(ctx, width, height);
    }

    private void RenderMissionResultOverlay(ID3D11DeviceContext ctx, int width, int height, bool won)
    {
        // 2D-Overlay-Setup
        ctx.RSSetState(_uiRasterizerState);
        ctx.OMSetDepthStencilState(_overlayDepthState, 0u);
        ctx.IASetInputLayout(_inputLayout);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.VSSetShader(_ui2dVs);
        ctx.PSSetShader(_ui2dPs);
        ctx.PSSetSampler(0u, _terrainSampler);

        Matrix4x4 ortho = Matrix4x4.CreateOrthographicOffCenter(0f, width, height, 0f, 0f, 1f);
        _perFrameCB!.Update(new PerFrameData { ViewProj = ortho }, ctx);
        _perFrameCB.VSBind(ctx, 0u);

        // Dunkle Abdunkelung über der Szene
        var dimWorld = Matrix4x4.CreateScale(width, height, 1f)
                     * Matrix4x4.CreateTranslation(width * 0.5f, height * 0.5f, 0.05f);
        DrawUiQuad(ctx, dimWorld, new Vector4(0f, 0f, 0f, 0.60f), null);

        // Haupt-Text: "SIEG" oder "NIEDERLAGE" — lazy erstellen
        ref TextSrv? mainSrv = ref (won ? ref _victoryOverlaySrv : ref _defeatOverlaySrv);
        if (mainSrv == null)
        {
            string text  = won ? "SIEG" : "NIEDERLAGE";
            var    color = won ? new ImageMagick.MagickColor(80, 220, 80)
                               : new ImageMagick.MagickColor(220, 60, 60);
            mainSrv = TextRenderer.RenderText(_device.Device, text, _fontBold, 96, color,
                          paddingX: 48, paddingY: 24);
        }
        float mx = (width  - mainSrv.Value.Width)  * 0.5f;
        float my = (height - mainSrv.Value.Height) * 0.5f - 50f;
        DrawUiQuad(ctx,
            Matrix4x4.CreateScale(mainSrv.Value.Width, mainSrv.Value.Height, 1f)
            * Matrix4x4.CreateTranslation(mx + mainSrv.Value.Width * 0.5f, my + mainSrv.Value.Height * 0.5f, 0.02f),
            Vector4.One, mainSrv.Value.Srv);

        // Hinweis-Text — lazy erstellen
        ref TextSrv? hintSrv = ref (won ? ref _victoryHintSrv : ref _defeatHintSrv);
        if (hintSrv == null)
            hintSrv = TextRenderer.RenderText(_device.Device, "Klicken zum Fortfahren", _fontBold, 20,
                          new ImageMagick.MagickColor(200, 200, 200), paddingX: 16, paddingY: 8);
        float hx = (width  - hintSrv.Value.Width)  * 0.5f;
        float hy = my + mainSrv.Value.Height + 24f;
        DrawUiQuad(ctx,
            Matrix4x4.CreateScale(hintSrv.Value.Width, hintSrv.Value.Height, 1f)
            * Matrix4x4.CreateTranslation(hx + hintSrv.Value.Width * 0.5f, hy + hintSrv.Value.Height * 0.5f, 0.02f),
            Vector4.One, hintSrv.Value.Srv);
    }

    private void RenderOverlayScreenPass(ID3D11DeviceContext ctx, int width, int height, bool isPause)
    {
        ctx.RSSetState(_uiRasterizerState);
        ctx.OMSetDepthStencilState(_overlayDepthState, 0u);
        ctx.IASetInputLayout(_inputLayout);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.VSSetShader(_ui2dVs);
        ctx.PSSetShader(_ui2dPs);
        ctx.PSSetSampler(0u, _terrainSampler);

        Matrix4x4 ortho = Matrix4x4.CreateOrthographicOffCenter(0f, width, height, 0f, 0f, 1f);
        _perFrameCB!.Update(new PerFrameData { ViewProj = ortho }, ctx);
        _perFrameCB.VSBind(ctx, 0u);

        if (isPause)
            _pauseScreen!.BuildElements(width, height, _overlayScreenElements);
        else
            _saveLoadScreen!.BuildElements(width, height, _overlayScreenElements);

        foreach (var (world, color, srv) in _overlayScreenElements)
            DrawUiQuad(ctx, world, color, srv);
    }

    private void RenderBaseScreenPass(ID3D11DeviceContext ctx, int width, int height)
    {
        // 1. 3D-Gebäude (Hintergrund kommt von _swapChain.Clear weiter oben)
        var (hCol, hRow) = _baseRenderer3D!.HitTest(_input.MouseX, _input.MouseY);
        _baseRenderer3D.Draw(ctx, width, height, _baseData, hCol, hRow);

        // 3. 2D-Overlay (Header, Back-Button, Menü, Hover-Rahmen)
        ctx.RSSetState(_uiRasterizerState);
        ctx.OMSetDepthStencilState(_overlayDepthState, 0u);
        ctx.IASetInputLayout(_inputLayout);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.VSSetShader(_ui2dVs);
        ctx.PSSetShader(_ui2dPs);
        ctx.PSSetSampler(0u, _terrainSampler);

        Matrix4x4 ortho = Matrix4x4.CreateOrthographicOffCenter(0f, width, height, 0f, 0f, 1f);
        _perFrameCB!.Update(new PerFrameData { ViewProj = ortho }, ctx);
        _perFrameCB.VSBind(ctx, 0u);

        _baseScreen!.BuildElements(width, height, _baseData, hCol, hRow,
                                   _baseRenderer3D.GetRoomScreenRects(), _baseScreenElements);
        foreach (var (world, color, srv) in _baseScreenElements)
            DrawUiQuad(ctx, world, color, srv);
    }

    // ── Save / Load ──────────────────────────────────────────────────────────

    private void SaveGame(int slot)
    {
        // Nicht speichern während einer Animations- oder Bewegungsphase
        if (_pauseReturnState == AppState.InGame
            && (_attackPresentation != null || AnyUnitMoving()))
            return;

        var data = new GameSaveData
        {
            AppStateStr        = _pauseReturnState == AppState.InGame ? "InGame" : "WorldMap",
            GameWorldSec       = _gameWorldSec,
            GlobeBaseRotX      = _globeBaseRotation.X,
            GlobeBaseRotY      = _globeBaseRotation.Y,
            GlobeBaseRotZ      = _globeBaseRotation.Z,
            GlobeBaseRotW      = _globeBaseRotation.W,
            GlobeYaw           = _globeYaw,
            GlobePitch         = _globePitch,
            GlobeCamDist       = _globeCamDist,
            NextMissionSpawnSec = _missionCooldownGameSec,
            WorldMapTurn       = _worldMapData?.Turn ?? 1,
            GlobalThreat       = _worldMapData?.GlobalThreat ?? 10,
            ActiveMissions     = _activeMissions.Select(m => new SavedActiveMission
            {
                CountryId   = m.CountryId,
                Longitude   = m.Longitude,
                Latitude    = m.Latitude,
                Type        = m.Type.ToString(),
                Difficulty  = m.Difficulty.ToString(),
                Biome       = m.Biome.ToString(),
                IsNight     = m.IsNight,
                CountryName = m.CountryName,
                SpawnedAtSec = m.SpawnedAtSec,
            }).ToList(),
        };

        if (_pauseReturnState == AppState.InGame && _currentMissionContext != null)
        {
            data.MissionBiome  = _currentMissionContext.Biome.ToString();
            data.MissionSeed   = _currentMissionContext.Seed;
            data.TurnPhaseStr  = _turnPhase.ToString();
            data.Units = _units.Select(u => new SavedUnit
            {
                Team          = u.Team.ToString(),
                GridX         = u.GridPosition.X,
                GridY         = u.GridPosition.Z,
                CurrentHealth = u.Stats.Health.CurrentHealth,
                CurrentAp     = u.Stats.ActionPoints.CurrentActionPoints,
            }).ToList();
        }

        data.Base = new SavedBaseData
        {
            Gold       = _baseData.Gold,
            GoldIncome = _baseData.GoldIncome,
            Handwerker = _baseData.Handwerker,
            Gelehrte   = _baseData.Gelehrte,
            Rooms      = (from c in Enumerable.Range(0, BaseData.Cols)
                          from r in Enumerable.Range(0, BaseData.Rows)
                          let room = _baseData.Rooms[c, r]
                          where !room.IsEmpty || room.IsCleared || room.TurnsRemaining > 0
                          select new SavedBaseRoom
                          {
                              Col             = c,
                              Row             = r,
                              FacilityTypeStr = room.Type.ToString(),
                              TurnsRemaining  = room.TurnsRemaining,
                              IsCleared       = room.IsCleared,
                          }).ToList(),
        };

        _saveManager.Save(slot, data);
    }

    private void LoadGame(SaveEntry entry)
    {
        var data = _saveManager.Load(entry);

        _gameWorldSec        = data.GameWorldSec;
        _lastBaseTurnDay     = (int)(_gameWorldSec / 86400.0);
        _globeBaseRotation   = new System.Numerics.Quaternion(
            data.GlobeBaseRotX, data.GlobeBaseRotY, data.GlobeBaseRotZ, data.GlobeBaseRotW);
        _globeRotation       = _globeBaseRotation;
        _globeYaw            = data.GlobeYaw;
        _globePitch          = data.GlobePitch;
        _globeCamDist        = data.GlobeCamDist;
        _missionCooldownGameSec = data.NextMissionSpawnSec;
        _globeRotationTarget = null;

        if (_worldMapData != null)
        {
            _worldMapData.Turn         = data.WorldMapTurn;
            _worldMapData.GlobalThreat = data.GlobalThreat;
        }

        _activeMissions.Clear();
        foreach (var m in data.ActiveMissions)
        {
            _activeMissions.Add(new ActiveMission
            {
                CountryId   = m.CountryId,
                Longitude   = m.Longitude,
                Latitude    = m.Latitude,
                Type        = Enum.Parse<MissionEventType>(m.Type),
                Difficulty  = Enum.Parse<MissionDifficulty>(m.Difficulty),
                Biome       = Enum.Parse<MissionBiome>(m.Biome),
                IsNight     = m.IsNight,
                CountryName = m.CountryName,
                SpawnedAtSec = m.SpawnedAtSec,
            });
        }

        _selectedMission   = null;
        _selectedCountryId = 0;

        if (data.Base is { } savedBase)
        {
            _baseData.Gold       = savedBase.Gold;
            _baseData.GoldIncome = savedBase.GoldIncome;
            _baseData.Handwerker = savedBase.Handwerker;
            _baseData.Gelehrte   = savedBase.Gelehrte;
            for (int c = 0; c < BaseData.Cols; c++)
            for (int r = 0; r < BaseData.Rows; r++)
            {
                _baseData.Rooms[c, r] = new BaseRoom();
                // Reihe 0 ist immer geräumt (Backwards-Compat mit alten Saves)
                if (r == 0) _baseData.Rooms[c, r].IsCleared = true;
            }
            foreach (var sr in savedBase.Rooms)
                if (sr.Col < BaseData.Cols && sr.Row < BaseData.Rows
                    && Enum.TryParse<FacilityType>(sr.FacilityTypeStr, out var ft))
                {
                    _baseData.Rooms[sr.Col, sr.Row].Type           = ft;
                    _baseData.Rooms[sr.Col, sr.Row].TurnsRemaining = sr.TurnsRemaining;
                    _baseData.Rooms[sr.Col, sr.Row].IsCleared      = sr.IsCleared;
                    // Reihe 0 immer geräumt (Backwards-Compat)
                    if (sr.Row == 0) _baseData.Rooms[sr.Col, sr.Row].IsCleared = true;
                }
        }

        if (data.AppStateStr == "InGame"
            && data.MissionBiome != null && data.MissionSeed.HasValue)
        {
            var ctx = new MissionContext
            {
                Biome = Enum.Parse<BiomeType>(data.MissionBiome),
                Seed  = data.MissionSeed.Value,
            };
            _currentMissionContext = ctx;
            StartNewMission(ctx);

            if (data.TurnPhaseStr != null)
                _turnPhase = Enum.Parse<TurnPhase>(data.TurnPhaseStr);

            if (data.Units != null)
                RestoreUnitState(data.Units);

            _appState = AppState.InGame;
        }
        else
        {
            _currentMissionContext = null;
            _appState = AppState.WorldMap;
        }
    }

    private void RestoreUnitState(List<SavedUnit> savedUnits)
    {
        // Match saved units to spawned units by team + order
        var playerSaved = savedUnits.Where(u => u.Team == UnitTeam.Player.ToString()).ToList();
        var enemySaved  = savedUnits.Where(u => u.Team == UnitTeam.Enemy.ToString()).ToList();
        var playerUnits = _units.Where(u => u.Team == UnitTeam.Player).ToList();
        var enemyUnits  = _units.Where(u => u.Team == UnitTeam.Enemy).ToList();

        ApplyUnitSaves(playerUnits, playerSaved);
        ApplyUnitSaves(enemyUnits,  enemySaved);

        // Remove units that were dead when saved (CurrentHealth == 0)
        _units.RemoveAll(u => !u.Stats.Health.IsAlive);
    }

    private void ApplyUnitSaves(List<Unit> units, List<SavedUnit> saves)
    {
        for (int i = 0; i < Math.Min(units.Count, saves.Count); i++)
        {
            var u = units[i];
            var s = saves[i];
            // Restore grid position AND matching world position so movement
            // interpolates from the correct 3D location
            var coord = new GridCoord(s.GridX, s.GridY);   // GridCoord(X, Z)
            u.GridPosition  = coord;
            u.WorldPosition = GetUnitWorldPosition(coord);
            u.MovePath.Clear();   // kein laufender Bewegungsauftrag nach dem Laden
            // Restore health: apply damage to reduce from max
            int dmg = u.Stats.Health.MaxHealth - s.CurrentHealth;
            if (dmg > 0) u.Stats.Health.ApplyDamage(dmg);
            // Restore action points: spend difference from max
            int apDiff = u.Stats.ActionPoints.MaxActionPoints - s.CurrentAp;
            if (apDiff > 0) u.Stats.ActionPoints.TrySpend(apDiff);
        }
    }

    private void DrawUiQuad(ID3D11DeviceContext ctx, Matrix4x4 world, Vector4 color, ID3D11ShaderResourceView? srv)
    {
        ctx.PSSetShaderResource(0u, srv ?? _whiteTextureSrv!);
        _perObjectCB!.Update(new PerObjectData { World = world, Color = color }, ctx);
        _perObjectCB.VSBind(ctx, 1u);
        _cubeMesh.Draw(ctx);
    }

    /// <summary>
    /// Unprojects mouse position into world space, intersects with the globe sphere (r=3.5),
    /// applies the inverse globe rotation, and looks up the country ID in the CPU picking array.
    /// </summary>
    private bool TryPickGlobe(int mouseX, int mouseY, out uint countryId)
    {
        countryId = 0;
        if (_globePickingMap is null) return false;

        int width  = _swapChain.Width;
        int height = _swapChain.Height;

        // Mouse → NDC
        float ndcX =  2f * mouseX / width  - 1f;
        float ndcY = -(2f * mouseY / height - 1f);

        Matrix4x4.Invert(_globeViewProj, out var invVP);
        Vector4 nearH = Vector4.Transform(new Vector4(ndcX, ndcY, 0f, 1f), invVP);
        Vector4 farH  = Vector4.Transform(new Vector4(ndcX, ndcY, 1f, 1f), invVP);

        Vector3 rayOrigin = new(nearH.X / nearH.W, nearH.Y / nearH.W, nearH.Z / nearH.W);
        Vector3 rayDir    = Vector3.Normalize(
            new Vector3(farH.X / farH.W, farH.Y / farH.W, farH.Z / farH.W) - rayOrigin);

        // Ray-sphere intersection (sphere at origin).
        const float r = GlobeRadius;
        float b    = Vector3.Dot(rayOrigin, rayDir);
        float c    = Vector3.Dot(rayOrigin, rayOrigin) - r * r;
        float disc = b * b - c;
        if (disc < 0f) return false;
        float t = -b - MathF.Sqrt(disc);
        if (t < 0f)    return false;

        // Normalisierter Treffpunkt auf der Einheitskugel, dann inverse Globe-Rotation
        Vector3 hit = Vector3.Normalize(rayOrigin + t * rayDir);
        hit = Vector3.Transform(hit, Quaternion.Inverse(_globeRotation));

        countryId = _globePickingMap.PickCountry(hit);
        return countryId > 0;
    }

    private void RenderSkyPass(ID3D11DeviceContext ctx, Matrix4x4 viewProj, float aspect)
    {
        Matrix4x4.Invert(viewProj, out Matrix4x4 inverseViewProjection);
        Vector3 cameraPosition = GetRenderCameraPosition();
        _skyFrameCB!.Update(new SkyFrameData
        {
            InverseViewProjection = inverseViewProjection,
            CameraPosition = new Vector4(cameraPosition, 1f),
        }, ctx);

        ctx.OMSetDepthStencilState(_overlayDepthState, 0u);
        ctx.RSSetState(_skyRasterizerState);
        ctx.IASetInputLayout(null);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.VSSetShader(_skyVs);
        ctx.PSSetShader(_skyPs);
        _skyFrameCB.VSBind(ctx, 0u);
        _skyFrameCB.PSBind(ctx, 0u);
        ctx.PSSetSampler(0u, _terrainSampler);
        ctx.PSSetShaderResource(0u, _skyTextureSrv ?? GetFallbackTexture());
        ctx.Draw(3, 0);
        ctx.RSSetState(_rasterizerState);
    }

    private void RenderWorldPass(ID3D11DeviceContext ctx, Matrix4x4 viewProj)
    {
        ctx.OMSetDepthStencilState(_worldDepthState, 0u);
        _perFrameCB!.Update(new PerFrameData { ViewProj = viewProj }, ctx);
        _perFrameCB.VSBind(ctx, 0u);
        _perFrameCB.PSBind(ctx, 0u);
        ctx.PSSetSampler(0u, _terrainSampler);

        // --- Terrain (regular shader) ---
        ctx.IASetInputLayout(_inputLayout);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.VSSetShader(_vs);
        ctx.PSSetShader(_ps);
        if (_hasTerrainMesh)
            DrawTerrain(ctx);

        // --- Instanced rendering für statische Szenenobjekte (1 Draw Call pro Mesh-Typ) ---
        ctx.IASetInputLayout(_instancedInputLayout);
        ctx.VSSetShader(_instancedVs);
        ctx.PSSetShader(_instancedPs);

        if (_cubeInstanceBuffer != null)
        {
            ctx.PSSetShaderResource(0u, GetFallbackTexture());
            _cubeMesh.DrawInstanced(ctx, _cubeInstanceBuffer, 80u, _cubeInstanceCount);
        }
        if (_treeInstanceBuffer != null && _hasTreeMesh)
        {
            ctx.PSSetShaderResource(0u, _treeDiffuseSrv ?? GetFallbackTexture());
            _treeMesh.DrawInstanced(ctx, _treeInstanceBuffer, 80u, _treeInstanceCount);
        }
        if (_boulderInstanceBuffer != null && _hasBoulderMesh)
        {
            ctx.PSSetShaderResource(0u, _boulderDiffuseSrv ?? GetFallbackTexture());
            _boulderMesh.DrawInstanced(ctx, _boulderInstanceBuffer, 80u, _boulderInstanceCount);
        }

        // --- Units + Attacks (kleiner, dynamischer Satz — eigener non-instanced Pfad) ---
        ctx.IASetInputLayout(_inputLayout);
        ctx.VSSetShader(_vs);
        ctx.PSSetShader(_ps);

        foreach (Unit unit in _units.Where(unit => unit.IsAlive))
            DrawSceneObject(ctx, BuildUnitSceneObject(unit));

        BuildAttackWorldObjects(ctx);
    }

    private void RenderOverlayPass(ID3D11DeviceContext ctx, Matrix4x4 viewProj)
    {
        ctx.OMSetDepthStencilState(_overlayDepthState, 0u);
        _perFrameCB!.Update(new PerFrameData { ViewProj = viewProj }, ctx);
        _perFrameCB.VSBind(ctx, 0u);
        _perFrameCB.PSBind(ctx, 0u);
        ctx.IASetInputLayout(_inputLayout);
        ctx.VSSetShader(_vs);
        ctx.PSSetShader(_ps);

        foreach (SceneObject obj in _overlayObjects)
            DrawSceneObject(ctx, obj);
    }

    private void RenderUiPass(ID3D11DeviceContext ctx, int width, int height)
    {
        ctx.OMSetDepthStencilState(_overlayDepthState, 0u);
        Matrix4x4 uiProjection = Matrix4x4.CreateOrthographicOffCenter(0f, width, height, 0f, 0f, 1f);
        _perFrameCB!.Update(new PerFrameData { ViewProj = uiProjection }, ctx);
        _perFrameCB.VSBind(ctx, 0u);
        _perFrameCB.PSBind(ctx, 0u);
        ctx.IASetInputLayout(_inputLayout);
        ctx.VSSetShader(_vs);
        ctx.PSSetShader(_ps);

        foreach (SceneObject obj in _uiObjects)
            DrawSceneObject(ctx, obj);
    }

    private void DrawSceneObject(ID3D11DeviceContext ctx, SceneObject obj)
    {
        (MeshBuffer mesh, ID3D11ShaderResourceView? texture) = obj.Mesh switch
        {
            MeshType.Tree    when _hasTreeMesh    => (_treeMesh,    _treeDiffuseSrv),
            MeshType.Boulder when _hasBoulderMesh => (_boulderMesh, _boulderDiffuseSrv),
            _                                     => (_cubeMesh,    GetFallbackTexture()),
        };

        ctx.PSSetShaderResource(0u, texture ?? GetFallbackTexture());
        _perObjectCB!.Update(new PerObjectData { World = obj.World, Color = obj.Color }, ctx);
        _perObjectCB.VSBind(ctx, 1u);
        _perObjectCB.PSBind(ctx, 1u);
        mesh.Draw(ctx);
    }

    private void DrawTerrain(ID3D11DeviceContext ctx)
    {
        ctx.PSSetShaderResource(0u, _terrainTextureSrv ?? GetFallbackTexture());
        _perObjectCB!.Update(new PerObjectData
        {
            World = Matrix4x4.Identity,
            Color = Vector4.One,
        }, ctx);
        _perObjectCB.VSBind(ctx, 1u);
        _perObjectCB.PSBind(ctx, 1u);
        _terrainMesh.Draw(ctx);
    }

    private ID3D11ShaderResourceView GetFallbackTexture()
    {
        return _whiteTextureSrv ?? throw new InvalidOperationException("Fallback texture was not created.");
    }

    private bool TryPickGroundCell(out GridCoord coord)
    {
        coord = default;

        int width = _swapChain.Width;
        int height = _swapChain.Height;
        if (width <= 0 || height <= 0)
            return false;

        Vector3 nearPoint = ScreenToWorld(_input.MouseX, _input.MouseY, 0f, width, height);
        Vector3 farPoint = ScreenToWorld(_input.MouseX, _input.MouseY, 1f, width, height);
        Vector3 ray = farPoint - nearPoint;
        float rayLength = ray.Length();
        if (rayLength <= 0.0001f)
            return false;

        Vector3 direction = ray / rayLength;
        const float stepSize = 0.20f;

        for (float t = 0f; t <= rayLength; t += stepSize)
        {
            Vector3 sample = nearPoint + direction * t;
            if (!_grid.TryGetCoord(sample, out GridCoord sampleCoord))
                continue;

            // Use the same bilinear surface height as UpdateUnits to keep picking
            // consistent with the actual terrain mesh on slopes.
            if (sample.Y <= SampleTerrainHeightAtWorld(sample.X, sample.Z))
            {
                coord = sampleCoord;
                return true;
            }
        }

        return false;
    }

    private Vector3 ScreenToWorld(int mouseX, int mouseY, float depth, int width, int height)
    {
        float x = (2f * mouseX / width) - 1f;
        float y = 1f - (2f * mouseY / height);
        Vector4 clip = new(x, y, depth * 2f - 1f, 1f);

        Matrix4x4.Invert(GetRenderViewProjection(width / (float)height), out Matrix4x4 invViewProj);
        Vector4 world = Vector4.Transform(clip, invViewProj);
        return new Vector3(world.X, world.Y, world.Z) / world.W;
    }

    private Vector3 GetRenderCameraPosition()
    {
        if (_attackPresentation is null)
            return _camera.GetPosition();

        float strength = GetCinematicStrength(_attackPresentation);
        Vector3 attacker = _attackPresentation.Preview.Attacker.WorldPosition;
        Vector3 target = _attackPresentation.Preview.Target.WorldPosition;
        Vector3 midpoint = Vector3.Lerp(attacker, target, 0.5f);
        Vector3 desiredFocus = Vector3.Lerp(_camera.FocusPoint, midpoint, 0.28f);
        Vector3 focusOffset = (desiredFocus - _camera.FocusPoint) * strength;
        float zoomOffset = -2.4f * strength;
        return _camera.GetPosition(focusOffset, zoomOffset);
    }

    private void SelectUnit(Unit unit)
    {
        foreach (Unit candidate in _units)
            candidate.IsSelected = false;

        unit.IsSelected = true;
        _selectedUnit = unit;
        _selectedCell = unit.GridPosition;
        _isShootMode = false;
    }

    private Unit? GetUnitAt(GridCoord coord)
    {
        return _units.FirstOrDefault(unit => unit.IsAlive && unit.GridPosition == coord);
    }

    private Unit? FindClosestPlayer(Unit enemy)
    {
        return _units
            .Where(unit => unit.Team == UnitTeam.Player && unit.IsAlive)
            .OrderBy(unit => Heuristic(enemy.GridPosition, unit.GridPosition))
            .FirstOrDefault();
    }

    private void ExecuteEnemyAction(Unit enemy, Unit target)
    {
        if (!enemy.Stats.ActionPoints.CanAct)
            return;

        if (CanAttackTarget(enemy, target))
        {
            if (!enemy.Stats.ActionPoints.TrySpend(1))
                return;

            PerformAttack(enemy, target);
            return;
        }

        List<GridCoord>? bestPath = null;
        foreach (GridCoord goal in GetNeighbors(target.GridPosition))
        {
            if (!_grid.IsInside(goal))
                continue;

            if (IsBlocked(goal, enemy))
                continue;

            List<GridCoord> path = BuildPath(enemy.GridPosition, goal, enemy);
            if (path.Count <= 1)
                continue;

            if (bestPath is null || path.Count < bestPath.Count)
                bestPath = path;
        }

        if (bestPath is null)
            return;

        enemy.Stats.ActionPoints.TrySpend(1);
        enemy.MovePath.Clear();
        foreach (GridCoord step in bestPath.Skip(1).Take(enemy.Stats.Mobility.MoveRange))
            enemy.MovePath.Enqueue(step);
    }

    private List<GridCoord> BuildPath(GridCoord start, GridCoord goal, Unit movingUnit)
    {
        if (!_grid.IsInside(goal))
            return [];

        if (start == goal)
            return [start];

        var frontier = new PriorityQueue<GridCoord, int>();
        frontier.Enqueue(start, 0);

        var cameFrom = new Dictionary<GridCoord, GridCoord?> { [start] = null };
        var costSoFar = new Dictionary<GridCoord, int> { [start] = 0 };

        while (frontier.Count > 0)
        {
            GridCoord current = frontier.Dequeue();
            if (current == goal)
                break;

            foreach (GridCoord next in GetNeighbors(current))
            {
                if (!_grid.IsInside(next))
                    continue;

                if (IsBlocked(next, movingUnit) && next != goal)
                    continue;

                int newCost = costSoFar[current] + 1;
                if (costSoFar.TryGetValue(next, out int existing) && newCost >= existing)
                    continue;

                costSoFar[next] = newCost;
                cameFrom[next] = current;
                frontier.Enqueue(next, newCost + Heuristic(next, goal));
            }
        }

        if (!cameFrom.ContainsKey(goal))
            return [];

        var path = new List<GridCoord>();
        GridCoord? step = goal;
        while (step is GridCoord current)
        {
            path.Add(current);
            step = cameFrom[current];
        }

        path.Reverse();
        return path;
    }

    private IEnumerable<GridCoord> GetNeighbors(GridCoord coord)
    {
        yield return new GridCoord(coord.X + 1, coord.Z);
        yield return new GridCoord(coord.X - 1, coord.Z);
        yield return new GridCoord(coord.X, coord.Z + 1);
        yield return new GridCoord(coord.X, coord.Z - 1);
    }

    private bool IsBlocked(GridCoord coord, Unit movingUnit)
    {
        return _blockedCells.Contains(coord) || _units.Any(unit => unit != movingUnit && unit.IsAlive && unit.GridPosition == coord);
    }

    private static int Heuristic(GridCoord a, GridCoord b)
    {
        return int.Abs(a.X - b.X) + int.Abs(a.Z - b.Z);
    }

    private static bool AreAdjacent(GridCoord a, GridCoord b)
    {
        return Heuristic(a, b) == 1;
    }

    private bool CanAttackTarget(Unit attacker, Unit target)
    {
        if (!attacker.IsAlive || !target.IsAlive || !attacker.Stats.ActionPoints.CanAct)
            return false;

        CombatStats combat = attacker.Stats.Combat;
        if (!combat.IsTargetInRange(attacker.GridPosition, target.GridPosition))
            return false;

        if (combat.AttackType == AttackType.Melee)
            return AreAdjacent(attacker.GridPosition, target.GridPosition);

        return BuildAttackPreview(attacker, target).IsAvailable;
    }

    private bool HasLineOfSight(GridCoord start, GridCoord end)
    {
        int x0 = start.X;
        int z0 = start.Z;
        int x1 = end.X;
        int z1 = end.Z;

        int dx = int.Abs(x1 - x0);
        int dz = int.Abs(z1 - z0);
        int sx = x0 < x1 ? 1 : -1;
        int sz = z0 < z1 ? 1 : -1;
        int err = dx - dz;

        while (x0 != x1 || z0 != z1)
        {
            int e2 = err * 2;
            if (e2 > -dz)
            {
                err -= dz;
                x0 += sx;
            }
            if (x0 == x1 && z0 == z1)
                break;

            if (e2 < dx)
            {
                err += dx;
                z0 += sz;
            }
            if (x0 == x1 && z0 == z1)
                break;

            if (_blockedCells.Contains(new GridCoord(x0, z0)))
                return false;
        }

        return true;
    }

    private static List<GridCoord> TrimPathToActionBudget(List<GridCoord> path, int actionPoints, int moveRange)
    {
        if (path.Count <= 1 || actionPoints <= 0)
            return [];

        int maxSteps    = actionPoints * moveRange;
        int stepsToKeep = Math.Min(path.Count - 1, maxSteps);
        return path.Take(stepsToKeep + 1).ToList();
    }

    private void PerformAttack(Unit attacker, Unit target, bool isCriticalHit = false)
    {
        if (!CanAttackTarget(attacker, target))
            return;

        // Armor-aware damage: strip ablative armor, then apply net damage
        int absorbed    = target.Stats.Armor.TakeHit(attacker.Stats.Combat.ArmorPenetration);
        int baseDamage  = Math.Max(1, attacker.Stats.Combat.Damage - absorbed);
        int finalDamage = baseDamage + (isCriticalHit ? attacker.Stats.Combat.CritDamage : 0);
        target.Stats.Health.ApplyDamage(finalDamage);
        _selectedCell = target.GridPosition;

        if (target.Stats.Health.CurrentHealth > 0)
            return;

        target.MovePath.Clear();
        target.IsSelected = false;
        if (ReferenceEquals(target, _selectedUnit))
            _selectedUnit = null;

        _units.Remove(target);

        // Sieg/Niederlage prüfen
        if (!_units.Any(u => u.Team == UnitTeam.Enemy))
        {
            EndMission(won: true);
            return;
        }
        if (!_units.Any(u => u.Team == UnitTeam.Player))
        {
            EndMission(won: false);
            return;
        }

        if (_turnPhase == TurnPhase.Player && (_selectedUnit is null || !_selectedUnit.IsAlive))
        {
            Unit? firstPlayer = _units.FirstOrDefault(unit => unit.Team == UnitTeam.Player && unit.IsAlive);
            if (firstPlayer is not null)
                SelectUnit(firstPlayer);
        }

        _isShootMode = false;
    }

    private void EndMission(bool won)
    {
        _attackPresentation = null;
        _isShootMode        = false;
        _selectedUnit       = null;
        _appState           = won ? AppState.MissionVictory : AppState.MissionDefeat;
    }

    private void BeginPlayerTurn()
    {
        _turnPhase = TurnPhase.Player;
        _enemyActionDelayTimer = 0f;
        _isShootMode = false;

        foreach (Unit unit in _units.Where(unit => unit.Team == UnitTeam.Player && unit.IsAlive))
            unit.Stats.ActionPoints.ResetForTurn();

        Unit? firstPlayer = _units.FirstOrDefault(unit => unit.Team == UnitTeam.Player && unit.IsAlive);
        if (firstPlayer is not null)
            SelectUnit(firstPlayer);
    }

    private void BeginEnemyTurn()
    {
        _turnPhase = TurnPhase.Enemy;
        _hoveredCell = null;
        _previewPath.Clear();
        _enemyActionDelayTimer = EnemyActionDelay;
        _isShootMode = false;

        foreach (Unit unit in _units.Where(unit => unit.Team == UnitTeam.Enemy && unit.IsAlive))
            unit.Stats.ActionPoints.ResetForTurn();

        foreach (Unit unit in _units.Where(unit => unit.Team == UnitTeam.Player))
            unit.IsSelected = false;
    }

    private bool AnyUnitMoving()
    {
        return _units.Any(unit => unit.IsMoving);
    }

    private bool AnyPlayerUnitCanAct()
    {
        return _units.Any(unit => unit.Team == UnitTeam.Player && unit.IsAlive && unit.Stats.ActionPoints.CanAct);
    }

    private void UpdateWindowTitle()
    {
        string turnText = _turnPhase == TurnPhase.Player ? "Player Turn" : "Enemy Turn";
        string controls = _turnPhase == TurnPhase.Player ? " | Enter/Space: End Turn" : string.Empty;
        string shootMode = _isShootMode ? " | Shoot Mode" : string.Empty;
        string attackMode = _attackPresentation is not null ? " | Resolving Shot" : string.Empty;

        if (_selectedUnit is { IsAlive: true })
        {
            _window.SetTitle($"Tactikal - {turnText} | AP {_selectedUnit.Stats.ActionPoints.CurrentActionPoints}/{_selectedUnit.Stats.ActionPoints.MaxActionPoints} | HP {_selectedUnit.Stats.Health.CurrentHealth}/{_selectedUnit.Stats.Health.MaxHealth}{shootMode}{attackMode}{controls}");
            return;
        }

        _window.SetTitle($"Tactikal - {turnText}{shootMode}{attackMode}{controls}");
    }

    private SceneObject BuildUnitSceneObject(Unit unit)
    {
        Matrix4x4 world = BuildAnimatedUnitWorld(unit);
        Vector4 color = unit.Team == UnitTeam.Player
            ? new Vector4(0.18f, 0.72f, 0.92f, 1f)
            : new Vector4(0.90f, 0.34f, 0.30f, 1f);

        if (unit.Stats.Health.CurrentHealth < unit.Stats.Health.MaxHealth)
            color *= new Vector4(1f, 0.75f, 0.75f, 1f);

        if ((_attackPreview is not null && ReferenceEquals(_attackPreview.Target, unit))
            || (_attackPresentation is not null && ReferenceEquals(_attackPresentation.Preview.Target, unit)))
            color = Vector4.Lerp(color, new Vector4(1.0f, 0.26f, 0.22f, 1f), 0.35f);

        return new SceneObject(world, color);
    }

    private SceneObject BuildUnitSelectionMarker(Unit unit)
    {
        Vector3 pos = unit.WorldPosition;
        Vector4 color = unit.Stats.ActionPoints.CanAct
            ? new Vector4(0.25f, 1.0f, 0.92f, 1f)
            : new Vector4(0.65f, 0.65f, 0.65f, 1f);
        Matrix4x4 world = Matrix4x4.CreateScale(0.85f, 0.05f, 0.85f) * Matrix4x4.CreateTranslation(pos.X, pos.Y + 0.03f, pos.Z);
        return new SceneObject(world, color);
    }

    private SceneObject BuildCellMarker(GridCoord coord, float thickness, Vector4 color)
    {
        Vector3 xz = _grid.GetCellCenter(coord, 0f);
        float surfaceY = SampleTerrainHeightAtWorld(xz.X, xz.Z);
        Vector3 center = new(xz.X, surfaceY + thickness * 0.5f + 0.02f, xz.Z);
        Matrix4x4 world = Matrix4x4.CreateScale(0.95f, thickness, 0.95f) * Matrix4x4.CreateTranslation(center);
        return new SceneObject(world, color);
    }

    private Vector3 GetUnitWorldPosition(GridCoord coord)
    {
        return _grid.GetCellCenter(coord, _grid.GetCellHeight(coord));
    }

    private SceneObject BuildTerrainAlignedObject(float centerX, float centerZ, float scaleX, float scaleY, float scaleZ, Vector4 color, float surfaceOffset = 0f)
    {
        float baseHeight = SampleMaxTerrainHeightUnderFootprint(centerX, centerZ, scaleX, scaleZ);
        float centerY = baseHeight + surfaceOffset + scaleY * 0.5f;
        Matrix4x4 world = Matrix4x4.CreateScale(scaleX, scaleY, scaleZ) * Matrix4x4.CreateTranslation(centerX, centerY, centerZ);
        return new SceneObject(world, color);
    }

    private float SampleMaxTerrainHeightUnderFootprint(float centerX, float centerZ, float sizeX, float sizeZ)
    {
        float halfX = sizeX * 0.5f;
        float halfZ = sizeZ * 0.5f;
        float[] sampleXs = [centerX - halfX, centerX, centerX + halfX];
        float[] sampleZs = [centerZ - halfZ, centerZ, centerZ + halfZ];
        float maxHeight = 0f;

        foreach (float sampleX in sampleXs)
        {
            foreach (float sampleZ in sampleZs)
                maxHeight = MathF.Max(maxHeight, SampleTerrainHeightAtWorld(sampleX, sampleZ));
        }

        return maxHeight;
    }

    private float SampleTerrainHeightAtWorld(float worldX, float worldZ)
    {
        float gridX = (worldX - _grid.Origin.X) / _grid.CellSize;
        float gridZ = (worldZ - _grid.Origin.Y) / _grid.CellSize;

        int cellX = Math.Clamp((int)MathF.Floor(gridX), 0, _grid.Width - 1);
        int cellZ = Math.Clamp((int)MathF.Floor(gridZ), 0, _grid.Height - 1);
        int nextX = Math.Min(cellX + 1, _grid.Width - 1);
        int nextZ = Math.Min(cellZ + 1, _grid.Height - 1);

        float tx = Math.Clamp(gridX - cellX, 0f, 1f);
        float tz = Math.Clamp(gridZ - cellZ, 0f, 1f);

        float h00 = _grid.GetCellHeight(new GridCoord(cellX, cellZ));
        float h10 = _grid.GetCellHeight(new GridCoord(nextX, cellZ));
        float h01 = _grid.GetCellHeight(new GridCoord(cellX, nextZ));
        float h11 = _grid.GetCellHeight(new GridCoord(nextX, nextZ));

        float hx0 = Lerp(h00, h10, tx);
        float hx1 = Lerp(h01, h11, tx);
        return Lerp(hx0, hx1, tz);
    }

    private bool IsMouseOverShootButton()
    {
        (float left, float top, float width, float height) = GetShootButtonRect();
        return _input.MouseX >= left
            && _input.MouseX <= left + width
            && _input.MouseY >= top
            && _input.MouseY <= top + height;
    }

    private void ToggleShootMode()
    {
        if (!CanUseShootUi())
        {
            _isShootMode = false;
            return;
        }

        _isShootMode = !_isShootMode;
    }

    private bool CanUseShootUi()
    {
        return _turnPhase == TurnPhase.Player
            && _selectedUnit is { IsAlive: true, Team: UnitTeam.Player }
            && !_selectedUnit.IsMoving
            && _selectedUnit.Stats.ActionPoints.CanAct
            && _selectedUnit.Stats.Combat.AttackType == AttackType.Ranged;
    }

    private (float Left, float Top, float Width, float Height) GetShootButtonRect()
    {
        float left = (_swapChain.Width - ShootButtonWidth) * 0.5f;
        float top = _swapChain.Height - ShootButtonHeight - ShootButtonBottomMargin;
        return (left, top, ShootButtonWidth, ShootButtonHeight);
    }

    private static SceneObject BuildUiRect(float centerX, float centerY, float width, float height, Vector4 color)
    {
        Matrix4x4 world = Matrix4x4.CreateScale(width, height, 1f) * Matrix4x4.CreateTranslation(centerX, centerY, UiDepth);
        return new SceneObject(world, color);
    }

    // Maximale Vertex-Anzahl beim Laden — schützt vor hochpolygonen Echtzeit-untauglichen Meshes
    private const int MaxFoliageVertices = 2_000_000;

    private void LoadFoliageMesh(string objPath, ref MeshBuffer mesh, ref bool loaded)
    {
        if (!File.Exists(objPath)) return;
        try
        {
            var (verts, indices) = ObjLoader.Load(objPath);
            if (verts.Length > MaxFoliageVertices)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[ObjLoader] '{Path.GetFileName(objPath)}' hat {verts.Length:N0} Vertices " +
                    $"(Limit: {MaxFoliageVertices:N0}). Bitte in Blender mit Decimate-Modifier reduzieren. " +
                    $"Fallback auf Würfel.");
                return;
            }
            mesh.Upload(verts, indices, _device.Device);
            loaded = true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[ObjLoader] Failed to load '{objPath}': {ex.Message}");
        }
    }

    private ID3D11ShaderResourceView LoadTextureOrFallback(string texturePath)
    {
        if (File.Exists(texturePath))
        {
            try { return TextureLoader.LoadTexture2D(_device.Device, _device.Context, texturePath); }
            catch { }
        }
        return GetFallbackTexture();
    }

    private static string? FindSkyTexturePath()
    {
        if (!Directory.Exists(SkyTextureDirectory))
            return null;

        return Directory
            .EnumerateFiles(SkyTextureDirectory, "*.exr", SearchOption.TopDirectoryOnly)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    private void BuildInstanceBuffers()
    {
        // Alte Buffers freigeben
        _cubeInstanceBuffer?.Dispose();
        _treeInstanceBuffer?.Dispose();
        _boulderInstanceBuffer?.Dispose();
        _cubeInstanceBuffer = _treeInstanceBuffer = _boulderInstanceBuffer = null;

        var cubes    = new List<InstanceData>();
        var trees    = new List<InstanceData>();
        var boulders = new List<InstanceData>();

        foreach (SceneObject obj in _staticSceneObjects)
        {
            var data = new InstanceData { World = obj.World, Color = obj.Color };
            switch (obj.Mesh)
            {
                case MeshType.Tree:    trees.Add(data);    break;
                case MeshType.Boulder: boulders.Add(data); break;
                default:               cubes.Add(data);    break;
            }
        }

        _cubeInstanceCount    = cubes.Count;
        _treeInstanceCount    = trees.Count;
        _boulderInstanceCount = boulders.Count;

        _cubeInstanceBuffer    = CreateImmutableBuffer(cubes);
        _treeInstanceBuffer    = CreateImmutableBuffer(trees);
        _boulderInstanceBuffer = CreateImmutableBuffer(boulders);
    }

    private ID3D11Buffer? CreateImmutableBuffer<T>(List<T> data) where T : unmanaged
    {
        if (data.Count == 0) return null;
        return _device.Device.CreateBuffer(
            [.. data],
            BindFlags.VertexBuffer,
            ResourceUsage.Immutable,
            CpuAccessFlags.None);
    }

    private void Shutdown()
    {
        _device.Context.ClearState();
        _device.Context.Flush();
    }

    private List<SceneObject> BuildEnvironment()
    {
        static Vector4 RGB(float r, float g, float b) => new(r, g, b, 1f);

        return
        [
            BuildTerrainAlignedObject(3f, 3f, 2.0f, 3.0f, 2.0f, RGB(0.55f, 0.54f, 0.57f)),
            BuildTerrainAlignedObject(-4f, 2f, 1.5f, 2.0f, 3.0f, RGB(0.42f, 0.41f, 0.44f)),
            BuildTerrainAlignedObject(-2f, -4f, 3.0f, 1.5f, 1.5f, RGB(0.58f, 0.33f, 0.23f)),
            BuildTerrainAlignedObject(5f, -1f, 1.2f, 2.5f, 1.2f, RGB(0.50f, 0.50f, 0.53f)),
            BuildTerrainAlignedObject(1.0f, -2.0f, 0.8f, 0.8f, 0.8f, RGB(0.60f, 0.49f, 0.28f)),
            BuildTerrainAlignedObject(2.0f, -1.2f, 0.8f, 0.8f, 0.8f, RGB(0.56f, 0.45f, 0.26f)),
            BuildTerrainAlignedObject(0.2f, -3.0f, 0.8f, 0.8f, 0.8f, RGB(0.58f, 0.47f, 0.27f)),
            BuildTerrainAlignedObject(-1.0f, 3.0f, 1.8f, 0.8f, 4.0f, RGB(0.22f, 0.30f, 0.48f)),
            BuildTerrainAlignedObject(5.0f, -2.5f, 0.4f, 2.0f, 0.4f, RGB(0.68f, 0.66f, 0.63f)),
            BuildTerrainAlignedObject(5.0f, -4.5f, 0.4f, 2.0f, 0.4f, RGB(0.68f, 0.66f, 0.63f)),
        ];
    }

    private void BuildTerrain()
    {
        int vertexWidth = _grid.Width + 1;
        int vertexHeight = _grid.Height + 1;
        float[,] cornerHeights = new float[vertexWidth, vertexHeight];

        for (int z = 0; z < vertexHeight; z++)
        {
            for (int x = 0; x < vertexWidth; x++)
            {
                float noise = SampleTerrainNoiseVertex(x, z);
                float edgeFade = GetTerrainEdgeFalloffVertex(x, z);
                float surfaceHeight = 0.12f + noise * 1.8f;
                cornerHeights[x, z] = MathF.Max(0.04f, surfaceHeight - edgeFade * 0.50f);
            }
        }

        for (int z = 0; z < _grid.Height; z++)
        {
            for (int x = 0; x < _grid.Width; x++)
            {
                GridCoord coord = new(x, z);
                float averagedHeight = (
                    cornerHeights[x, z]
                    + cornerHeights[x + 1, z]
                    + cornerHeights[x, z + 1]
                    + cornerHeights[x + 1, z + 1]) * 0.25f;
                _grid.SetCellHeight(coord, averagedHeight);
            }
        }

        Vertex[] vertices = BuildTerrainVertices(cornerHeights);
        uint[] indices = BuildTerrainIndices();
        _terrainMesh.Upload(vertices, indices, _device.Device);
        _hasTerrainMesh = true;
    }

    /// <summary>
    /// Wendet die prozedural generierten Kartendaten auf Grid, Terrain-Mesh,
    /// SceneObjects und BlockedCells an.
    /// </summary>
    private void ApplyMapData(MapData data)
    {
        int cw = _grid.Width;
        int ch = _grid.Height;
        int vw = cw + 1;

        // Grid-Metadaten schreiben
        for (int z = 0; z < ch; z++)
        for (int x = 0; x < cw; x++)
        {
            var coord = new GridCoord(x, z);
            int idx   = z * cw + x;
            _grid.SetCellHeight(coord, data.CellHeights[idx]);
            _grid.SetCellLayerIndex(coord, data.CellLayerIndex[idx]);
            _grid.SetCellType(coord, data.CellTypes[idx]);
        }

        // Flat-Array → 2D für BuildTerrainVertices
        float[,] cornerHeights2D = new float[vw, ch + 1];
        for (int z = 0; z <= ch; z++)
        for (int x = 0; x <= cw; x++)
            cornerHeights2D[x, z] = data.CornerHeights[z * vw + x];

        // Terrain-Mesh neu hochladen
        if (_hasTerrainMesh)
        {
            _terrainMesh.Dispose();
            _terrainMesh = new MeshBuffer();
        }
        Vertex[] vertices = BuildTerrainVertices(cornerHeights2D);
        uint[]   indices  = BuildTerrainIndices();
        _terrainMesh.Upload(vertices, indices, _device.Device);
        _hasTerrainMesh = true;

        // Szene-Objekte + geblockte Zellen übernehmen
        _staticSceneObjects = data.SceneObjects;
        _blockedCells       = data.BlockedCells;
    }

    private List<Unit> BuildUnits(MapData mapData)
    {
        // Spawn-Kandidaten aus MapData nutzen; Fallback auf Kartenmitte
        GridCoord playerPos = mapData.PlayerSpawnCandidates.Count > 0
            ? mapData.PlayerSpawnCandidates[mapData.PlayerSpawnCandidates.Count / 2]
            : new GridCoord(_grid.Width / 2 - 2, _grid.Height / 2);

        GridCoord enemyPos = mapData.EnemySpawnCandidates.Count > 0
            ? mapData.EnemySpawnCandidates[mapData.EnemySpawnCandidates.Count / 2]
            : new GridCoord(_grid.Width / 2 + 3, _grid.Height / 2);

        var ranger = new Unit
        {
            Team = UnitTeam.Player,
            Stats = new UnitStats(
                maxHealth:       4,
                maxActionPoints: 2,
                moveSpeed:       4.5f,
                attackType:      AttackType.Ranged,
                attackDamage:    2,
                attackRange:     8,
                aim:             75,
                critChance:      20,
                critDamage:      2,
                armorPenetration: 0,
                dodge:           10,
                moveRange:       5,
                vision:          10,
                will:            60,
                stability:       55),
            GridPosition  = playerPos,
            WorldPosition = GetUnitWorldPosition(playerPos),
        };

        var grunt = new Unit
        {
            Team = UnitTeam.Enemy,
            Stats = new UnitStats(
                maxHealth:       5,
                maxActionPoints: 2,
                moveSpeed:       4.0f,
                attackType:      AttackType.Melee,
                attackDamage:    3,
                attackRange:     1,
                aim:             85,
                critChance:      10,
                critDamage:      2,
                armor:           1,
                armorPenetration: 0,
                dodge:           5,
                moveRange:       4,
                vision:          7,
                will:            40,
                stability:       70),
            GridPosition  = enemyPos,
            WorldPosition = GetUnitWorldPosition(enemyPos),
        };

        return [ranger, grunt];
    }

    private Vertex[] BuildTerrainVertices(float[,] cornerHeights)
    {
        int vertexWidth = _grid.Width + 1;
        int vertexHeight = _grid.Height + 1;
        var vertices = new Vertex[vertexWidth * vertexHeight];

        for (int z = 0; z < vertexHeight; z++)
        {
            for (int x = 0; x < vertexWidth; x++)
            {
                Vector3 position = GetTerrainVertexPosition(x, z, cornerHeights[x, z]);
                Vector3 normal = CalculateTerrainNormal(x, z, cornerHeights);
                Vector2 uv = new(
                    x * TerrainUvTiling,
                    z * TerrainUvTiling);
                vertices[z * vertexWidth + x] = new Vertex(position, normal, uv);
            }
        }

        return vertices;
    }

    private uint[] BuildTerrainIndices()
    {
        var indices = new uint[_grid.Width * _grid.Height * 6];
        int vertexWidth = _grid.Width + 1;
        int index = 0;

        for (int z = 0; z < _grid.Height; z++)
        {
            for (int x = 0; x < _grid.Width; x++)
            {
                uint topLeft = (uint)(z * vertexWidth + x);
                uint topRight = topLeft + 1;
                uint bottomLeft = (uint)((z + 1) * vertexWidth + x);
                uint bottomRight = bottomLeft + 1;

                indices[index++] = topLeft;
                indices[index++] = bottomLeft;
                indices[index++] = topRight;
                indices[index++] = topRight;
                indices[index++] = bottomLeft;
                indices[index++] = bottomRight;
            }
        }

        return indices;
    }

    private Vector3 GetTerrainVertexPosition(int x, int z, float height)
    {
        return new Vector3(
            _grid.Origin.X + x * _grid.CellSize,
            height,
            _grid.Origin.Y + z * _grid.CellSize);
    }

    private Vector3 CalculateTerrainNormal(int x, int z, float[,] cornerHeights)
    {
        int maxX = _grid.Width;
        int maxZ = _grid.Height;

        float left = cornerHeights[Math.Max(0, x - 1), z];
        float right = cornerHeights[Math.Min(maxX, x + 1), z];
        float down = cornerHeights[x, Math.Max(0, z - 1)];
        float up = cornerHeights[x, Math.Min(maxZ, z + 1)];

        Vector3 normal = new(
            left - right,
            2f * _grid.CellSize,
            down - up);
        return normal.LengthSquared() <= 0.0001f ? Vector3.UnitY : Vector3.Normalize(normal);
    }

    private static float SampleTerrainNoiseVertex(int x, int z)
    {
        float nx = x * 0.072f;
        float nz = z * 0.072f;
        float low = ValueNoise(nx, nz);
        float medium = ValueNoise(nx * 2.0f + 17.3f, nz * 2.0f + 29.6f);
        float high = ValueNoise(nx * 3.8f + 83.5f, nz * 3.8f + 11.4f);
        float ridge = 1f - MathF.Abs(ValueNoise(nx * 1.4f + 52.2f, nz * 1.4f + 9.7f) * 2f - 1f);
        return Math.Clamp(low * 0.56f + medium * 0.28f + high * 0.08f + ridge * 0.22f, 0f, 1f);
    }

    private static float GetTerrainEdgeFalloffVertex(int x, int z)
    {
        float dx = MathF.Min(x, TerrainWidth - x) / (TerrainWidth * 0.5f);
        float dz = MathF.Min(z, TerrainHeight - z) / (TerrainHeight * 0.5f);
        float edge = Math.Clamp(MathF.Min(dx, dz), 0f, 1f);
        return 1f - edge;
    }

    private static float SampleTerrainNoise(int x, int z)
    {
        float nx = x * 0.085f;
        float nz = z * 0.085f;
        float low = ValueNoise(nx, nz);
        float medium = ValueNoise(nx * 2.1f + 19.7f, nz * 2.1f + 31.4f);
        float high = ValueNoise(nx * 4.7f + 71.2f, nz * 4.7f + 14.8f);
        float ridge = 1f - MathF.Abs(ValueNoise(nx * 1.3f + 44.1f, nz * 1.3f + 8.9f) * 2f - 1f);
        return Math.Clamp(low * 0.55f + medium * 0.30f + high * 0.10f + ridge * 0.20f, 0f, 1f);
    }

    private static float GetTerrainEdgeFalloff(int x, int z)
    {
        float dx = MathF.Min(x, TerrainWidth - 1 - x) / (TerrainWidth * 0.5f);
        float dz = MathF.Min(z, TerrainHeight - 1 - z) / (TerrainHeight * 0.5f);
        float edge = Math.Clamp(MathF.Min(dx, dz), 0f, 1f);
        return 1f - edge;
    }

    private static Vector4 GetTerrainColor(float noise, float edgeFade, float surfaceHeight)
    {
        Vector3 low = new(0.18f, 0.29f, 0.13f);
        Vector3 high = new(0.42f, 0.55f, 0.28f);
        Vector3 ridge = new(0.55f, 0.58f, 0.42f);
        Vector3 edge = new(0.14f, 0.23f, 0.10f);
        Vector3 baseColor = Vector3.Lerp(low, high, noise);
        baseColor = Vector3.Lerp(baseColor, ridge, Math.Clamp((surfaceHeight - 1.0f) / 0.8f, 0f, 1f) * 0.45f);
        baseColor = Vector3.Lerp(baseColor, edge, edgeFade * 0.55f);
        return new Vector4(baseColor, 1f);
    }

    private static float ValueNoise(float x, float z)
    {
        int x0 = (int)MathF.Floor(x);
        int z0 = (int)MathF.Floor(z);
        int x1 = x0 + 1;
        int z1 = z0 + 1;

        float tx = SmoothStep(x - x0);
        float tz = SmoothStep(z - z0);

        float v00 = HashToUnitFloat(x0, z0);
        float v10 = HashToUnitFloat(x1, z0);
        float v01 = HashToUnitFloat(x0, z1);
        float v11 = HashToUnitFloat(x1, z1);

        float vx0 = Lerp(v00, v10, tx);
        float vx1 = Lerp(v01, v11, tx);
        return Lerp(vx0, vx1, tz);
    }

    private static float HashToUnitFloat(int x, int z)
    {
        uint hash = (uint)(x * 374761393 + z * 668265263);
        hash = (hash ^ (hash >> 13)) * 1274126177u;
        hash ^= hash >> 16;
        return (hash & 0x00FFFFFF) / 16777215f;
    }

    private static float SmoothStep(float t)
    {
        return t * t * (3f - 2f * t);
    }

    private static float Lerp(float a, float b, float t)
    {
        return a + (b - a) * t;
    }

    private HashSet<GridCoord> BuildStaticBlockedCells()
    {
        var blocked = new HashSet<GridCoord>();

        foreach (SceneObject obj in _staticSceneObjects)
        {
            if (!TryGetFootprint(obj.World, out float minX, out float maxX, out float minZ, out float maxZ))
                continue;

            int startX = Math.Max(0, (int)MathF.Floor((minX - _grid.Origin.X) / _grid.CellSize));
            int endX = Math.Min(_grid.Width - 1, (int)MathF.Ceiling((maxX - _grid.Origin.X) / _grid.CellSize) - 1);
            int startZ = Math.Max(0, (int)MathF.Floor((minZ - _grid.Origin.Y) / _grid.CellSize));
            int endZ = Math.Min(_grid.Height - 1, (int)MathF.Ceiling((maxZ - _grid.Origin.Y) / _grid.CellSize) - 1);

            for (int z = startZ; z <= endZ; z++)
            for (int x = startX; x <= endX; x++)
                blocked.Add(new GridCoord(x, z));
        }

        return blocked;
    }

    private static bool TryGetFootprint(Matrix4x4 world, out float minX, out float maxX, out float minZ, out float maxZ)
    {
        float scaleY = MathF.Abs(world.M22);
        if (scaleY <= 0.25f)
        {
            minX = maxX = minZ = maxZ = 0f;
            return false;
        }

        float halfX = MathF.Abs(world.M11) * 0.5f;
        float halfZ = MathF.Abs(world.M33) * 0.5f;
        float centerX = world.M41;
        float centerZ = world.M43;

        minX = centerX - halfX;
        maxX = centerX + halfX;
        minZ = centerZ - halfZ;
        maxZ = centerZ + halfZ;
        return true;
    }

    /// <summary>
    /// Formatiert die akkumulierte Spielzeit als "Tag X  HH:MM".
    /// Bei &lt; 1 Tag wird nur "HH:MM" angezeigt.
    /// </summary>
    // Spielwelt startet am 01.01.2060 00:00 (Dämonenkönig erschien 2 Monate später)
    private static readonly DateTime GameStartDate = new(2060, 1, 1, 0, 0, 0);

    private string FormatGameClock(double gameWorldSec)
    {
        DateTime now = GameStartDate + TimeSpan.FromSeconds(gameWorldSec);
        return $"{now:dd.MM.yyyy}  {now:HH:mm}";
    }

    private static Quaternion CreateGlobeRotation(float longitudeDeg, float latitudeDeg)
    {
        Vector3 target = GeoToSphereDirection(longitudeDeg, latitudeDeg);
        Vector3 front = -Vector3.UnitZ;
        float dot = Math.Clamp(Vector3.Dot(target, front), -1f, 1f);

        Quaternion alignFront;
        if (dot > 0.9999f)
        {
            alignFront = Quaternion.Identity;
        }
        else if (dot < -0.9999f)
        {
            alignFront = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI);
        }
        else
        {
            Vector3 axis = Vector3.Normalize(Vector3.Cross(target, front));
            float angle = MathF.Acos(dot);
            alignFront = Quaternion.CreateFromAxisAngle(axis, angle);
        }

        Vector3 northTangent = Vector3.UnitY - Vector3.Dot(Vector3.UnitY, target) * target;
        northTangent = northTangent.LengthSquared() > 1e-6f
            ? Vector3.Normalize(northTangent)
            : Vector3.UnitY;

        Vector3 alignedNorth = Vector3.Normalize(Vector3.Transform(northTangent, alignFront));
        float rollAngle = MathF.Atan2(
            Vector3.Dot(Vector3.Cross(alignedNorth, Vector3.UnitY), front),
            Math.Clamp(Vector3.Dot(alignedNorth, Vector3.UnitY), -1f, 1f));
        Quaternion keepNorthUp = Quaternion.CreateFromAxisAngle(front, rollAngle);

        return Quaternion.Normalize(keepNorthUp * alignFront);
    }

    private static Quaternion ComposeGlobeRotation(float yaw, float pitch)
        => Quaternion.Normalize(
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch)
            * Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)
            * GlobeDefaultRotation);

    private Quaternion ComposeGlobeRotationFromBase(float yaw, float pitch)
        => Quaternion.Normalize(
            Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch)
            * Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw)
            * _globeBaseRotation);

    private static Vector3 GeoToSphereDirection(float longitudeDeg, float latitudeDeg)
    {
        float lon = longitudeDeg * MathF.PI / 180f;
        float lat = latitudeDeg * MathF.PI / 180f;
        float cosLat = MathF.Cos(lat);

        return Vector3.Normalize(new Vector3(
            -cosLat * MathF.Cos(lon),
             MathF.Sin(lat),
             cosLat * MathF.Sin(lon)));
    }

    private static Vertex[] BuildSphereVertices(int stacks = 32, int slices = 32)
    {
        var verts = new List<Vertex>();
        for (int i = 0; i <= stacks; i++)
        {
            float phi = MathF.PI * i / stacks;
            for (int j = 0; j <= slices; j++)
            {
                float theta = 2f * MathF.PI * j / slices;
                float x = MathF.Sin(phi) * MathF.Cos(theta);
                float y = MathF.Cos(phi);
                float z = MathF.Sin(phi) * MathF.Sin(theta);
                var n = new Vector3(x, y, z);
                // v invertiert: LoadTexture2D flippt vertikal, Sphere-UVs erwarten v=0 oben
                verts.Add(new Vertex(n, n, new Vector2(1f - (float)j / slices, 1f - (float)i / stacks)));
            }
        }
        return [.. verts];
    }

    private static uint[] BuildSphereIndices(int stacks = 32, int slices = 32)
    {
        var idx = new List<uint>();
        uint stride = (uint)(slices + 1);
        for (uint i = 0; i < stacks; i++)
        {
            for (uint j = 0; j < slices; j++)
            {
                uint a = i * stride + j;
                uint b = a + 1;
                uint c = (i + 1) * stride + j;
                uint d = c + 1;
                idx.Add(a); idx.Add(c); idx.Add(b);
                idx.Add(b); idx.Add(c); idx.Add(d);
            }
        }
        return [.. idx];
    }

    private static Vertex[] BuildCubeVertices()
    {
        static Vertex V(float px, float py, float pz, float nx, float ny, float nz, float u, float v)
            => new(new Vector3(px, py, pz), new Vector3(nx, ny, nz), new Vector2(u, v));

        float h = 0.5f;
        return
        [
            V(-h,-h, h, 0,0,1, 0,1), V( h,-h, h, 0,0,1, 1,1), V( h, h, h, 0,0,1, 1,0), V(-h, h, h, 0,0,1, 0,0),
            V( h,-h,-h, 0,0,-1, 0,1), V(-h,-h,-h, 0,0,-1, 1,1), V(-h, h,-h, 0,0,-1, 1,0), V( h, h,-h, 0,0,-1, 0,0),
            V( h,-h, h, 1,0,0, 0,1), V( h,-h,-h, 1,0,0, 1,1), V( h, h,-h, 1,0,0, 1,0), V( h, h, h, 1,0,0, 0,0),
            V(-h,-h,-h,-1,0,0, 0,1), V(-h,-h, h,-1,0,0, 1,1), V(-h, h, h,-1,0,0, 1,0), V(-h, h,-h,-1,0,0, 0,0),
            V(-h, h, h, 0,1,0, 0,1), V( h, h, h, 0,1,0, 1,1), V( h, h,-h, 0,1,0, 1,0), V(-h, h,-h, 0,1,0, 0,0),
            V(-h,-h,-h, 0,-1,0, 0,1), V( h,-h,-h, 0,-1,0, 1,1), V( h,-h, h, 0,-1,0, 1,0), V(-h,-h, h, 0,-1,0, 0,0),
        ];
    }

    private static uint[] BuildCubeIndices()
    {
        var indices = new uint[36];
        for (uint face = 0; face < 6; face++)
        {
            uint b = face * 4;
            uint i = face * 6;
            indices[i + 0] = b + 0; indices[i + 1] = b + 1; indices[i + 2] = b + 2;
            indices[i + 3] = b + 0; indices[i + 4] = b + 2; indices[i + 5] = b + 3;
        }
        return indices;
    }

    private void AcceptMission(ActiveMission mission)
    {
        _missionCooldownGameSec = MissionCooldownDuration;

        var ctx = new MissionContext
        {
            Biome = MapBiomeFromMission(mission),
            Seed  = Random.Shared.Next(),
        };
        _activeMissions.Remove(mission);
        _selectedMission = null;
        _timeSprintOn    = false;
        _timeScale       = 1f;
        _currentMissionContext = ctx;
        StartNewMission(ctx);
        _appState = AppState.InGame;
    }

    private static BiomeType MapBiomeFromMission(ActiveMission m) => m.Biome switch
    {
        MissionBiome.Urban       => BiomeType.City,
        MissionBiome.Forest      => BiomeType.Forest,
        MissionBiome.Desert      => BiomeType.Desert,
        MissionBiome.Arctic      => BiomeType.Village,   // snowy village, closest available
        MissionBiome.Underground => BiomeType.Village,
        _                        => BiomeType.Forest,
    };

    private void TrySpawnMission()
    {
        if (_countryDb is null || _globePickingMap is null) return;

        var candidates = _countryDb.All
            .Where(c => c.ClusterId == null && c.Polygons.Count > 0)
            .Where(c => !_activeMissions.Any(m => m.CountryId == c.Id))
            .ToList();
        if (candidates.Count == 0) return;

        var rng     = Random.Shared;
        var country = candidates[rng.Next(candidates.Count)];
        var (lon, lat) = ComputeCentroid(country);

        float sunRad = _sunLongitudeDeg * MathF.PI / 180f;
        var sunLocal = Vector3.Normalize(new Vector3(MathF.Cos(sunRad), 0.28f, MathF.Sin(sunRad)));
        bool isNight = Vector3.Dot(sunLocal, GeoToSphereDirection(lon, lat)) <= 0f;

        _activeMissions.Add(new ActiveMission
        {
            CountryId    = country.Id,
            Longitude    = lon,
            Latitude     = lat,
            Type         = (MissionEventType)rng.Next(1, 7),  // 1-6 (kein Clear)
            Difficulty   = (MissionDifficulty)rng.Next(4),
            Biome        = ChooseBiome(lat, rng),
            IsNight      = isNight,
            CountryName  = _countryDb.GetDisplayName(country),
            SpawnedAtSec = _gameWorldSec,
        });

        _timeSprintOn        = false;
        _timeScale           = 1f;
        _globeRotationTarget = CreateGlobeRotation(lon, lat);
    }

    private static MissionBiome ChooseBiome(float lat, Random rng)
    {
        if (MathF.Abs(lat) > 60f) return MissionBiome.Arctic;
        if (MathF.Abs(lat) < 30f) return rng.Next(2) == 0 ? MissionBiome.Desert : MissionBiome.Urban;
        return rng.Next(2) == 0 ? MissionBiome.Urban : MissionBiome.Forest;
    }

    private static (float Lon, float Lat) ComputeCentroid(CountryInfo c)
    {
        var poly = c.Polygons.OrderByDescending(p => p.Count).First();
        double sumLon = 0, sumLat = 0;
        foreach (var (lo, la) in poly) { sumLon += lo; sumLat += la; }
        return ((float)(sumLon / poly.Count), (float)(sumLat / poly.Count));
    }

    public void Dispose()
    {
        bool terrainUsesWhiteFallback = ReferenceEquals(_terrainTextureSrv, _whiteTextureSrv);
        bool skyUsesWhiteFallback     = ReferenceEquals(_skyTextureSrv,     _whiteTextureSrv);
        bool treeUsesWhiteFallback    = ReferenceEquals(_treeDiffuseSrv,    _whiteTextureSrv);
        bool boulderUsesWhiteFallback = ReferenceEquals(_boulderDiffuseSrv, _whiteTextureSrv);

        _victoryOverlaySrv?.Dispose();
        _defeatOverlaySrv?.Dispose();
        _victoryHintSrv?.Dispose();
        _defeatHintSrv?.Dispose();
        _startScreen?.Dispose();
        _pauseScreen?.Dispose();
        _saveLoadScreen?.Dispose();
        _baseScreen?.Dispose();
        _baseRenderer3D?.Dispose();
        _worldMapScreen?.Dispose();
        _globePickingMap?.Dispose();
        _globePs?.Dispose();
        _globeVs?.Dispose();
        _ui2dPs?.Dispose();
        _ui2dVs?.Dispose();
        _cubeInstanceBuffer?.Dispose();
        _treeInstanceBuffer?.Dispose();
        _boulderInstanceBuffer?.Dispose();
        _instancedInputLayout?.Dispose();
        _instancedPs?.Dispose();
        _instancedVs?.Dispose();
        if (!skyUsesWhiteFallback)     _skyTextureSrv?.Dispose();
        if (!terrainUsesWhiteFallback) _terrainTextureSrv?.Dispose();
        if (!treeUsesWhiteFallback)    _treeDiffuseSrv?.Dispose();
        if (!boulderUsesWhiteFallback) _boulderDiffuseSrv?.Dispose();
        _earthDaySrv?.Dispose();
        _earthNightSrv?.Dispose();
        _earthCloudsSrv?.Dispose();
        _earthSpecSrv?.Dispose();
        _globeParamsCB?.Dispose();
        _whiteTextureSrv?.Dispose();
        _terrainSampler?.Dispose();
        if (_hasTerrainMesh) _terrainMesh.Dispose();
        if (_hasTreeMesh)    _treeMesh.Dispose();
        if (_hasBoulderMesh) _boulderMesh.Dispose();
        _cubeMesh.Dispose();
        _globeMesh.Dispose();
        _skyFrameCB?.Dispose();
        _perObjectCB?.Dispose();
        _perFrameCB?.Dispose();
        _overlayDepthState?.Dispose();
        _worldDepthState?.Dispose();
        _uiRasterizerState?.Dispose();
        _skyRasterizerState?.Dispose();
        _rasterizerState?.Dispose();
        _inputLayout?.Dispose();
        _skyPs?.Dispose();
        _skyVs?.Dispose();
        _shaderLib.Dispose();
        _swapChain.Dispose();
        _device.Dispose();
        _window.Dispose();
    }
}
