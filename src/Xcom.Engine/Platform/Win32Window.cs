using System.Runtime.InteropServices;

namespace Xcom.Engine.Platform;

/// <summary>
/// Win32 HWND window created via P/Invoke.
/// Owns its own WndProc and message loop polling.
/// </summary>
public sealed class Win32Window : IDisposable
{
    // ---- Win32 constants ----
    private const uint WS_OVERLAPPEDWINDOW = 0x00CF0000;
    private const uint CS_HREDRAW          = 0x0002;
    private const uint CS_VREDRAW          = 0x0001;
    private const int  SW_SHOW             = 5;
    private const uint PM_REMOVE           = 0x0001;
    private const uint WM_DESTROY          = 0x0002;
    private const uint WM_CLOSE            = 0x0010;
    private const uint WM_SIZE             = 0x0005;
    private const uint WM_QUIT             = 0x0012;
    private const uint WM_KEYDOWN          = 0x0100;
    private const uint WM_KEYUP            = 0x0101;
    private const uint WM_MOUSEMOVE        = 0x0200;
    private const uint WM_MOUSEWHEEL      = 0x020A;
    private const uint WM_LBUTTONDOWN     = 0x0201;
    private const uint WM_LBUTTONUP       = 0x0202;
    private const uint WM_RBUTTONDOWN     = 0x0204;
    private const uint WM_RBUTTONUP       = 0x0205;
    private static readonly IntPtr IDC_ARROW = new IntPtr(32512);
    private const int CW_USEDEFAULT        = unchecked((int)0x80000000);
    private const string WindowClassName   = "XcomEngineWindow";

    // ---- State ----
    private IntPtr _hwnd;
    private bool   _shouldClose;
    private int    _width;
    private int    _height;

    // Keep delegate alive so GC won't collect it while window is alive
    private readonly WndProcDelegate _wndProcDelegate;

    // ---- Public API ----
    public IntPtr Handle      => _hwnd;
    public bool   ShouldClose => _shouldClose;
    public int    Width       => _width;
    public int    Height      => _height;

    public event Action<int, int>?    Resized;
    public event Action<uint, bool>?  KeyChanged;    // (vkCode, isDown)
    public event Action<int, int>?    MouseMoved;    // (clientX, clientY)
    public event Action<int>?         MouseScrolled; // raw wheel delta (120 per notch)

    public Win32Window(string title, int width, int height)
    {
        _width  = width;
        _height = height;

        _wndProcDelegate = WndProc;

        var wc = new WNDCLASSEX
        {
            cbSize        = Marshal.SizeOf<WNDCLASSEX>(),
            style         = CS_HREDRAW | CS_VREDRAW,
            lpfnWndProc   = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
            hInstance     = GetModuleHandle(null),
            hCursor       = LoadCursor(IntPtr.Zero, IDC_ARROW),
            lpszClassName = WindowClassName,
        };

        if (RegisterClassEx(ref wc) == 0)
            throw new InvalidOperationException($"RegisterClassEx failed: {Marshal.GetLastWin32Error()}");

        // Adjust window rect so the *client area* matches the requested size
        var rect = new RECT { left = 0, top = 0, right = width, bottom = height };
        AdjustWindowRect(ref rect, WS_OVERLAPPEDWINDOW, bMenu: false);
        int winW = rect.right  - rect.left;
        int winH = rect.bottom - rect.top;

        _hwnd = CreateWindowEx(
            dwExStyle   : 0,
            lpClassName : WindowClassName,
            lpWindowName: title,
            dwStyle     : WS_OVERLAPPEDWINDOW,
            x: CW_USEDEFAULT, y: CW_USEDEFAULT,
            nWidth : winW, nHeight: winH,
            hWndParent: IntPtr.Zero,
            hMenu     : IntPtr.Zero,
            hInstance : GetModuleHandle(null),
            lpParam   : IntPtr.Zero);

        if (_hwnd == IntPtr.Zero)
            throw new InvalidOperationException($"CreateWindowEx failed: {Marshal.GetLastWin32Error()}");

        ShowWindow(_hwnd, SW_SHOW);
        UpdateWindow(_hwnd);
    }

    /// <summary>Pump all pending Win32 messages without blocking.</summary>
    public void PollEvents()
    {
        while (PeekMessage(out var msg, IntPtr.Zero, 0, 0, PM_REMOVE))
        {
            if (msg.message == WM_QUIT)
            {
                _shouldClose = true;
                return;
            }
            TranslateMessage(ref msg);
            DispatchMessage(ref msg);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_CLOSE:
                DestroyWindow(hwnd);
                return IntPtr.Zero;

            case WM_DESTROY:
                PostQuitMessage(0);
                return IntPtr.Zero;

            case WM_SIZE:
            {
                int w = LOWORD(lParam);
                int h = HIWORD(lParam);
                if (w > 0 && h > 0 && (w != _width || h != _height))
                {
                    _width  = w;
                    _height = h;
                    Resized?.Invoke(w, h);
                }
                return IntPtr.Zero;
            }

            case WM_KEYDOWN:
                KeyChanged?.Invoke((uint)wParam, true);
                return IntPtr.Zero;

            case WM_KEYUP:
                KeyChanged?.Invoke((uint)wParam, false);
                return IntPtr.Zero;

            case WM_LBUTTONDOWN:
                KeyChanged?.Invoke((uint)Keys.MouseLeft, true);
                return IntPtr.Zero;

            case WM_LBUTTONUP:
                KeyChanged?.Invoke((uint)Keys.MouseLeft, false);
                return IntPtr.Zero;

            case WM_RBUTTONDOWN:
                KeyChanged?.Invoke((uint)Keys.MouseRight, true);
                return IntPtr.Zero;

            case WM_RBUTTONUP:
                KeyChanged?.Invoke((uint)Keys.MouseRight, false);
                return IntPtr.Zero;

            case WM_MOUSEMOVE:
                MouseMoved?.Invoke(LOWORD(lParam), HIWORD(lParam));
                return IntPtr.Zero;

            case WM_MOUSEWHEEL:
                // High word of wParam = signed wheel delta (120 per notch)
                MouseScrolled?.Invoke((short)((wParam.ToInt64() >> 16) & 0xFFFF));
                return IntPtr.Zero;
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    /// <summary>Move the cursor to a position in the window's client area.</summary>
    public void SetCursorClientPos(int clientX, int clientY)
    {
        var pt = new POINT { x = clientX, y = clientY };
        ClientToScreen(_hwnd, ref pt);
        SetCursorPos(pt.x, pt.y);
    }

    public void SetTitle(string title)
    {
        SetWindowText(_hwnd, title);
    }

    /// <summary>Sends a WM_CLOSE to the window, triggering an orderly shutdown.</summary>
    public void RequestClose()
    {
        if (_hwnd != IntPtr.Zero)
            SendMessage(_hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    private static int LOWORD(IntPtr value) => (short)(value.ToInt64() & 0xFFFF);
    private static int HIWORD(IntPtr value) => (short)((value.ToInt64() >> 16) & 0xFFFF);

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }

    // ---- P/Invoke ----
    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public int    cbSize;
        public uint   style;
        public IntPtr lpfnWndProc;
        public int    cbClsExtra;
        public int    cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string  lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint   message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint   time;
        public int    ptX;
        public int    ptY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left, top, right, bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x, y;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern short RegisterClassEx(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        uint dwExStyle, string lpClassName, string lpWindowName,
        uint dwStyle, int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool UpdateWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd,
        uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr hInstance, IntPtr lpCursorName);

    [DllImport("user32.dll")]
    private static extern bool AdjustWindowRect(ref RECT lpRect, uint dwStyle, bool bMenu);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetWindowText(IntPtr hWnd, string lpString);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
}
