using System.Numerics;
using System.Runtime.InteropServices;
using ImageMagick;
using ImageMagick.Drawing;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Xcom.Engine.Renderer.Resources;
using Xcom.Game.Base;

namespace Xcom.Game.UI;

public enum BaseScreenAction { None, Back, Build, ClearRoom }

/// <summary>
/// Vollbild-Basis-Verwaltungs-Screen. 2D-Overlay über dem 3D-Gebäude-Renderer.
/// </summary>
public sealed class BaseScreen : IDisposable
{
    private enum ViewState { Main, BuildMenu, ClearMenu }

    // ── Layout ──────────────────────────────────────────────────────────────
    private const int HeaderH    = 48;
    private const int BackBtnW   = 160;
    private const int BackBtnH   = 44;
    private const int MenuW      = 440;
    private const int MenuTitleH = 36;
    private const int ItemW      = 408;  // MenuW - 2×16
    private const int ItemH      = 56;
    private const int ItemGap    = 6;
    private const int CloseBtnH  = 40;
    private const int MenuPad    = 16;

    // ── Fields ───────────────────────────────────────────────────────────────
    private readonly ID3D11Device _device;
    private readonly string       _fontBold;
    private readonly string       _fontNormal;
    private BaseData              _data;

    private ViewState _view        = ViewState.Main;
    private int       _buildCol    = 0;
    private int       _buildRow    = 0;
    private int       _hoveredItem = -1;
    private bool      _hoveredClose  = false;
    private bool      _hoveredBack   = false;
    private bool      _hoveredClearBtn  = false;
    private bool      _hoveredAbortBtn  = false;

    // Persistente GPU-Texturen
    private TextSrv _titleSrv;
    private TextSrv _resourceSrv;
    private TextSrv _backSrv;
    private TextSrv _backHoverSrv;

    // Build-Menü-Texturen (lazy)
    private TextSrv?  _menuTitleSrv;
    private TextSrv[] _itemSrvs      = [];
    private TextSrv[] _itemHoverSrvs = [];
    private TextSrv?  _closeSrv;
    private TextSrv?  _closeHoverSrv;

    // Clear-Menü-Texturen (lazy)
    private TextSrv? _clearTitleSrv;
    private TextSrv? _clearInfoSrv;
    private TextSrv? _clearBtnSrv;
    private TextSrv? _clearBtnHoverSrv;
    private TextSrv? _clearBtnDisabledSrv;
    private TextSrv? _clearAbortSrv;
    private TextSrv? _clearAbortHoverSrv;

    // Fortschritts-Panel (bei aktiven Freiräum-Vorgängen)
    private readonly record struct ClearingEntry(TextSrv LabelSrv, int Col, int Row, int TurnsRem, int TurnsTotal);
    private readonly List<ClearingEntry> _clearingEntries = [];
    private TextSrv? _progressPanelHeaderSrv;

    // Hit-Rects
    private (float X, float Y, float W, float H)[] _itemRects  = [];
    private (float X, float Y, float W, float H)   _closeRect;
    private (float X, float Y, float W, float H)   _backRect;
    private (float X, float Y, float W, float H)   _clearBtnRect;
    private (float X, float Y, float W, float H)   _clearAbortRect;

    // ── Konstruktor ──────────────────────────────────────────────────────────

    public BaseScreen(ID3D11Device device, string fontBold, string fontNormal, BaseData data)
    {
        _device     = device;
        _fontBold   = fontBold;
        _fontNormal = fontNormal;
        _data       = data;

        _titleSrv     = TextRenderer.RenderText(device, "HAUPTQUARTIER", fontBold, 20,
                            new MagickColor("#99aaddff"), paddingX: 18, paddingY: 6);
        _resourceSrv  = RenderResources(data);
        _backSrv      = RenderBtn("ZURÜCK", BackBtnW, BackBtnH, false);
        _backHoverSrv = RenderBtn("ZURÜCK", BackBtnW, BackBtnH, true);
    }

    // ── Öffentliche API ──────────────────────────────────────────────────────

    public bool IsOverlayOpen => _view != ViewState.Main;

    public void Refresh(BaseData data)
    {
        _data = data;
        _resourceSrv.Dispose();
        _resourceSrv = RenderResources(data);
        DisposeMenuTextures();
        RebuildClearingEntries(data);
        _view = ViewState.Main;
    }

    public BaseScreenAction Update(int mx, int my, bool clicked, BaseData data,
        int hovCol, int hovRow, bool roomClicked,
        out int col, out int row, out FacilityType facility)
    {
        col = 0; row = 0; facility = FacilityType.None;
        _data = data;

        _hoveredBack = false;
        var (bx, by, bw, bh) = _backRect;
        if (mx >= bx && mx < bx + bw && my >= by && my < by + bh)
        {
            _hoveredBack = true;
            if (clicked) { _view = ViewState.Main; return BaseScreenAction.Back; }
        }

        return _view switch
        {
            ViewState.BuildMenu => UpdateBuildMenu(mx, my, clicked, out col, out row, out facility),
            ViewState.ClearMenu => UpdateClearMenu(mx, my, clicked, out col, out row),
            _                   => UpdateMain(mx, my, hovCol, hovRow, roomClicked),
        };
    }

    public void BuildElements(int screenW, int screenH, BaseData data,
        int hovCol, int hovRow,
        (float X, float Y, float W, float H)[,] screenRects,
        List<(Matrix4x4 World, Vector4 Color, ID3D11ShaderResourceView? Srv)> elements)
    {
        elements.Clear();

        // Header-Streifen
        AddRect(elements, 0, 0, screenW, HeaderH, new Vector4(0.04f, 0.04f, 0.12f, 0.88f), null, 0.15f);
        AddRect(elements, 0, HeaderH - 1, screenW, 1f, new Vector4(0.13f, 0.2f, 0.67f, 0.6f), null, 0.15f);

        // Titel links
        AddSrv(elements, _titleSrv, 16f, (HeaderH - _titleSrv.Height) / 2f, 0.2f);

        // Ressourcen rechts
        AddSrv(elements, _resourceSrv, screenW - _resourceSrv.Width - 16f,
               (HeaderH - _resourceSrv.Height) / 2f, 0.2f);

        // Back-Button
        float bx = 24f, by = screenH - BackBtnH - 20f;
        _backRect = (bx, by, BackBtnW, BackBtnH);
        AddSrv(elements, _hoveredBack ? _backHoverSrv : _backSrv, bx, by, 0.3f);

        // Hover-Rahmen um gehoverten Raum (nur wenn kein Overlay offen)
        if (!IsOverlayOpen && hovCol >= 0 && hovRow >= 0)
        {
            var (rx, ry, rw, rh) = screenRects[hovCol, hovRow];
            float t = 2f;
            AddRect(elements, rx,          ry,          rw, t,  Vector4.One, null, 0.25f);
            AddRect(elements, rx,          ry + rh - t, rw, t,  Vector4.One, null, 0.25f);
            AddRect(elements, rx,          ry,          t,  rh, Vector4.One, null, 0.25f);
            AddRect(elements, rx + rw - t, ry,          t,  rh, Vector4.One, null, 0.25f);
        }

        // Fortschritts-Anzeige (in Räumen + Panel)
        if (_clearingEntries.Count > 0)
            AddClearingProgressElements(elements, screenW, screenH, screenRects);

        // Overlay-Menü
        if (_view == ViewState.BuildMenu)
            AddBuildMenuElements(elements, screenW, screenH);
        else if (_view == ViewState.ClearMenu)
            AddClearMenuElements(elements, screenW, screenH, data);
    }

    public void Dispose()
    {
        _titleSrv.Dispose();
        _resourceSrv.Dispose();
        _backSrv.Dispose();
        _backHoverSrv.Dispose();
        DisposeMenuTextures();
        DisposeClearingEntries();
    }

    // ── Update-Hilfsmethoden ─────────────────────────────────────────────────

    private BaseScreenAction UpdateMain(int mx, int my, int hovCol, int hovRow, bool roomClicked)
    {
        if (roomClicked && hovCol >= 0 && hovRow >= 0)
        {
            var room = _data.Rooms[hovCol, hovRow];
            bool isElev = hovCol == BaseData.ElevatorCol;

            if (!room.IsCleared && room.TurnsRemaining == 0)
            {
                // Raum ist Schutt → Freiräumen-Menü anbieten
                bool canClear = isElev
                    ? _data.CanClearElevator(hovRow)
                    : _data.CanClearRoom(hovCol, hovRow);
                if (canClear)
                {
                    _buildCol = hovCol;
                    _buildRow = hovRow;
                    _view     = ViewState.ClearMenu;
                    EnsureClearMenuTextures();
                }
            }
            else if (room.IsCleared && room.IsEmpty && !isElev)
            {
                // Raum ist frei und leer → Bau-Menü
                _buildCol = hovCol;
                _buildRow = hovRow;
                _view     = ViewState.BuildMenu;
                EnsureBuildMenuTextures();
            }
        }
        return BaseScreenAction.None;
    }

    private BaseScreenAction UpdateBuildMenu(int mx, int my, bool clicked,
        out int col, out int row, out FacilityType facility)
    {
        col = 0; row = 0; facility = FacilityType.None;
        _hoveredItem  = -1;
        _hoveredClose = false;

        var (cx, cy, cw, ch) = _closeRect;
        if (mx >= cx && mx < cx + cw && my >= cy && my < cy + ch)
        {
            _hoveredClose = true;
            if (clicked) { _view = ViewState.Main; return BaseScreenAction.None; }
        }

        var buildable = FacilityDefs.Buildable.ToArray();
        for (int i = 0; i < _itemRects.Length && i < buildable.Length; i++)
        {
            var (ix, iy, iw, ih) = _itemRects[i];
            if (mx >= ix && mx < ix + iw && my >= iy && my < iy + ih)
            {
                _hoveredItem = i;
                if (clicked && _data.Gold >= buildable[i].BuildCost)
                {
                    col = _buildCol; row = _buildRow; facility = buildable[i].Type;
                    _view = ViewState.Main;
                    return BaseScreenAction.Build;
                }
            }
        }
        return BaseScreenAction.None;
    }

    private BaseScreenAction UpdateClearMenu(int mx, int my, bool clicked,
        out int col, out int row)
    {
        col = 0; row = 0;
        _hoveredClearBtn = false;
        _hoveredAbortBtn = false;

        var (ax, ay, aw, ah) = _clearAbortRect;
        if (mx >= ax && mx < ax + aw && my >= ay && my < ay + ah)
        {
            _hoveredAbortBtn = true;
            if (clicked) { _view = ViewState.Main; return BaseScreenAction.None; }
        }

        var (cbx, cby, cbw, cbh) = _clearBtnRect;
        if (mx >= cbx && mx < cbx + cbw && my >= cby && my < cby + cbh)
        {
            _hoveredClearBtn = true;
            if (clicked && _data.Gold >= BaseData.ClearCostGold)
            {
                col = _buildCol; row = _buildRow;
                _view = ViewState.Main;
                return BaseScreenAction.ClearRoom;
            }
        }
        return BaseScreenAction.None;
    }

    // ── BuildElements-Hilfsmethoden ──────────────────────────────────────────

    private void AddBuildMenuElements(
        List<(Matrix4x4, Vector4, ID3D11ShaderResourceView?)> elements,
        int screenW, int screenH)
    {
        var buildable = FacilityDefs.Buildable.ToArray();
        int menuH = MenuTitleH + MenuPad
                  + buildable.Length * (ItemH + ItemGap)
                  + ItemGap + CloseBtnH + MenuPad;

        AddRect(elements, 0, 0, screenW, screenH, new Vector4(0f, 0f, 0f, 0.55f), null, 0.35f);

        float mx = (screenW - MenuW) / 2f;
        float my = (screenH - menuH) / 2f;
        DrawMenuBox(elements, mx, my, MenuW, menuH);

        if (_menuTitleSrv.HasValue)
            AddSrv(elements, _menuTitleSrv.Value, mx + (MenuW - _menuTitleSrv.Value.Width) / 2f,
                   my + (MenuTitleH - _menuTitleSrv.Value.Height) / 2f, 0.42f);

        if (_itemRects.Length != buildable.Length)
            _itemRects = new (float, float, float, float)[buildable.Length];

        float iy = my + MenuTitleH + MenuPad;
        for (int i = 0; i < buildable.Length; i++)
        {
            float ix = mx + MenuPad;
            _itemRects[i] = (ix, iy, ItemW, ItemH);
            if (i < _itemSrvs.Length)
            {
                var srv = (_hoveredItem == i) ? _itemHoverSrvs[i] : _itemSrvs[i];
                AddSrv(elements, srv, ix, iy, 0.45f);
                if (_data.Gold < buildable[i].BuildCost)
                    AddRect(elements, ix, iy, ItemW, ItemH, new Vector4(0f, 0f, 0f, 0.5f), null, 0.44f);
            }
            iy += ItemH + ItemGap;
        }

        float cx2 = mx + MenuPad, cy2 = iy + ItemGap;
        _closeRect = (cx2, cy2, ItemW, CloseBtnH);
        if (_closeSrv.HasValue && _closeHoverSrv.HasValue)
            AddSrv(elements, _hoveredClose ? _closeHoverSrv.Value : _closeSrv.Value, cx2, cy2, 0.45f);
    }

    private void AddClearMenuElements(
        List<(Matrix4x4, Vector4, ID3D11ShaderResourceView?)> elements,
        int screenW, int screenH, BaseData data)
    {
        bool isElev   = _buildCol == BaseData.ElevatorCol;
        bool canAfford = data.Gold >= BaseData.ClearCostGold;

        const int clearMenuH = MenuTitleH + MenuPad + 30 + ItemGap + ItemH + ItemGap + CloseBtnH + MenuPad;

        AddRect(elements, 0, 0, screenW, screenH, new Vector4(0f, 0f, 0f, 0.55f), null, 0.35f);

        float mx = (screenW - MenuW) / 2f;
        float my = (screenH - clearMenuH) / 2f;
        DrawMenuBox(elements, mx, my, MenuW, clearMenuH);

        // Titel
        string title = isElev ? "AUFZUG FREIRÄUMEN" : "RAUM FREIRÄUMEN";
        if (!_clearTitleSrv.HasValue)
            _clearTitleSrv = TextRenderer.RenderText(_device, title, _fontBold, 15,
                new MagickColor("#aabbddff"), paddingX: 16, paddingY: 6);
        AddSrv(elements, _clearTitleSrv.Value, mx + (MenuW - _clearTitleSrv.Value.Width) / 2f,
               my + (MenuTitleH - _clearTitleSrv.Value.Height) / 2f, 0.42f);

        // Info-Text
        if (_clearInfoSrv.HasValue)
            AddSrv(elements, _clearInfoSrv.Value, mx + MenuPad,
                   my + MenuTitleH + MenuPad, 0.42f);

        // FREIRÄUMEN-Button
        float btnY = my + MenuTitleH + MenuPad + 30 + ItemGap;
        _clearBtnRect = (mx + MenuPad, btnY, ItemW, ItemH);
        if (!canAfford)
        {
            if (_clearBtnDisabledSrv.HasValue)
                AddSrv(elements, _clearBtnDisabledSrv.Value, mx + MenuPad, btnY, 0.45f);
        }
        else
        {
            TextSrv? srv = _hoveredClearBtn ? _clearBtnHoverSrv : _clearBtnSrv;
            if (srv.HasValue)
                AddSrv(elements, srv.Value, mx + MenuPad, btnY, 0.45f);
        }

        // ABBRECHEN-Button
        float abortY = btnY + ItemH + ItemGap;
        _clearAbortRect = (mx + MenuPad, abortY, ItemW, CloseBtnH);
        TextSrv? abortSrv = _hoveredAbortBtn ? _clearAbortHoverSrv : _clearAbortSrv;
        if (abortSrv.HasValue)
            AddSrv(elements, abortSrv.Value, mx + MenuPad, abortY, 0.45f);
    }

    private void DrawMenuBox(
        List<(Matrix4x4, Vector4, ID3D11ShaderResourceView?)> elements,
        float mx, float my, float mw, float mh)
    {
        AddRect(elements, mx, my, mw, mh, new Vector4(0.063f, 0.063f, 0.118f, 1f), null, 0.4f);
        var borderCol = new Vector4(0.2f, 0.27f, 0.67f, 0.8f);
        AddRect(elements, mx,      my,      mw, 1,  borderCol, null, 0.39f);
        AddRect(elements, mx,      my + mh, mw, 1,  borderCol, null, 0.39f);
        AddRect(elements, mx,      my,      1,  mh, borderCol, null, 0.39f);
        AddRect(elements, mx + mw, my,      1,  mh, borderCol, null, 0.39f);
    }

    // ── Textur-Erzeugung ─────────────────────────────────────────────────────

    private void EnsureBuildMenuTextures()
    {
        if (_menuTitleSrv.HasValue) return;

        _menuTitleSrv = TextRenderer.RenderText(_device, "GEBÄUDE BAUEN", _fontBold, 15,
                            new MagickColor("#aabbddff"), paddingX: 16, paddingY: 6);

        var buildable = FacilityDefs.Buildable.ToArray();
        _itemSrvs      = new TextSrv[buildable.Length];
        _itemHoverSrvs = new TextSrv[buildable.Length];
        for (int i = 0; i < buildable.Length; i++)
        {
            _itemSrvs[i]      = RenderBuildItem(buildable[i], false);
            _itemHoverSrvs[i] = RenderBuildItem(buildable[i], true);
        }
        _closeSrv      = RenderBtn("SCHLIESSEN", ItemW, CloseBtnH, false);
        _closeHoverSrv = RenderBtn("SCHLIESSEN", ItemW, CloseBtnH, true);
    }

    private void EnsureClearMenuTextures()
    {
        if (_clearBtnSrv.HasValue) return;

        string infoText = $"{BaseData.ClearCostGold} Gold  ·  {BaseData.ClearTurns} Runden";
        _clearInfoSrv = TextRenderer.RenderText(_device, infoText, _fontNormal, 12,
                            new MagickColor("#aabbddbb"), paddingX: 4, paddingY: 2);

        _clearBtnSrv         = RenderBtn("FREIRÄUMEN",  ItemW, ItemH, false);
        _clearBtnHoverSrv    = RenderBtn("FREIRÄUMEN",  ItemW, ItemH, true);
        _clearBtnDisabledSrv = RenderBtnDisabled("FREIRÄUMEN (zu wenig Gold)", ItemW, ItemH);
        _clearAbortSrv       = RenderBtn("ABBRECHEN",   ItemW, CloseBtnH, false);
        _clearAbortHoverSrv  = RenderBtn("ABBRECHEN",   ItemW, CloseBtnH, true);
    }

    private TextSrv RenderResources(BaseData data)
    {
        bool warn  = data.ManaVerbraucht > data.ManaGesamt;
        string text = $"MANA {data.ManaVerbraucht}/{data.ManaGesamt}   " +
                      $"GOLD {data.Gold}  (+{data.GoldIncome}/Tag)   " +
                      $"HANDWERKER {data.Handwerker}   GELEHRTE {data.Gelehrte}";
        return TextRenderer.RenderText(_device, text, _fontNormal, 13,
                   new MagickColor(warn ? "#ff5533ff" : "#aabbddff"), paddingX: 14, paddingY: 6);
    }

    private TextSrv RenderBuildItem(FacilityDef def, bool hover)
    {
        var bg     = new MagickColor(hover ? "#1c1c3eff" : "#0e0e22ff");
        var border = new MagickColor(hover ? "#5566ddff" : "#2c2c60ff");

        using var img = new MagickImage(bg, (uint)ItemW, (uint)ItemH);
        img.Draw(new Drawables()
            .StrokeColor(border).StrokeWidth(1.5)
            .FillColor(MagickColors.None)
            .Rectangle(1, 1, ItemW - 2, ItemH - 2));

        img.Settings.Font = _fontBold; img.Settings.FontPointsize = 13;
        img.Settings.FillColor = new MagickColor("#ffffffff");
        img.Annotate(def.Name, new MagickGeometry(10, 10, (uint)(ItemW / 2), 30u), Gravity.Northwest);

        img.Settings.Font = _fontNormal; img.Settings.FontPointsize = 10;
        img.Settings.FillColor = new MagickColor("#888899ff");
        img.Annotate(def.Description, new MagickGeometry(10, 30, (uint)(ItemW / 2), 30u), Gravity.Northwest);

        string manaText  = def.PowerCost < 0 ? $"+{-def.PowerCost} Mana" : $"{def.PowerCost} Mana";
        string costText  = $"{def.BuildCost} Gold";
        string turnsText = $"{def.BuildTurns} Runden";

        img.Settings.Font = _fontBold; img.Settings.FontPointsize = 12;
        img.Settings.FillColor = new MagickColor("#ffcc44ff");
        AnnotateRight(img, costText,  ItemW, 8);

        img.Settings.Font = _fontNormal; img.Settings.FontPointsize = 10;
        img.Settings.FillColor = new MagickColor("#aaaacc99");
        AnnotateRight(img, turnsText, ItemW, 26);

        img.Settings.FillColor = new MagickColor("#55ccaa99");
        AnnotateRight(img, manaText,  ItemW, 40);

        img.Flip();
        return UploadTexture(img.GetPixels().ToByteArray(PixelMapping.RGBA)
            ?? throw new InvalidOperationException(), ItemW, ItemH);
    }

    private TextSrv RenderBtn(string label, int w, int h, bool hover)
    {
        var bg     = new MagickColor(hover ? "#1c1c3eff" : "#0e0e22ff");
        var border = new MagickColor(hover ? "#5566ddff" : "#2c2c60ff");

        using var img = new MagickImage(bg, (uint)w, (uint)h);
        img.Draw(new Drawables()
            .StrokeColor(border).StrokeWidth(1.5)
            .FillColor(MagickColors.None)
            .Rectangle(1, 1, w - 2, h - 2));

        img.Settings.Font = _fontBold; img.Settings.FontPointsize = 13;
        img.Settings.FillColor = new MagickColor("#ffffffff");
        img.Annotate(label, new MagickGeometry(0, h / 2 - 6, (uint)w, 30u), Gravity.North);

        img.Flip();
        return UploadTexture(img.GetPixels().ToByteArray(PixelMapping.RGBA)
            ?? throw new InvalidOperationException(), w, h);
    }

    private TextSrv RenderBtnDisabled(string label, int w, int h)
    {
        using var img = new MagickImage(new MagickColor("#0a0a14ff"), (uint)w, (uint)h);
        img.Draw(new Drawables()
            .StrokeColor(new MagickColor("#303050ff")).StrokeWidth(1.5)
            .FillColor(MagickColors.None)
            .Rectangle(1, 1, w - 2, h - 2));

        img.Settings.Font = _fontBold; img.Settings.FontPointsize = 13;
        img.Settings.FillColor = new MagickColor("#606080ff");
        img.Annotate(label, new MagickGeometry(0, h / 2 - 6, (uint)w, 30u), Gravity.North);

        img.Flip();
        return UploadTexture(img.GetPixels().ToByteArray(PixelMapping.RGBA)
            ?? throw new InvalidOperationException(), w, h);
    }

    private static void AnnotateRight(MagickImage img, string text, int imgW, int y)
    {
        var metrics = img.FontTypeMetrics(text);
        int tw = metrics != null ? (int)metrics.TextWidth + 2 : 60;
        int x  = imgW - 8 - tw;
        if (x < 0) x = 0;
        img.Annotate(text, new MagickGeometry(x, y, (uint)(tw + 8), 30u), Gravity.Northwest);
    }

    // ── Fortschritts-Panel ───────────────────────────────────────────────────

    private void AddClearingProgressElements(
        List<(Matrix4x4, Vector4, ID3D11ShaderResourceView?)> elements,
        int screenW, int screenH,
        (float X, float Y, float W, float H)[,] screenRects)
    {
        // ── In-Room Fortschrittsbalken ────────────────────────────────────────
        foreach (var entry in _clearingEntries)
        {
            var (rx, ry, rw, rh) = screenRects[entry.Col, entry.Row];
            float barH = 6f;
            float barY = ry + rh - barH - 2f;

            // Balken immer voll (amber)
            AddRect(elements, rx + 2, barY, rw - 4, barH, new Vector4(1.0f, 0.72f, 0.1f, 1f), null, 0.21f);

            // Kleines Schaufel-Symbol (weißes X / Kreuz oben-rechts im Raum)
            float iconS = 8f;
            AddRect(elements, rx + rw - iconS - 3f, ry + 3f, iconS, iconS,
                new Vector4(1.0f, 0.72f, 0.1f, 0.85f), null, 0.21f);
        }

        // ── Fortschritts-Panel (rechte Seite) ────────────────────────────────
        const int PanelW   = 240;
        const int PanelPad = 10;
        const int EntryH   = 44;
        const int BarH2    = 6;

        int panelContentH = _clearingEntries.Count * (EntryH + 4);
        int headerH2      = _progressPanelHeaderSrv.HasValue ? _progressPanelHeaderSrv.Value.Height + 6 : 0;
        int panelH        = PanelPad + headerH2 + panelContentH + PanelPad;

        float px = screenW - PanelW - 16f;
        float py = HeaderH + 16f;

        // Panel-Hintergrund
        AddRect(elements, px, py, PanelW, panelH, new Vector4(0.05f, 0.04f, 0.02f, 0.92f), null, 0.28f);
        // Linker Rand (amber)
        AddRect(elements, px, py, 3f, panelH, new Vector4(1.0f, 0.72f, 0.1f, 0.9f), null, 0.27f);
        // Oberer Rand
        AddRect(elements, px, py, PanelW, 1f, new Vector4(0.6f, 0.44f, 0.06f, 0.7f), null, 0.27f);

        float ey = py + PanelPad;

        // Header
        if (_progressPanelHeaderSrv.HasValue)
        {
            AddSrv(elements, _progressPanelHeaderSrv.Value, px + PanelPad, ey, 0.27f);
            ey += _progressPanelHeaderSrv.Value.Height + 6f;
        }

        // Einträge
        foreach (var entry in _clearingEntries)
        {
            // Label
            AddSrv(elements, entry.LabelSrv, px + PanelPad, ey, 0.27f);

            // Balken immer voll (amber)
            float bw    = PanelW - PanelPad * 2;
            float barY2 = ey + entry.LabelSrv.Height + 3f;
            AddRect(elements, px + PanelPad, barY2, bw, BarH2, new Vector4(1.0f, 0.72f, 0.1f, 1f), null, 0.25f);

            ey += EntryH + 4f;
        }
    }

    private void RebuildClearingEntries(BaseData data)
    {
        DisposeClearingEntries();

        _progressPanelHeaderSrv = TextRenderer.RenderText(_device, "⛏  AUFGABEN", _fontBold, 11,
            new MagickColor("#ddbb44ff"), paddingX: 6, paddingY: 2);

        for (int c = 0; c < BaseData.Cols; c++)
        for (int r = 0; r < BaseData.Rows; r++)
        {
            var room = data.Rooms[c, r];
            if (room.TurnsRemaining <= 0) continue;

            string label;
            if (!room.IsCleared)
            {
                // Freiräumen
                string name = c == BaseData.ElevatorCol ? $"Aufzug, Reihe {r + 1}" : $"Raum ({c + 1},{r + 1})";
                label = $"Freiräumen: {name}  –  {room.TurnsRemaining} Tage";
            }
            else
            {
                // Im Bau
                string facName = FacilityDefs.Get(room.Type).Name;
                label = $"Im Bau: {facName}  –  {room.TurnsRemaining} Tage";
            }

            var srv = TextRenderer.RenderText(_device, label, _fontNormal, 10,
                          new MagickColor("#ddbb44cc"), paddingX: 4, paddingY: 2);

            _clearingEntries.Add(new ClearingEntry(srv, c, r, room.TurnsRemaining, BaseData.ClearTurns));
        }
    }

    private void DisposeClearingEntries()
    {
        foreach (var e in _clearingEntries) e.LabelSrv.Dispose();
        _clearingEntries.Clear();
        _progressPanelHeaderSrv?.Dispose();
        _progressPanelHeaderSrv = null;
    }

    private void DisposeMenuTextures()
    {
        _menuTitleSrv?.Dispose(); _menuTitleSrv = null;
        foreach (var s in _itemSrvs)      s.Dispose();
        foreach (var s in _itemHoverSrvs) s.Dispose();
        _itemSrvs = _itemHoverSrvs = [];
        _closeSrv?.Dispose();      _closeSrv      = null;
        _closeHoverSrv?.Dispose(); _closeHoverSrv = null;

        _clearTitleSrv?.Dispose();       _clearTitleSrv       = null;
        _clearInfoSrv?.Dispose();        _clearInfoSrv        = null;
        _clearBtnSrv?.Dispose();         _clearBtnSrv         = null;
        _clearBtnHoverSrv?.Dispose();    _clearBtnHoverSrv    = null;
        _clearBtnDisabledSrv?.Dispose(); _clearBtnDisabledSrv = null;
        _clearAbortSrv?.Dispose();       _clearAbortSrv       = null;
        _clearAbortHoverSrv?.Dispose();  _clearAbortHoverSrv  = null;
    }

    // ── Render-Utilities ─────────────────────────────────────────────────────

    private static void AddRect(
        List<(Matrix4x4, Vector4, ID3D11ShaderResourceView?)> list,
        float x, float y, float w, float h, Vector4 color,
        ID3D11ShaderResourceView? srv, float depth)
    {
        var world = Matrix4x4.CreateScale(w, h, 1f)
                  * Matrix4x4.CreateTranslation(x + w * 0.5f, y + h * 0.5f, depth);
        list.Add((world, color, srv));
    }

    private static void AddSrv(
        List<(Matrix4x4, Vector4, ID3D11ShaderResourceView?)> list,
        TextSrv tsrv, float x, float y, float depth)
    {
        var world = Matrix4x4.CreateScale(tsrv.Width, tsrv.Height, 1f)
                  * Matrix4x4.CreateTranslation(x + tsrv.Width * 0.5f, y + tsrv.Height * 0.5f, depth);
        list.Add((world, Vector4.One, tsrv.Srv));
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
                CpuAccessFlags.None, 1, 0, ResourceOptionFlags.None);
            var data = new SubresourceData(handle.AddrOfPinnedObject(), (uint)(w * 4), 0u);
            using var tex = _device.CreateTexture2D(desc, [data]);
            return new TextSrv(_device.CreateShaderResourceView(tex), w, h);
        }
        finally { handle.Free(); }
    }
}
