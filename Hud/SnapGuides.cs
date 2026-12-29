using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace StarCitizenOverlay;

/// <summary>
/// Full-screen, click-through overlay that draws alignment guide lines while a
/// widget is dragged. Implemented as a layered GDI window with a color-key
/// transparent background: a per-pixel WPF overlay re-composites the whole
/// screen on every mouse move, which made dragging feel laggy, while a plain
/// layered window with two 1-px lines is essentially free.
/// </summary>
static class SnapGuides
{
    private const string ClassName = "SnapGuideOverlay";
    private const uint WS_POPUP = 0x8000_0000;
    private const int WS_EX_LAYERED = 0x0008_0000;
    private const int WS_EX_TRANSPARENT = 0x0000_0020;
    private const int WS_EX_TOPMOST = 0x0000_0008;
    private const int WS_EX_TOOLWINDOW = 0x0000_0080;
    private const uint LWA_COLORKEY = 0x0000_0001;
    private const uint WM_PAINT = 0x000F, WM_ERASEBKGND = 0x0014;
    private const uint RDW_INVALIDATE = 0x0001, RDW_UPDATENOW = 0x0100;

    private static IntPtr hwnd;
    private static readonly WndProcDelegate WndProcRef = WndProc;
    private static int virtualLeft, virtualTop, virtualWidth, virtualHeight;
    private static double lineV, lineH;

    /// <summary>Shows guide lines at the given virtual-screen coordinates; 0 means "none".</summary>
    public static void Show(double vertical, double horizontal)
    {
        if (vertical == lineV && horizontal == lineH) return;
        lineV = vertical;
        lineH = horizontal;
        if (hwnd == IntPtr.Zero) CreateGuideWindow();
        if (hwnd != IntPtr.Zero)
            RedrawWindow(hwnd, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_UPDATENOW);
    }

    public static void Hide() => Show(0, 0);

    private static void CreateGuideWindow()
    {
        var screen = System.Windows.Forms.SystemInformation.VirtualScreen;
        virtualLeft = screen.Left;
        virtualTop = screen.Top;
        virtualWidth = screen.Width;
        virtualHeight = screen.Height;
        var wc = new WndClasEx
        {
            cbSize = (uint)Marshal.SizeOf<WndClasEx>(),
            lpfnWndProc = WndProcRef,
            hInstance = GetModuleHandle(null),
            lpszClassName = ClassName,
        };
        if (RegisterClassEx(ref wc) == 0) return;
        hwnd = CreateWindowEx(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_TOOLWINDOW,
            ClassName, "SnapGuides", WS_POPUP,
            virtualLeft, virtualTop, virtualWidth, virtualHeight,
            IntPtr.Zero, IntPtr.Zero, wc.hInstance, IntPtr.Zero);
        if (hwnd == IntPtr.Zero) return;
        // Black pixels become invisible and click-through; only the drawn lines show.
        SetLayeredWindowAttributes(hwnd, 0, 255, LWA_COLORKEY);
    }

    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_PAINT)
        {
            var ps = new PaintStruct();
            IntPtr hdc = BeginPaint(hWnd, ref ps);
            using (var g = Graphics.FromHdc(hdc))
            {
                g.Clear(Color.Black);
                using var pen = new Pen(Color.FromArgb(255, 0x4F, 0xC3, 0xF7));
                if (lineV != 0)
                {
                    int x = (int)Math.Round(lineV - virtualLeft);
                    g.DrawLine(pen, x, 0, x, virtualHeight);
                }
                if (lineH != 0)
                {
                    int y = (int)Math.Round(lineH - virtualTop);
                    g.DrawLine(pen, 0, y, virtualWidth, y);
                }
            }
            EndPaint(hWnd, ref ps);
            return IntPtr.Zero;
        }
        if (msg == WM_ERASEBKGND) return new IntPtr(1); // no flicker; WM_PAINT fills the background
        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClasEx
    {
        public uint cbSize;
        public uint style;
        public WndProcDelegate lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PaintStruct
    {
        public IntPtr hdc;
        public int fErase;
        public int left, top, right, bottom;
        public int fRestore;
        public int fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] rgbReserved;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassEx(ref WndClasEx lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int dwExStyle, string lpClassName, string lpWindowName,
        uint dwStyle, int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr hWnd, ref PaintStruct lpPaint);

    [DllImport("user32.dll")]
    private static extern bool EndPaint(IntPtr hWnd, ref PaintStruct lpPaint);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}