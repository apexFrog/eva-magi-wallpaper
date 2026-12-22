using System.Runtime.InteropServices;
using System.Text;

namespace EvaMagiWallpaper;

internal static class Win32Wallpaper
{
    private const uint WM_SPAWN_WORKER = 0x052C;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SPI_GETDESKWALLPAPER = 0x0073;
    private const uint SPI_SETDESKWALLPAPER = 0x0014;
    private const uint SPIF_UPDATEINIFILE = 0x01;
    private const uint SPIF_SENDCHANGE = 0x02;
    private const uint RDW_INVALIDATE = 0x0001;
    private const uint RDW_ERASE = 0x0004;
    private const uint RDW_ALLCHILDREN = 0x0080;
    private const uint RDW_UPDATENOW = 0x0100;
    private const int SW_HIDE = 0;
    private const int SW_SHOW = 5;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parentHandle, IntPtr childAfter, string? className, string? windowTitle);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam,
        uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, StringBuilder pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, string pvParam, uint fWinIni);

    [DllImport("user32.dll")]
    private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    public static IntPtr GetWorkerW()
    {
        IntPtr progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero)
            return IntPtr.Zero;

        SendMessageTimeout(progman, WM_SPAWN_WORKER, new IntPtr(0xD), new IntPtr(0x1), 0x0, 1000, out _);
        SendMessageTimeout(progman, WM_SPAWN_WORKER, IntPtr.Zero, IntPtr.Zero, 0x0, 1000, out _);

        IntPtr workerw = IntPtr.Zero;
        EnumWindows((tophandle, _) =>
        {
            IntPtr defView = FindWindowEx(tophandle, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                workerw = FindWindowEx(IntPtr.Zero, tophandle, "WorkerW", null);
                if (workerw == IntPtr.Zero)
                    workerw = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            }
            return true;
        }, IntPtr.Zero);

        return workerw != IntPtr.Zero ? workerw : progman;
    }

    public static bool AttachToDesktop(IntPtr formHandle, Rectangle bounds)
    {
        IntPtr workerw = GetWorkerW();
        if (workerw == IntPtr.Zero)
            return false;

        int exStyle = GetWindowLong(formHandle, GWL_EXSTYLE);
        SetWindowLong(formHandle, GWL_EXSTYLE, exStyle | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        ShowWindow(workerw, SW_SHOW);
        SetParent(formHandle, workerw);
        SetWindowPos(formHandle, IntPtr.Zero, 0, 0, bounds.Width, bounds.Height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        return true;
    }

    public static void DetachFromDesktop(IntPtr formHandle)
    {
        SetParent(formHandle, IntPtr.Zero);
    }

    /// <summary>
    /// Properly restores the user's original Windows wallpaper so WorkerW never stays black.
    /// </summary>
    public static void RefreshDesktop()
    {
        try
        {
            IntPtr progman = FindWindow("Progman", null);

            // Hide the spawned empty WorkerW layer that otherwise stays opaque black over the real wallpaper
            IntPtr workerw = FindExistingWorkerW(progman);
            if (workerw != IntPtr.Zero && workerw != progman)
                ShowWindow(workerw, SW_HIDE);

            var sb = new StringBuilder(512);
            SystemParametersInfo(SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0);
            string currentWall = sb.ToString();

            if (!string.IsNullOrWhiteSpace(currentWall))
                SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, currentWall, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);

            if (progman != IntPtr.Zero)
                RedrawWindow(progman, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW);

            InvalidateRect(IntPtr.Zero, IntPtr.Zero, true);
        }
        catch { }
    }

    private static IntPtr FindExistingWorkerW(IntPtr progman)
    {
        IntPtr workerw = IntPtr.Zero;
        EnumWindows((tophandle, _) =>
        {
            IntPtr defView = FindWindowEx(tophandle, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                workerw = FindWindowEx(IntPtr.Zero, tophandle, "WorkerW", null);
                if (workerw == IntPtr.Zero && progman != IntPtr.Zero)
                    workerw = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            }
            return true;
        }, IntPtr.Zero);
        return workerw;
    }
}
