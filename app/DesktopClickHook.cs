using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace EvaMagiWallpaper;

/// <summary>
/// Lightweight WH_MOUSE_LL observer that detects left-clicks directly on the Windows Desktop
/// inside the center MAGI button hitbox without interfering with any normal application windows.
/// </summary>
internal sealed class DesktopClickHook : IDisposable
{
    private const int WH_MOUSE_LL = 14;
    private const int WM_LBUTTONUP = 0x0202;
    private const uint GA_ROOT = 2;

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int x; public int y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT pt);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint gaFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    private readonly LowLevelMouseProc _proc;
    private IntPtr _hookId;
    private Rectangle _hitRect;
    private readonly Action _onHit;

    public DesktopClickHook(Action onHit)
    {
        _onHit = onHit;
        _proc = HookCallback;
        using var curProc = Process.GetCurrentProcess();
        using var curMod = curProc.MainModule!;
        _hookId = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(curMod.ModuleName), 0);
    }

    public void SetHitRect(Rectangle rect)
    {
        _hitRect = Rectangle.Inflate(rect, 14, 14);
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == (IntPtr)WM_LBUTTONUP && !_hitRect.IsEmpty)
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            if (_hitRect.Contains(info.pt.x, info.pt.y) && IsDesktopPoint(info.pt))
            {
                _onHit();
            }
        }
        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private static bool IsDesktopPoint(POINT pt)
    {
        IntPtr hwnd = WindowFromPoint(pt);
        if (hwnd == IntPtr.Zero) return false;

        var cls = new StringBuilder(64);
        GetClassName(hwnd, cls, cls.Capacity);
        string c1 = cls.ToString();
        if (c1 is "SysListView32" or "SHELLDLL_DefView" or "WorkerW" or "Progman")
            return true;

        IntPtr root = GetAncestor(hwnd, GA_ROOT);
        if (root != IntPtr.Zero && root != hwnd)
        {
            cls.Clear();
            GetClassName(root, cls, cls.Capacity);
            string c2 = cls.ToString();
            if (c2 is "WorkerW" or "Progman")
                return true;
        }
        return false;
    }

    public void Dispose()
    {
        if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }
}
