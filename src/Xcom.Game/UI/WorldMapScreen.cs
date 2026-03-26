using System.Numerics;
using System.Runtime.InteropServices;
using ImageMagick;
using ImageMagick.Drawing;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Xcom.Engine.Renderer.Resources;
using Xcom.Game.WorldMap;

namespace Xcom.Game.UI;

public enum WorldMapAction { None, StartMission, NextTurn }

/// <summary>
/// Weltkarten-Overlay: 24h-Uhr unten mittig, Detail-Panel rechts bei Länderauswahl.
/// Der Globus selbst wird als 3D-Kugel in RenderWorldMapPass gerendert.
/// </summary>
public sealed class WorldMapScreen : IDisposable
{
    private readonly ID3D11Device _device;
    private readonly string       _fontBold;
    private readonly string       _fontNormal;
    private readonly WorldMapData _data;

    // Uhr + Sprint-Anzeige
    private TextSrv _clockSrv;
    private string  _lastClockText  = "";
    private TextSrv? _sprintSrv;
    private bool    _lastSprintOn   = false;

    // Detail-Panel (null wenn kein Land ausgewählt)
    private CountryInfo?     _selectedCountry;
    private CountryDatabase? _countryDb;
    private TextSrv?         _panelSrv;
    private uint             _lastSelectedId;

    // Freiräum-Indikator (unten rechts)
    private TextSrv? _clearingPanelSrv;
    private string   _lastClearingKey = "";
    private const int ClearPanelW = 240;

    // Mission-Icons + Mission-Detailfenster
    private TextSrv?        _missionIconSrv;
    private TextSrv?        _missionPanelSrv;
    private ActiveMission?  _lastMissionForPanel;

    // Panel-Dimensionen (Pixel)
    private const int PanelW         = 320;
    private const int PanelH         = 220;
    private const int PanelMargin    =  24;
    private const int MissionPanelW  = 340;
    private const int MissionPanelH  = 260;

    // "Einsatz annehmen"-Button: exakte Positionen (shared zwischen Render + Hit-Test)
    private const int MissionBtnSideMargin = 14;
    private const int MissionBtnH          = 36;
    private const int MissionBtnY          = MissionPanelH - MissionBtnH - 14;  // = 210

    public WorldMapScreen(ID3D11Device device, WorldMapData data, string fontBold, string fontNormal)
    {
        _device     = device;
        _fontBold   = fontBold;
        _fontNormal = fontNormal;
        _data       = data;
        _clockSrv      = RenderClockTexture("00:00");
        _lastClockText = "";
    }

    /// <summary>Setzt das ausgewählte Land; löst Neuzeichnen des Detail-Panels aus.</summary>
    public void SetSelectedCountry(CountryInfo? country, CountryDatabase? db)
    {
        _selectedCountry = country;
        _countryDb       = db;
    }

    public WorldMapAction Update(int mouseX, int mouseY, bool leftClicked, bool escape)
        => WorldMapAction.None;

    /// <summary>
    /// Returns true if the "Einsatz annehmen" button inside the mission detail panel was clicked.
    /// Call this only when lmbJustReleased and a mission is currently selected.
    /// </summary>
    public bool IsAcceptMissionClick(int mouseX, int mouseY, int screenH)
    {
        if (_lastMissionForPanel == null) return false;
        float py      = (screenH - MissionPanelH) / 2f;
        int btnLeft   = PanelMargin + MissionBtnSideMargin;
        int btnRight  = PanelMargin + MissionPanelW - MissionBtnSideMargin;
        int btnTop    = (int)(py + MissionBtnY);
        int btnBottom = (int)(py + MissionBtnY + MissionBtnH);
        return mouseX >= btnLeft && mouseX <= btnRight
            && mouseY >= btnTop  && mouseY <= btnBottom;
    }

    /// <summary>Returns true if the click is anywhere inside the mission panel area.</summary>
    public bool IsInsideMissionPanel(int mouseX, int mouseY, int screenH)
    {
        if (_lastMissionForPanel == null) return false;
        float py = (screenH - MissionPanelH) / 2f;
        return mouseX >= PanelMargin && mouseX <= PanelMargin + MissionPanelW
            && mouseY >= (int)py     && mouseY <= (int)(py + MissionPanelH);
    }

    /// <summary>Füllt <paramref name="elements"/> mit den UI-Elementen für diesen Frame.</summary>
    public void BuildElements(
        int screenW, int screenH,
        List<(Matrix4x4 World, Vector4 Color, ID3D11ShaderResourceView? Srv)> elements,
        string clockText, bool sprintOn,
        IReadOnlyList<ActiveMission> missionIcons,
        ActiveMission? selectedMission,
        IReadOnlyList<(string Label, int TurnsRem, int TurnsTotal)>? clearingOps = null)
    {
        elements.Clear();

        // Uhr aktualisieren wenn sich der Text geändert hat
        if (clockText != _lastClockText)
        {
            _clockSrv.Dispose();
            _clockSrv      = RenderClockTexture(clockText);
            _lastClockText = clockText;
        }

        // Uhr zentriert am unteren Rand
        float cx = (screenW - _clockSrv.Width)  / 2f;
        float cy = screenH  - _clockSrv.Height - 24f;
        AddSrv(elements, _clockSrv, cx, cy, 0.02f);

        // Sprint-Anzeige: "▶▶ SPRINT" links neben der Uhr, nur wenn aktiv
        if (sprintOn != _lastSprintOn)
        {
            _sprintSrv?.Dispose();
            _sprintSrv    = sprintOn ? RenderSprintTexture() : null;
            _lastSprintOn = sprintOn;
        }
        if (sprintOn && _sprintSrv is { } sprint)
        {
            float sx = cx - sprint.Width - 16f;
            float sy = cy + (_clockSrv.Height - sprint.Height) / 2f;
            AddSrv(elements, sprint, sx, sy, 0.02f);
        }

        // Mission-Icons: "!" an den projizierten Globus-Positionen
        _missionIconSrv ??= RenderMissionIconTexture();
        foreach (var m in missionIcons)
        {
            if (!m.Visible) continue;
            float ix = m.ScreenX - _missionIconSrv.Value.Width  / 2f;
            float iy = m.ScreenY - _missionIconSrv.Value.Height / 2f;
            AddSrv(elements, _missionIconSrv.Value, ix, iy, 0.01f);
        }

        // Mission-Detailfenster links, wenn eine Mission ausgewählt ist
        if (selectedMission != _lastMissionForPanel)
        {
            _missionPanelSrv?.Dispose();
            _missionPanelSrv     = selectedMission != null ? RenderMissionPanelTexture(selectedMission) : null;
            _lastMissionForPanel = selectedMission;
        }
        if (selectedMission != null && _missionPanelSrv.HasValue)
        {
            float px = PanelMargin;
            float py = (screenH - MissionPanelH) / 2f;
            AddSrv(elements, _missionPanelSrv.Value, px, py, 0.01f);
        }

        // Detail-Panel rechts, wenn ein Land ausgewählt ist
        uint selId = _selectedCountry?.Id ?? 0;
        if (_selectedCountry is not null)
        {
            if (selId != _lastSelectedId)
            {
                _panelSrv?.Dispose();
                _panelSrv      = RenderPanelTexture(_selectedCountry, _countryDb);
                _lastSelectedId = selId;
            }

            if (_panelSrv.HasValue)
            {
                float px = screenW - PanelW - PanelMargin;
                float py = (screenH - PanelH) / 2f;
                AddSrv(elements, _panelSrv.Value, px, py, 0.02f);
            }
        }
        else if (_lastSelectedId != 0)
        {
            _panelSrv?.Dispose();
            _panelSrv       = null;
            _lastSelectedId = 0;
        }

        // Freiräum-Indikator (unten rechts)
        clearingOps ??= [];
        string clearKey = string.Join("|", clearingOps.Select(e => $"{e.Label}:{e.TurnsRem}/{e.TurnsTotal}"));
        if (clearKey != _lastClearingKey)
        {
            _clearingPanelSrv?.Dispose();
            _clearingPanelSrv = clearingOps.Count > 0 ? RenderClearingPanelTexture(clearingOps) : null;
            _lastClearingKey  = clearKey;
        }
        if (_clearingPanelSrv.HasValue)
        {
            float cpx = screenW - _clearingPanelSrv.Value.Width  - PanelMargin;
            float cpy = screenH - _clearingPanelSrv.Value.Height - PanelMargin;
            AddSrv(elements, _clearingPanelSrv.Value, cpx, cpy, 0.02f);
        }
    }

    public void Dispose()
    {
        _clockSrv.Dispose();
        _sprintSrv?.Dispose();
        _panelSrv?.Dispose();
        _missionIconSrv?.Dispose();
        _missionPanelSrv?.Dispose();
        _clearingPanelSrv?.Dispose();
    }

    // ---- Detail-Panel ----

    private TextSrv RenderPanelTexture(CountryInfo country, CountryDatabase? db)
    {
        string displayName = db?.GetDisplayName(country) ?? country.DisplayName;
        string iso         = string.IsNullOrEmpty(country.Iso) ? "" : $"[{country.Iso}]";

        string clusterLine = "";
        if (country.ClusterId is not null
            && db?.Clusters.TryGetValue(country.ClusterId, out var cluster) == true)
            clusterLine = cluster.DisplayName;

        var propLines = country.Properties
            .Where(kv => !kv.Key.StartsWith('_') && !string.IsNullOrEmpty(kv.Value))
            .Select(kv => $"{kv.Key}: {kv.Value}")
            .ToList();

        // Dunkles semi-transparentes Hintergrundpanel
        using var img = new MagickImage(new MagickColor("#1A1A2EE0"), (uint)PanelW, (uint)PanelH);

        // Rand
        img.Draw(new Drawables()
            .StrokeColor(new MagickColor("#4488FFAA"))
            .StrokeWidth(1.5)
            .FillColor(MagickColors.None)
            .Rectangle(1, 1, PanelW - 2, PanelH - 2));

        // Länder-Name (groß, oben)
        string title = displayName.Length > 26 ? displayName[..26] + "…" : displayName;
        DrawLabel(img, $"{title}  {iso}", 16, 32, 20, new MagickColor("#FFFFFF"), bold: true);

        // Trennlinie
        img.Draw(new Drawables()
            .StrokeColor(new MagickColor("#4488FF88"))
            .StrokeWidth(1)
            .Line(14, 48, PanelW - 14, 48));

        // Cluster-Zeile
        int lineY = 66;
        if (!string.IsNullOrEmpty(clusterLine))
        {
            DrawLabel(img, $"Gruppe: {clusterLine}", 16, lineY, 13, new MagickColor("#99BBFF"), bold: false);
            lineY += 22;
        }

        // Eigenschaften
        foreach (var line in propLines.Take(6))
        {
            DrawLabel(img, line, 16, lineY, 13, new MagickColor("#DDDDDD"), bold: false);
            lineY += 20;
        }

        img.Flip();   // für LoadTexture2D-Konvention

        byte[] pixels = img.GetPixels().ToByteArray(PixelMapping.RGBA)
            ?? throw new InvalidOperationException("Failed to extract panel pixels");

        return UploadTexture(pixels, PanelW, PanelH);
    }

    private void DrawLabel(MagickImage img, string text, int x, int y,
        double fontSize, MagickColor color, bool bold, int panelWidth = PanelW)
    {
        img.Settings.Font          = bold ? _fontBold : _fontNormal;
        img.Settings.FontPointsize = fontSize;
        img.Settings.FillColor     = color;
        img.Annotate(text, new MagickGeometry(x, y, (uint)(panelWidth - x * 2), 30u), Gravity.Northwest);
    }

    // ---- Mission-Icon ----

    private TextSrv RenderMissionIconTexture()
        => TextRenderer.RenderText(_device, "!", _fontBold, 30,
               new MagickColor(255, 80, 20), paddingX: 10, paddingY: 6);

    // ---- Mission-Detailfenster ----

    private TextSrv RenderMissionPanelTexture(ActiveMission m)
    {
        string typeName = m.Type switch
        {
            MissionEventType.Dungeon          => "Dungeon",
            MissionEventType.MonsterOutbreak  => "Monsterausbruch",
            MissionEventType.DemonOutpost     => "Dämonenvorposten",
            MissionEventType.ThreatenedRegion => "Bedrohte Region",
            MissionEventType.RareResource     => "Seltene Ressource",
            MissionEventType.EliteEnemy       => "Elite-Gegner",
            _                                 => "Einsatz",
        };
        string diffName = m.Difficulty switch
        {
            MissionDifficulty.Easy    => "Leicht",
            MissionDifficulty.Medium  => "Mittel",
            MissionDifficulty.Hard    => "Schwer",
            MissionDifficulty.Extreme => "Extrem",
            _                         => "",
        };
        string biomeName = m.Biome switch
        {
            MissionBiome.Urban       => "Stadtgebiet",
            MissionBiome.Forest      => "Wald",
            MissionBiome.Desert      => "Wüste",
            MissionBiome.Arctic      => "Arktis",
            MissionBiome.Ocean       => "Ozean",
            MissionBiome.Underground => "Unterirdisch",
            _                        => "",
        };
        string timeStr = m.IsNight ? "\u263d Nacht" : "\u2600 Tag";

        using var img = new MagickImage(new MagickColor("#1A1A2EE0"), (uint)MissionPanelW, (uint)MissionPanelH);

        img.Draw(new Drawables()
            .StrokeColor(new MagickColor("#FF6633AA"))
            .StrokeWidth(1.5)
            .FillColor(MagickColors.None)
            .Rectangle(1, 1, MissionPanelW - 2, MissionPanelH - 2));

        string title = typeName.Length > 24 ? typeName[..24] + "…" : typeName;
        DrawLabel(img, $"! {title}", 16, 30, 18, new MagickColor("#FF8844"), bold: true, MissionPanelW);

        img.Draw(new Drawables()
            .StrokeColor(new MagickColor("#FF663388"))
            .StrokeWidth(1)
            .Line(14, 48, MissionPanelW - 14, 48));

        int lineY = 66;
        DrawLabel(img, $"Land:           {m.CountryName}", 16, lineY, 13, new MagickColor("#DDDDDD"), false, MissionPanelW); lineY += 22;
        DrawLabel(img, $"Schwierigkeit:  {diffName}",      16, lineY, 13, new MagickColor("#FFDD88"), false, MissionPanelW); lineY += 22;
        DrawLabel(img, $"Biom:           {biomeName}",     16, lineY, 13, new MagickColor("#DDDDDD"), false, MissionPanelW); lineY += 22;
        DrawLabel(img, $"Uhrzeit:        {timeStr}",       16, lineY, 13, new MagickColor("#AADDFF"), false, MissionPanelW);

        // "Einsatz annehmen"-Button (exakte Position: MissionBtnY)
        int bx1 = MissionBtnSideMargin;
        int bx2 = MissionPanelW - MissionBtnSideMargin;
        int by1 = MissionBtnY;
        int by2 = MissionBtnY + MissionBtnH;

        // Button-Hintergrund (grün gefüllt)
        img.Draw(new Drawables()
            .FillColor(new MagickColor("#1B5E20"))
            .StrokeColor(MagickColors.None)
            .Rectangle(bx1, by1, bx2, by2));

        // Obere helle Kante (Highlight)
        img.Draw(new Drawables()
            .StrokeColor(new MagickColor("#4CAF50"))
            .StrokeWidth(1.5)
            .FillColor(MagickColors.None)
            .Line(bx1 + 1, by1 + 1, bx2 - 1, by1 + 1));

        // Rahmen
        img.Draw(new Drawables()
            .StrokeColor(new MagickColor("#4CAF50"))
            .StrokeWidth(1.5)
            .FillColor(MagickColors.None)
            .Rectangle(bx1, by1, bx2, by2));

        // Button-Text zentriert
        img.Settings.Font          = _fontBold;
        img.Settings.FontPointsize = 14;
        img.Settings.FillColor     = MagickColors.White;
        img.Annotate("Einsatz annehmen",
            new MagickGeometry(bx1, by1, (uint)(bx2 - bx1), (uint)MissionBtnH),
            Gravity.Center);

        img.Flip();
        byte[] pixels = img.GetPixels().ToByteArray(PixelMapping.RGBA)
            ?? throw new InvalidOperationException("Failed to extract mission panel pixels");
        return UploadTexture(pixels, MissionPanelW, MissionPanelH);
    }

    // ---- Freiräum-Indikator ----

    private TextSrv RenderClearingPanelTexture(IReadOnlyList<(string Label, int TurnsRem, int TurnsTotal)> ops)
    {
        const int rowH   = 36;
        const int titleH = 42;
        int panelH = titleH + ops.Count * rowH + 10;
        int panelW = ClearPanelW;

        using var img = new MagickImage(new MagickColor("#2A1A00E0"), (uint)panelW, (uint)panelH);

        img.Draw(new Drawables()
            .StrokeColor(new MagickColor("#CC882299"))
            .StrokeWidth(1.5)
            .FillColor(MagickColors.None)
            .Rectangle(1, 1, panelW - 2, panelH - 2));

        DrawLabel(img, "\u26cf FREIRÄUMEN", 12, 24, 13, new MagickColor("#FFAA33"), bold: true, panelW);

        img.Draw(new Drawables()
            .StrokeColor(new MagickColor("#CC882266"))
            .StrokeWidth(1)
            .Line(10, 36, panelW - 10, 36));

        int y = titleH;
        foreach (var (label, turnsRem, turnsTotal) in ops)
        {
            DrawLabel(img, $"{label} \u2013 {turnsRem} Tage", 12, y, 12, new MagickColor("#FFCC88"), bold: false, panelW);

            int barX = 12, barY = y + 15, barW = panelW - 24, barH = 5;

            // Balken immer voll (amber)
            img.Draw(new Drawables()
                .StrokeColor(MagickColors.None).FillColor(new MagickColor("#FFAA33"))
                .Rectangle(barX, barY, barX + barW, barY + barH));

            y += rowH;
        }

        img.Flip();
        byte[] pixels = img.GetPixels().ToByteArray(PixelMapping.RGBA)
            ?? throw new InvalidOperationException("Failed to extract clearing panel pixels");
        return UploadTexture(pixels, panelW, panelH);
    }

    private TextSrv UploadTexture(byte[] rgba, int w, int h)
    {
        GCHandle handle = GCHandle.Alloc(rgba, GCHandleType.Pinned);
        try
        {
            var desc = new Texture2DDescription(
                Format.R8G8B8A8_UNorm,
                (uint)w, (uint)h, 1, 1,
                BindFlags.ShaderResource,
                ResourceUsage.Immutable,
                CpuAccessFlags.None,
                1, 0,
                ResourceOptionFlags.None);

            var data = new SubresourceData(handle.AddrOfPinnedObject(), (uint)(w * 4), 0u);
            using var tex = _device.CreateTexture2D(desc, [data]);
            return new TextSrv(_device.CreateShaderResourceView(tex), w, h);
        }
        finally
        {
            handle.Free();
        }
    }

    // ---- Uhr ----

    private TextSrv RenderClockTexture(string text)
        => TextRenderer.RenderText(_device, text, _fontBold, 28, MagickColors.White, paddingX: 16, paddingY: 8);

    private TextSrv RenderSprintTexture()
        => TextRenderer.RenderText(_device, "▶▶ SPRINT", _fontBold, 22,
               new MagickColor(255, 200, 60), paddingX: 10, paddingY: 6);

    // ---- Helpers ----

    private static void AddSrv(
        List<(Matrix4x4, Vector4, ID3D11ShaderResourceView?)> list,
        TextSrv tsrv, float x, float y, float depth)
    {
        var world = Matrix4x4.CreateScale(tsrv.Width, tsrv.Height, 1f)
                  * Matrix4x4.CreateTranslation(x + tsrv.Width * 0.5f, y + tsrv.Height * 0.5f, depth);
        list.Add((world, Vector4.One, tsrv.Srv));
    }
}
