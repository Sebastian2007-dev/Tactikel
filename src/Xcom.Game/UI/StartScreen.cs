using System.Numerics;
using ImageMagick;
using ImageMagick.Drawing;
using Vortice.Direct3D11;
using Xcom.Engine.Renderer.Resources;

namespace Xcom.Game.UI;

public enum StartScreenAction { None, NewGame, Load, Quit }

/// <summary>
/// Start screen with title, subtitle and three menu buttons.
/// Call <see cref="BuildElements"/> each frame to get the render list,
/// and <see cref="Update"/> to handle mouse interaction.
/// </summary>
public sealed class StartScreen : IDisposable
{
    // ---- Layout constants ----
    private const float BtnW       = 340f;
    private const float BtnH       = 52f;
    private const float BtnSpacing = 14f;

    // ---- Colors (ImageMagick hex) ----
    private static readonly MagickColor ColBtnBg          = new("#0e0e24");
    private static readonly MagickColor ColBtnBgHover     = new("#1c1c3e");
    private static readonly MagickColor ColBtnBorder      = new("#2c2c60");
    private static readonly MagickColor ColBtnBorderHover = new("#5566dd");
    private static readonly MagickColor ColBtnText        = MagickColors.White;
    private static readonly MagickColor ColBtnTextDis     = new("#44445a");

    // ---- Button metadata ----
    private static readonly string[] ButtonLabels = ["NEUES SPIEL", "FORTSETZEN", "BEENDEN"];
    private readonly bool[] ButtonEnabled;   // set in constructor based on hasSaves

    // ---- Owned GPU textures ----
    private readonly TextSrv   _titleSrv;
    private readonly TextSrv   _subtitleSrv;
    private readonly TextSrv[] _btnNormal = new TextSrv[3];
    private readonly TextSrv[] _btnHover  = new TextSrv[3];

    // ---- Hit rects (screen space, updated each frame) ----
    private readonly (float X, float Y, float W, float H)[] _btnRects =
        new (float, float, float, float)[3];

    private int _hoveredButton = -1;

    // ---- Public API ----

    public StartScreen(ID3D11Device device, string fontBold, string fontNormal,
                       bool hasSaves = false)
    {
        ButtonEnabled = [true, hasSaves, true];

        _titleSrv    = TextRenderer.RenderText(device, "TACTIKAL",        fontBold,   68, MagickColors.White,       paddingX: 28, paddingY: 14);
        _subtitleSrv = TextRenderer.RenderText(device, "TACTICAL COMBAT", fontNormal, 18, new MagickColor("#8888bb"), paddingX: 18, paddingY: 6);

        for (int i = 0; i < 3; i++)
        {
            var textColor = ButtonEnabled[i] ? ColBtnText : ColBtnTextDis;
            _btnNormal[i] = TextRenderer.RenderFixed(device, ButtonLabels[i], fontBold, 15,
                textColor, ColBtnBg, (int)BtnW, (int)BtnH, ColBtnBorder);

            _btnHover[i] = ButtonEnabled[i]
                ? TextRenderer.RenderFixed(device, ButtonLabels[i], fontBold, 15,
                    ColBtnText, ColBtnBgHover, (int)BtnW, (int)BtnH, ColBtnBorderHover)
                : _btnNormal[i]; // disabled: no hover state
        }
    }

    /// <summary>
    /// Populates <paramref name="elements"/> with (World, Color, SRV?) tuples for the current frame.
    /// Passing <c>null</c> for SRV means "use white fallback texture × Color".
    /// </summary>
    public void BuildElements(
        int screenW, int screenH,
        List<(Matrix4x4 World, Vector4 Color, ID3D11ShaderResourceView? Srv)> elements)
    {
        elements.Clear();

        // Background: full-screen dark quad (solid color, white fallback texture)
        AddRect(elements, 0, 0, screenW, screenH, new Vector4(0.04f, 0.04f, 0.09f, 1f), null, 0.1f);

        // Title (centered horizontally, upper third)
        float titleY = screenH * 0.20f;
        AddSrv(elements, _titleSrv, (screenW - _titleSrv.Width) / 2f, titleY, 0.2f);

        // Subtitle
        float subY = titleY + _titleSrv.Height + 4f;
        AddSrv(elements, _subtitleSrv, (screenW - _subtitleSrv.Width) / 2f, subY, 0.2f);

        // Separator line
        float lineY = subY + _subtitleSrv.Height + 20f;
        AddRect(elements, (screenW - 260f) / 2f, lineY, 260f, 1f, new Vector4(0.24f, 0.24f, 0.50f, 1f), null, 0.2f);

        // Buttons (centered vertically in lower half)
        float totalBtnH = 3 * BtnH + 2 * BtnSpacing;
        float startY    = screenH * 0.55f - totalBtnH / 2f;

        for (int i = 0; i < 3; i++)
        {
            float bx = (screenW - BtnW) / 2f;
            float by = startY + i * (BtnH + BtnSpacing);
            _btnRects[i] = (bx, by, BtnW, BtnH);

            var srv = (_hoveredButton == i) ? _btnHover[i] : _btnNormal[i];
            AddSrv(elements, new TextSrv(srv.Srv, (int)BtnW, (int)BtnH), bx, by, 0.3f);
        }
    }

    /// <summary>
    /// Updates hover state and returns any pending action.
    /// <paramref name="leftClicked"/> should be true only on the frame the left button was pressed.
    /// </summary>
    public StartScreenAction Update(int mouseX, int mouseY, bool leftClicked)
    {
        _hoveredButton = -1;
        for (int i = 0; i < 3; i++)
        {
            var (x, y, w, h) = _btnRects[i];
            if (ButtonEnabled[i] && mouseX >= x && mouseX < x + w && mouseY >= y && mouseY < y + h)
            {
                _hoveredButton = i;
                if (leftClicked)
                    return i switch
                    {
                        0 => StartScreenAction.NewGame,
                        1 => StartScreenAction.Load,
                        _ => StartScreenAction.Quit,
                    };
            }
        }
        return StartScreenAction.None;
    }

    public void Dispose()
    {
        _titleSrv.Dispose();
        _subtitleSrv.Dispose();
        for (int i = 0; i < 3; i++)
        {
            _btnNormal[i].Dispose();
            if (ButtonEnabled[i]) _btnHover[i].Dispose();
        }
    }

    // ---- Helpers ----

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
