using System.Runtime.InteropServices;

namespace Xcom.Engine.Platform;

/// <summary>
/// Tracks keyboard state and mouse delta per frame.
/// Mouse capture mode: hides cursor, warps it to window center each frame,
/// and accumulates the delta for smooth first-person look.
/// </summary>
public sealed class InputSystem
{
    private readonly Win32Window _window;
    private readonly bool[]      _keysDown     = new bool[256];
    private readonly bool[]      _keysJustDown = new bool[256];

    private float _mouseDeltaX;
    private float _mouseDeltaY;
    private float _scrollDelta;    // accumulated notches this frame (1.0 per notch)
    private int   _mouseX;
    private int   _mouseY;
    private int   _lastMouseX;
    private int   _lastMouseY;
    private bool  _captureMouse;
    private bool  _firstCapture = true;

    public float MouseDeltaX    => _mouseDeltaX;
    public float MouseDeltaY    => _mouseDeltaY;
    public float MouseScrollDelta => _scrollDelta;
    public int MouseX => _mouseX;
    public int MouseY => _mouseY;

    public bool CaptureMouse
    {
        get => _captureMouse;
        set
        {
            if (_captureMouse == value) return;
            _captureMouse = value;
            _firstCapture = true;
            ShowCursorNative(!value);
        }
    }

    public InputSystem(Win32Window window)
    {
        _window = window;
        window.KeyChanged    += OnKeyChanged;
        window.MouseMoved    += OnMouseMoved;
        window.MouseScrolled += delta => _scrollDelta += delta / 120f;
    }

    /// <summary>Call at the start of each frame, BEFORE reading input state.</summary>
    public void BeginFrame()
    {
    }

    /// <summary>Call after input has been consumed for the frame.</summary>
    public void EndFrame()
    {
        _mouseDeltaX = 0f;
        _mouseDeltaY = 0f;
        _scrollDelta = 0f;
        Array.Clear(_keysJustDown, 0, _keysJustDown.Length);

        if (_captureMouse)
            WarpToCenter();
    }

    public bool IsKeyDown(Keys key)     => _keysDown[(uint)key & 0xFF];
    public bool IsKeyJustDown(Keys key) => _keysJustDown[(uint)key & 0xFF];

    // ---- Internal ----

    private void OnKeyChanged(uint vk, bool isDown)
    {
        int idx = (int)(vk & 0xFF);
        if (isDown && !_keysDown[idx])
            _keysJustDown[idx] = true;
        _keysDown[idx] = isDown;
    }

    private void OnMouseMoved(int x, int y)
    {
        _mouseX = x;
        _mouseY = y;

        if (!_captureMouse) return;

        if (_firstCapture)
        {
            _lastMouseX  = x;
            _lastMouseY  = y;
            _firstCapture = false;
            return;
        }

        _mouseDeltaX += x - _lastMouseX;
        _mouseDeltaY += y - _lastMouseY;
        _lastMouseX   = x;
        _lastMouseY   = y;
    }

    private void WarpToCenter()
    {
        int cx = _window.Width  / 2;
        int cy = _window.Height / 2;
        _window.SetCursorClientPos(cx, cy);
        _lastMouseX = cx;
        _lastMouseY = cy;
    }

    // ---- P/Invoke ----

    [DllImport("user32.dll")]
    private static extern int ShowCursor(bool bShow);

    private static void ShowCursorNative(bool show)
    {
        // ShowCursor uses a reference count; call until it reaches the desired state
        if (show)
            while (ShowCursor(true) < 0) { }
        else
            while (ShowCursor(false) >= 0) { }
    }
}
