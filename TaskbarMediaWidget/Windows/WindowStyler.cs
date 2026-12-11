using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TaskbarMediaWidget.Windows;

/// <summary>
/// Win32/DWM styling helpers: hiding a window from Alt+Tab/the taskbar app list, keeping it
/// topmost without stealing focus, and applying Windows 11 dark-mode/rounded-corner window
/// attributes. All calls are best-effort — DWM attributes that don't exist on the running Windows
/// build simply fail their HRESULT and are ignored rather than throwing.
///
/// Deliberately NOT using DWMWA_SYSTEMBACKDROP_TYPE (Mica/Acrylic): plain WPF windows aren't
/// hooked into DWM's composition pipeline the way native Win32/WinUI3 apps are, and applying a
/// system backdrop to one is a known incompatibility — it can leave the window's own WPF-rendered
/// content invisible, showing only a blank backdrop. The semi-transparent brush on the content
/// Border plus real DWM corner-rounding gets a close, reliable approximation without that risk.
/// </summary>
internal static class WindowStyler
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_APPWINDOW = 0x00040000;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

    private const int DWMWCP_ROUND = 2;

    [DllImport("user32.dll")]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);
    private const uint GW_HWNDPREV = 3;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOREDRAW = 0x0008;
    private const uint SWP_NOACTIVATE = 0x0010;

    /// <summary>Marks the window as a non-activating tool window so it never shows in Alt+Tab, never takes taskbar space, and never steals focus on click.</summary>
    public static void MakeToolWindow(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        exStyle |= WS_EX_TOOLWINDOW;
        exStyle |= WS_EX_NOACTIVATE;
        exStyle &= ~WS_EX_APPWINDOW;
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle);
    }

    /// <summary>
    /// Re-asserts topmost z-order above the taskbar without stealing focus or moving the window.
    /// Never sets cross-process ownership (e.g. GWL_HWNDPARENT to Explorer), which would attach thread
    /// input queues to explorer.exe and cause keyboard/trackpad desynchronization, sticky keys, and pointer glitches.
    /// </summary>
    public static void PinAboveTaskbar(Window window, IntPtr taskbarHwnd = default)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        if (taskbarHwnd != IntPtr.Zero && IsWindowAbove(hwnd, taskbarHwnd))
        {
            return;
        }

        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);

        // Windows can ignore a plain HWND_TOPMOST call when the window already has WS_EX_TOPMOST.
        // If it is still below the taskbar, toggle NOTOPMOST -> TOPMOST to force z-order re-insertion.
        if (taskbarHwnd != IntPtr.Zero && !IsWindowAbove(hwnd, taskbarHwnd))
        {
            SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_NOREDRAW);
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
        }
    }

    private static bool IsWindowAbove(IntPtr hwnd, IntPtr targetHwnd)
    {
        IntPtr current = GetWindow(targetHwnd, GW_HWNDPREV);
        for (int i = 0; current != IntPtr.Zero && i < 128; i++)
        {
            if (current == hwnd) return true;
            current = GetWindow(current, GW_HWNDPREV);
        }
        return false;
    }

    /// <summary>
    /// The window's actual on-screen rect in physical pixels — the same coordinate space
    /// SHAppBarMessage/GetWindowRect report the taskbar in, so the two can be compared directly
    /// to verify the widget is exactly flush with the bar rather than eyeballing it.
    /// </summary>
    public static Rect GetPhysicalBounds(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out RECT r)) return Rect.Empty;

        return new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    /// <summary>Applies real Windows 11 DWM corner rounding to a window (safe/reliable on WPF, unlike system backdrop types).</summary>
    public static void ApplyRoundedCorners(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        int corner = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
    }

    /// <summary>Toggles the DWM immersive dark-mode frame (affects backdrop tinting) to match system theme.</summary>
    public static void SetDarkMode(Window window, bool isDark)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        int value = isDark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int));
    }
}
