using System.Numerics;
using ImageMagick;
using Vortice.Direct3D11;
using Xcom.Engine.Renderer.Resources;

namespace Xcom.Game.UI;

public enum PauseScreenAction { None, Resume, Save, Load, MainMenu }

/// <summary>
/// Semi-transparent pause overlay with 4 buttons.
/// Renders on top of the current game scene.
/// </summary>
public sealed class PauseScreen : IDisposable
{
    // ── Layout constants ──────────────────────────────────────────────────
    private const float BtnW       = 340f;
    private const float BtnH       = 52f;
    private const float BtnSpacing = 14f;

    // ── Colors ────────────────────────────────────────────────────────────
    private static readonly MagickColor ColBtnBg          = new("#0e0e24");
    private static readonly MagickColor ColBtnBgHover     = new("#1c1c3e");
    private static readonly MagickColor ColBtnBorder      = new("#2c2c60");
    private static readonly MagickColor ColBtnBorderHover = new("#5566dd");

    private static readonly string[] ButtonLabels =
        ["WEITERSPIELEN", "SPEICHERN", "LADEN", "HAUPTMENÜ"];

    // ── GPU textures ─────────────────────────────────────────────────────
    private readonly TextSrv _titleSrv;
    private readonly TextSrv[] _btnNormal = new TextSrv[4];
    private readonly TextSrv[] _btnHover  = new TextSrv[4];

    // ── Hit rects ─────────────────────────────────────────────────────────
    private readonly (float X, float Y, float W, float H)[] _btnRects =
        new (float, float, float, float)[4];

    private int _hoveredButton = -1;

    // ── Public API ────────────────────────────────────────────────────────

    public PauseScreen(ID3D11Device device, string fontBold)
    {
        _titleSrv = TextRenderer.RenderText(device, "PAUSE", fontBold, 48,
            new MagickColor("#aaaacc"), paddingX: 24, paddingY: 10);

        for (int i = 0; i < 4; i++)
        {
            _btnNormal[i] = TextRenderer.RenderFixed(device, ButtonLabels[i], fontBold, 15,
                MagickColors.White, ColBtnBg, (int)BtnW, (int)BtnH, ColBtnBorder);
            _btnHover[i] = TextRenderer.RenderFixed(device, ButtonLabels[i], fontBold, 15,
                MagickColors.White, ColBtnBgHover, (int)BtnW, (int)BtnH, ColBtnBorderHover);
        }
    }

    /// <summary>
    /// Populates <paramref name="elements"/> for the current frame.
    /// The caller is responsible for rendering the full-screen dim quad first.
    /// </summary>
    public void BuildElements(
        int screenW, int screenH,
        List<(Matrix4x4 World, Vector4 Color, ID3D11ShaderResourceView? Srv)> elements)
    {
        elements.Clear();

        // Full-screen dim overlay
        AddRect(elements, 0, 0, screenW, screenH, new Vector4(0f, 0f, 0f, 0.62f), null, 0.1f);

        // Title
        float titleY = screenH * 0.30f;
        AddSrv(elements, _titleSrv, (screenW - _titleSrv.Width) / 2f, titleY, 0.2f);

        // Buttons
        float totalBtnH = 4 * BtnH + 3 * BtnSpacing;
        float startY    = screenH * 0.50f - totalBtnH / 2f;

        for (int i = 0; i < 4; i++)
        {
            float bx = (screenW - BtnW) / 2f;
            float by = startY + i * (BtnH + BtnSpacing);
            _btnRects[i] = (bx, by, BtnW, BtnH);

            var srv = (_hoveredButton == i) ? _btnHover[i] : _btnNormal[i];
            AddSrv(elements, new TextSrv(srv.Srv, (int)BtnW, (int)BtnH), bx, by, 0.3f);
        }
    }

    public PauseScreenAction Update(int mouseX, int mouseY, bool leftClicked)
    {
        _hoveredButton = -1;
        for (int i = 0; i < 4; i++)
        {
            var (x, y, w, h) = _btnRects[i];
            if (mouseX >= x && mouseX < x + w && mouseY >= y && mouseY < y + h)
            {
                _hoveredButton = i;
                if (leftClicked)
                    return i switch
                    {
                        0 => PauseScreenAction.Resume,
                        1 => PauseScreenAction.Save,
                        2 => PauseScreenAction.Load,
                        3 => PauseScreenAction.MainMenu,
                        _ => PauseScreenAction.None,
                    };
            }
        }
        return PauseScreenAction.None;
    }

    public void Dispose()
    {
        _titleSrv.Dispose();
        for (int i = 0; i < 4; i++)
        {
            _btnNormal[i].Dispose();
            _btnHover[i].Dispose();
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────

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
