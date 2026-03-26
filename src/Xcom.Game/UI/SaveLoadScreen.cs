using System.Numerics;
using System.Runtime.InteropServices;
using ImageMagick;
using ImageMagick.Drawing;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Xcom.Engine.Renderer.Resources;
using Xcom.Game.Save;

namespace Xcom.Game.UI;

public enum SaveLoadMode   { Save, Load }
public enum SaveLoadAction { None, Back, SaveToSlot, LoadEntry }

/// <summary>
/// Full-screen save/load overlay.
/// View 1 – slot list (3 cards). Click a slot → View 2 – timeline for that slot.
/// </summary>
public sealed class SaveLoadScreen : IDisposable
{
    // ── Layout ───────────────────────────────────────────────────────────
    private const int CardW = 400;
    private const int CardH = 80;
    private const int CardSpacing = 10;
    private const int EntryW = 400;
    private const int EntryH = 48;
    private const int EntrySpacing = 8;
    private const int BtnW = 200;
    private const int BtnH = 48;

    // ── Colors ───────────────────────────────────────────────────────────
    private static readonly MagickColor BgColor       = new("#1A1A2EE8");
    private static readonly MagickColor BorderColor   = new("#4488FFAA");
    private static readonly MagickColor AccentColor   = new("#2255CC");
    private static readonly MagickColor EntryBg       = new("#12122488");
    private static readonly MagickColor EntryBorder   = new("#334488AA");
    private static readonly MagickColor SaveNowBg     = new("#1B5E20");
    private static readonly MagickColor SaveNowBorder = new("#4CAF50");

    // ── State ────────────────────────────────────────────────────────────
    private SaveLoadMode _mode;
    private bool         _inTimeline;        // false = slot list, true = timeline
    private int          _selectedSlot = -1; // 1-based, -1 = none
    private int          _hoveredCard  = -1; // 0-based slot index (in slot list)
    private int          _hoveredEntry = -1; // 0-based entry index (in timeline)
    private bool         _hoveredBack;
    private bool         _hoveredSaveNow;

    private List<SaveEntry>         _currentEntries  = [];
    private readonly SaveManager    _saveManager;
    private readonly ID3D11Device   _device;
    private readonly string         _fontBold;
    private readonly string         _fontNormal;

    // ── GPU textures ─────────────────────────────────────────────────────
    // Slot list view
    private TextSrv?[] _slotCardSrvs    = new TextSrv?[SaveManager.SlotCount];
    // Timeline view
    private List<TextSrv> _entrySrvs    = [];
    // Buttons (created once)
    private TextSrv  _backNormalSrv;
    private TextSrv  _backHoverSrv;
    private TextSrv  _saveNowNormalSrv;
    private TextSrv  _saveNowHoverSrv;
    // Title textures
    private TextSrv  _titleSaveSrv;
    private TextSrv  _titleLoadSrv;

    // ── Hit rects ─────────────────────────────────────────────────────────
    private (float X, float Y, float W, float H)[] _cardRects =
        new (float, float, float, float)[SaveManager.SlotCount];
    private List<(float X, float Y, float W, float H)> _entryRects = [];
    private (float X, float Y, float W, float H) _backRect;
    private (float X, float Y, float W, float H) _saveNowRect;

    // ── Public API ────────────────────────────────────────────────────────

    public SaveLoadScreen(ID3D11Device device, string fontBold, string fontNormal,
                          SaveManager saveManager)
    {
        _device      = device;
        _fontBold    = fontBold;
        _fontNormal  = fontNormal;
        _saveManager = saveManager;

        _titleSaveSrv = TextRenderer.RenderText(device, "SPEICHERN", fontBold, 40,
            new MagickColor("#AAAACC"), paddingX: 24, paddingY: 10);
        _titleLoadSrv = TextRenderer.RenderText(device, "LADEN", fontBold, 40,
            new MagickColor("#AAAACC"), paddingX: 24, paddingY: 10);

        _backNormalSrv = TextRenderer.RenderFixed(device, "← ZURÜCK", fontBold, 15,
            MagickColors.White, new MagickColor("#0e0e24"), BtnW, BtnH,
            new MagickColor("#2c2c60"));
        _backHoverSrv = TextRenderer.RenderFixed(device, "← ZURÜCK", fontBold, 15,
            MagickColors.White, new MagickColor("#1c1c3e"), BtnW, BtnH,
            new MagickColor("#5566dd"));

        _saveNowNormalSrv = TextRenderer.RenderFixed(device, "JETZT SPEICHERN", fontBold, 15,
            MagickColors.White, SaveNowBg, BtnW + 80, BtnH, SaveNowBorder);
        _saveNowHoverSrv = TextRenderer.RenderFixed(device, "JETZT SPEICHERN", fontBold, 15,
            MagickColors.White, new MagickColor("#256029"), BtnW + 80, BtnH,
            new MagickColor("#76D275"));

        RefreshSlotCards();
    }

    /// <summary>Opens the screen in the given mode and resets to slot-list view.</summary>
    public void Open(SaveLoadMode mode)
    {
        _mode        = mode;
        _inTimeline  = false;
        _selectedSlot = -1;
        _hoveredCard  = -1;
        _hoveredEntry = -1;
        _hoveredBack  = false;
        _hoveredSaveNow = false;
        RefreshSlotCards();
    }

    /// <summary>Call after a successful save to refresh the displayed slot data.</summary>
    public void RefreshSlotCards()
    {
        for (int i = 0; i < SaveManager.SlotCount; i++)
        {
            _slotCardSrvs[i]?.Dispose();
            var entries = _saveManager.GetSlotEntries(i + 1);
            _slotCardSrvs[i] = RenderSlotCard(i + 1, entries.FirstOrDefault());
        }

        // Refresh timeline if a slot is currently selected
        if (_inTimeline && _selectedSlot > 0)
            RefreshTimeline();
    }

    public SaveLoadAction Update(int mouseX, int mouseY, bool leftClicked,
                                  out int outSlot, out SaveEntry? outEntry)
    {
        outSlot  = -1;
        outEntry = null;

        _hoveredCard    = -1;
        _hoveredEntry   = -1;
        _hoveredBack    = false;
        _hoveredSaveNow = false;

        // Back button (always)
        var (bx, by, bw, bh) = _backRect;
        if (mouseX >= bx && mouseX < bx + bw && mouseY >= by && mouseY < by + bh)
        {
            _hoveredBack = true;
            if (leftClicked)
            {
                if (_inTimeline)
                {
                    _inTimeline   = false;
                    _selectedSlot = -1;
                }
                else
                {
                    return SaveLoadAction.Back;
                }
            }
        }

        if (!_inTimeline)
        {
            // Slot list view
            for (int i = 0; i < SaveManager.SlotCount; i++)
            {
                var (cx, cy, cw, ch) = _cardRects[i];
                if (mouseX >= cx && mouseX < cx + cw && mouseY >= cy && mouseY < cy + ch)
                {
                    _hoveredCard = i;
                    if (leftClicked)
                    {
                        _selectedSlot = i + 1;
                        _inTimeline   = true;
                        RefreshTimeline();
                    }
                }
            }
        }
        else
        {
            // Timeline view
            // Save-now button (save mode only)
            if (_mode == SaveLoadMode.Save)
            {
                var (snx, sny, snw, snh) = _saveNowRect;
                if (mouseX >= snx && mouseX < snx + snw && mouseY >= sny && mouseY < sny + snh)
                {
                    _hoveredSaveNow = true;
                    if (leftClicked)
                    {
                        outSlot = _selectedSlot;
                        return SaveLoadAction.SaveToSlot;
                    }
                }
            }

            // Timeline entries (load mode: click to load; save mode: just display)
            for (int i = 0; i < _entryRects.Count; i++)
            {
                var (ex, ey, ew, eh) = _entryRects[i];
                if (mouseX >= ex && mouseX < ex + ew && mouseY >= ey && mouseY < ey + eh)
                {
                    _hoveredEntry = i;
                    if (leftClicked && _mode == SaveLoadMode.Load && i < _currentEntries.Count)
                    {
                        outEntry = _currentEntries[i];
                        return SaveLoadAction.LoadEntry;
                    }
                }
            }
        }

        return SaveLoadAction.None;
    }

    public void BuildElements(
        int screenW, int screenH,
        List<(Matrix4x4 World, Vector4 Color, ID3D11ShaderResourceView? Srv)> elements)
    {
        elements.Clear();

        // Dim overlay
        AddRect(elements, 0, 0, screenW, screenH, new Vector4(0f, 0f, 0f, 0.72f), null, 0.1f);

        // Title
        var titleSrv = _mode == SaveLoadMode.Save ? _titleSaveSrv : _titleLoadSrv;
        float titleX = (screenW - titleSrv.Width) / 2f;
        float titleY = screenH * 0.08f;
        AddSrv(elements, titleSrv, titleX, titleY, 0.2f);

        // ZURÜCK button — bottom left
        float backX = screenW * 0.15f;
        float backY = screenH * 0.85f;
        _backRect = (backX, backY, BtnW, BtnH);
        var backSrv = _hoveredBack ? _backHoverSrv : _backNormalSrv;
        AddSrv(elements, backSrv, backX, backY, 0.2f);

        if (!_inTimeline)
            BuildSlotListView(screenW, screenH, elements);
        else
            BuildTimelineView(screenW, screenH, elements);
    }

    public void Dispose()
    {
        _titleSaveSrv.Dispose();
        _titleLoadSrv.Dispose();
        _backNormalSrv.Dispose();
        _backHoverSrv.Dispose();
        _saveNowNormalSrv.Dispose();
        _saveNowHoverSrv.Dispose();
        foreach (var s in _slotCardSrvs) s?.Dispose();
        foreach (var e in _entrySrvs)   e.Dispose();
    }

    // ── Slot List View ────────────────────────────────────────────────────

    private void BuildSlotListView(
        int screenW, int screenH,
        List<(Matrix4x4, Vector4, ID3D11ShaderResourceView?)> elements)
    {
        float totalH  = SaveManager.SlotCount * CardH + (SaveManager.SlotCount - 1) * CardSpacing;
        float startY  = screenH * 0.5f - totalH * 0.5f;
        float centerX = screenW * 0.5f - CardW * 0.5f;

        for (int i = 0; i < SaveManager.SlotCount; i++)
        {
            float cy = startY + i * (CardH + CardSpacing);
            _cardRects[i] = (centerX, cy, CardW, CardH);

            // Hover highlight
            if (_hoveredCard == i)
                AddRect(elements, centerX - 2, cy - 2, CardW + 4, CardH + 4,
                    new Vector4(0.3f, 0.5f, 1f, 0.18f), null, 0.21f);

            if (_slotCardSrvs[i] is { } srv)
                AddSrv(elements, srv, centerX, cy, 0.25f);
        }
    }

    // ── Timeline View ─────────────────────────────────────────────────────

    private void BuildTimelineView(
        int screenW, int screenH,
        List<(Matrix4x4, Vector4, ID3D11ShaderResourceView?)> elements)
    {
        float centerX = screenW * 0.5f - EntryW * 0.5f;
        float contentStartY = screenH * 0.22f;
        _entryRects.Clear();

        // "JETZT SPEICHERN" button (save mode only)
        float entryStartY = contentStartY;
        if (_mode == SaveLoadMode.Save)
        {
            int snW = BtnW + 80;
            float snX = screenW * 0.5f - snW * 0.5f;
            float snY = contentStartY;
            _saveNowRect = (snX, snY, snW, BtnH);
            var snSrv = _hoveredSaveNow ? _saveNowHoverSrv : _saveNowNormalSrv;
            AddSrv(elements, snSrv, snX, snY, 0.2f);
            entryStartY = contentStartY + BtnH + EntrySpacing + 8;
        }
        else
        {
            _saveNowRect = default;
        }

        // Timeline entries
        for (int i = 0; i < _entrySrvs.Count; i++)
        {
            float ey = entryStartY + i * (EntryH + EntrySpacing);
            _entryRects.Add((centerX, ey, EntryW, EntryH));

            bool canHover = _mode == SaveLoadMode.Load;
            if (canHover && _hoveredEntry == i)
                AddRect(elements, centerX - 2, ey - 2, EntryW + 4, EntryH + 4,
                    new Vector4(0.3f, 0.5f, 1f, 0.18f), null, 0.21f);

            AddSrv(elements, _entrySrvs[i], centerX, ey, 0.25f);
        }

        // "KEINE SPEICHERPUNKTE" placeholder
        if (_entrySrvs.Count == 0 && _mode == SaveLoadMode.Load)
        {
            // Just show slot title implies no entries
        }
    }

    // ── Texture Builders ──────────────────────────────────────────────────

    private void RefreshTimeline()
    {
        foreach (var e in _entrySrvs) e.Dispose();
        _entrySrvs.Clear();
        _entryRects.Clear();

        _currentEntries = _saveManager.GetSlotEntries(_selectedSlot);
        foreach (var entry in _currentEntries)
            _entrySrvs.Add(RenderTimelineEntry(entry));
    }

    private TextSrv RenderSlotCard(int slotNum, SaveEntry? newest)
    {
        string line1 = $"SPEICHERSTAND {slotNum}";
        string line2 = newest != null
            ? newest.SavedAt.ToString("dd.MM.yyyy  HH:mm")
            : "Leer";
        var line2Color = newest != null
            ? new MagickColor("#AACCFF")
            : new MagickColor("#555577");

        using var img = new MagickImage(BgColor, (uint)CardW, (uint)CardH);

        img.Draw(new Drawables()
            .StrokeColor(BorderColor)
            .StrokeWidth(1.5)
            .FillColor(MagickColors.None)
            .Rectangle(1, 1, CardW - 2, CardH - 2));

        img.Settings.Font          = _fontBold;
        img.Settings.FontPointsize = 16;
        img.Settings.FillColor     = MagickColors.White;
        img.Annotate(line1, new MagickGeometry(14, 18, (uint)(CardW - 28), 26u), Gravity.Northwest);

        img.Settings.Font          = _fontNormal;
        img.Settings.FontPointsize = 13;
        img.Settings.FillColor     = line2Color;
        img.Annotate(line2, new MagickGeometry(14, 44, (uint)(CardW - 28), 22u), Gravity.Northwest);

        img.Flip();
        byte[] pixels = img.GetPixels().ToByteArray(PixelMapping.RGBA)
            ?? throw new InvalidOperationException("Failed to extract slot card pixels");
        return UploadTexture(pixels, CardW, CardH);
    }

    private TextSrv RenderTimelineEntry(SaveEntry entry)
    {
        string text = entry.SavedAt.ToString("dd.MM.yyyy  HH:mm:ss");

        using var img = new MagickImage(EntryBg, (uint)EntryW, (uint)EntryH);

        img.Draw(new Drawables()
            .StrokeColor(EntryBorder)
            .StrokeWidth(1)
            .FillColor(MagickColors.None)
            .Rectangle(1, 1, EntryW - 2, EntryH - 2));

        img.Settings.Font          = _fontNormal;
        img.Settings.FontPointsize = 14;
        img.Settings.FillColor     = new MagickColor("#CCDDFF");
        img.Annotate(text, new MagickGeometry(14, 0, (uint)(EntryW - 28), (uint)EntryH), Gravity.West);

        img.Flip();
        byte[] pixels = img.GetPixels().ToByteArray(PixelMapping.RGBA)
            ?? throw new InvalidOperationException("Failed to extract timeline entry pixels");
        return UploadTexture(pixels, EntryW, EntryH);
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

    // ── AddRect / AddSrv helpers ──────────────────────────────────────────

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
}
