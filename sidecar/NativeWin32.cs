using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace AgyDesktopSidecar;

public record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public PixelRect Intersect(PixelRect other)
    {
        int l = Math.Max(Left, other.Left);
        int t = Math.Max(Top, other.Top);
        int r = Math.Min(Right, other.Right);
        int b = Math.Min(Bottom, other.Bottom);
        return r > l && b > t ? new PixelRect(l, t, r, b) : default;
    }

    public PixelRect Union(PixelRect other)
    {
        if (IsEmpty) return other;
        if (other.IsEmpty) return this;
        return new PixelRect(
            Math.Min(Left, other.Left),
            Math.Min(Top, other.Top),
            Math.Max(Right, other.Right),
            Math.Max(Bottom, other.Bottom)
        );
    }
}

public sealed record MonitorSnapshot(
    int Left,
    int Top,
    int Width,
    int Height,
    int DpiX,
    int DpiY,
    bool IsPrimary,
    string DeviceName
)
{
    public PixelRect Rect => new(Left, Top, Left + Width, Top + Height);
}

public sealed record WindowSummary(
    string HwndHex,
    long HwndLong,
    int Pid,
    string ProcessName,
    string Title,
    string ClassName,
    string WindowToken,
    bool Visible,
    bool Enabled,
    bool Minimized,
    bool Elevated,
    bool IsChromiumLike,
    bool SecureDesktop,
    PixelRect WindowRect,
    PixelRect CropRect,
    bool IncludesPopups,
    MonitorSnapshot Monitor
);

public sealed record ListedWindow(
    string HwndHex,
    int Pid,
    string ProcessName,
    string Title,
    string ClassName,
    bool Minimized,
    bool Visible,
    bool Elevated,
    PixelRect Rect
);

public static class NativeWin32
{
    public const int GA_ROOT = 2;
    public const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    public const uint MONITOR_DEFAULTTONEAREST = 2;
    public const uint WM_GETOBJECT = 0x003D;
    public const uint SMTO_ABORTIFHUNG = 0x0002;
    public const uint WM_IME_CONTROL = 0x0283;
    public const int IMC_GETCONVERSIONMODE = 0x0001;
    public const int IMC_SETCONVERSIONMODE = 0x0002;
    public const int SW_RESTORE = 9;
    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    public const uint TOKEN_QUERY = 0x0008;
    public const int TokenElevation = 20;
    public const uint DESKTOP_READOBJECTS = 0x0001;
    public const int SRCCOPY = 0x00CC0020;
    public const int CAPTUREBLT = 0x40000000;
    public const uint DIB_RGB_COLORS = 0;
    public const int BI_RGB = 0;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_ELEVATION
    {
        public uint TokenIsElevated;
    }

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    public delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    public static extern IntPtr SetProcessDpiAwarenessContext(IntPtr value);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsWindowEnabled(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    public static extern IntPtr GetAncestor(IntPtr hWnd, int gaFlags);

    [DllImport("user32.dll")]
    public static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern IntPtr SendMessageTimeout(
        IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam,
        uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool BringWindowToTop(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    public static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseDesktop(IntPtr hDesktop);

    [DllImport("user32.dll")]
    public static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    public static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteObject(IntPtr ho);

    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateDIBSection(
        IntPtr hdc, ref BITMAPINFO pbmi, uint usage, out IntPtr ppvBits, IntPtr hSection, uint offset);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool BitBlt(
        IntPtr hdc, int x, int y, int cx, int cy, IntPtr hdcSrc, int x1, int y1, int rop);

    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("imm32.dll")]
    public static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hWnd);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint processAccess, bool bInheritHandle, uint processId);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(
        IntPtr TokenHandle, int TokenInformationClass, IntPtr TokenInformation, int TokenInformationLength, out int ReturnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static void EnablePerMonitorDpiV2()
    {
        try
        {
            SetProcessDpiAwarenessContext(new IntPtr(-4)); // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
        }
        catch { }
    }

    public static bool IsSecureDesktopActive()
    {
        IntPtr hDesk = OpenInputDesktop(0, false, DESKTOP_READOBJECTS);
        if (hDesk == IntPtr.Zero) return true;
        CloseDesktop(hDesk);
        return false;
    }

    public static bool IsProcessElevated(int pid)
    {
        if (pid <= 0) return false;
        IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, (uint)pid);
        if (hProc == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            return err == 5; // ERROR_ACCESS_DENIED => higher integrity / protected process
        }
        try
        {
            if (!OpenProcessToken(hProc, TOKEN_QUERY, out IntPtr hToken))
            {
                return Marshal.GetLastWin32Error() == 5;
            }
            try
            {
                int size = Marshal.SizeOf<TOKEN_ELEVATION>();
                IntPtr ptr = Marshal.AllocHGlobal(size);
                try
                {
                    if (GetTokenInformation(hToken, TokenElevation, ptr, size, out _))
                    {
                        var elev = Marshal.PtrToStructure<TOKEN_ELEVATION>(ptr);
                        return elev.TokenIsElevated != 0;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(ptr);
                }
            }
            finally
            {
                CloseHandle(hToken);
            }
        }
        finally
        {
            CloseHandle(hProc);
        }
        return false;
    }

    public static PixelRect GetVisibleWindowRect(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT dwmRect, Marshal.SizeOf<RECT>()) == 0)
        {
            var r = new PixelRect(dwmRect.Left, dwmRect.Top, dwmRect.Right, dwmRect.Bottom);
            if (!r.IsEmpty) return r;
        }
        if (GetWindowRect(hwnd, out RECT rect))
        {
            return new PixelRect(rect.Left, rect.Top, rect.Right, rect.Bottom);
        }
        return default;
    }

    public static string ReadWindowTitle(IntPtr hwnd)
    {
        var sb = new StringBuilder(256);
        int len = GetWindowText(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    public static string ReadClassName(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        int len = GetClassName(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    public static MonitorSnapshot GetMonitorSnapshot(IntPtr hMon)
    {
        var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (!GetMonitorInfo(hMon, ref mi))
        {
            var primary = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
            return new MonitorSnapshot(primary.X, primary.Y, primary.Width, primary.Height, 96, 96, true, "PRIMARY");
        }
        uint dpiX = 96, dpiY = 96;
        try
        {
            if (GetDpiForMonitor(hMon, 0, out uint dx, out uint dy) == 0)
            {
                dpiX = dx;
                dpiY = dy;
            }
        }
        catch { }

        return new MonitorSnapshot(
            mi.rcMonitor.Left,
            mi.rcMonitor.Top,
            mi.rcMonitor.Right - mi.rcMonitor.Left,
            mi.rcMonitor.Bottom - mi.rcMonitor.Top,
            (int)dpiX,
            (int)dpiY,
            (mi.dwFlags & 1) != 0,
            mi.szDevice ?? string.Empty
        );
    }

    public static List<MonitorSnapshot> GetAllMonitors()
    {
        var list = new List<MonitorSnapshot>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref RECT _, IntPtr _) =>
        {
            list.Add(GetMonitorSnapshot(hMon));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static MonitorSnapshot GetMonitorForWindow(IntPtr hwnd)
    {
        IntPtr hMon = hwnd != IntPtr.Zero
            ? MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST)
            : MonitorFromPoint(new POINT { X = 0, Y = 0 }, MONITOR_DEFAULTTONEAREST);
        return GetMonitorSnapshot(hMon);
    }

    public static string ComputeWindowToken(IntPtr hwnd, int pid)
    {
        long startTicks = 0;
        try
        {
            using var proc = Process.GetProcessById(pid);
            startTicks = proc.StartTime.Ticks;
        }
        catch { }
        string raw = $"{pid}:{startTicks}:{hwnd.ToInt64()}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string SafeProcessName(int pid)
    {
        if (pid <= 0) return string.Empty;
        try
        {
            using var proc = Process.GetProcessById(pid);
            return proc.ProcessName;
        }
        catch
        {
            return string.Empty;
        }
    }

    public static (PixelRect unionRect, bool includesPopups) ComputeWindowWithPopupsRect(IntPtr mainHwnd, int pid, PixelRect monitorRect)
    {
        PixelRect baseRect = GetVisibleWindowRect(mainHwnd).Intersect(monitorRect);
        if (baseRect.IsEmpty) return (monitorRect, false);

        PixelRect union = baseRect;
        bool foundPopup = false;

        EnumWindows((hWnd, _) =>
        {
            if (hWnd == mainHwnd || !IsWindowVisible(hWnd) || IsIconic(hWnd)) return true;
            GetWindowThreadProcessId(hWnd, out uint winPid);
            if ((int)winPid != pid) return true;

            string cls = ReadClassName(hWnd);
            PixelRect r = GetVisibleWindowRect(hWnd).Intersect(monitorRect);
            if (r.IsEmpty || r.Width < 16 || r.Height < 16) return true;

            // Include menus, dropdowns, dialogs, tooltips, or reasonably bounded popups of the same app
            bool isMenuOrPopup = cls == "#32768" || cls == "ComboLBox" || cls == "#32770" ||
                                 cls.Contains("Popup", StringComparison.OrdinalIgnoreCase) ||
                                 cls.Contains("Menu", StringComparison.OrdinalIgnoreCase) ||
                                 cls.Contains("DropDown", StringComparison.OrdinalIgnoreCase) ||
                                 (r.Width < monitorRect.Width * 0.9 && r.Height < monitorRect.Height * 0.9);
            if (isMenuOrPopup)
            {
                var next = union.Union(r);
                // Keep crop bounded sensibly on the same monitor
                if (next.Width <= monitorRect.Width && next.Height <= monitorRect.Height)
                {
                    if (next != union) foundPopup = true;
                    union = next;
                }
            }
            return true;
        }, IntPtr.Zero);

        return (union, foundPopup);
    }

    public static List<PixelRect> FindForeignToastRects(int targetPid, PixelRect monitorRect)
    {
        var rects = new List<PixelRect>();
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd)) return true;
            GetWindowThreadProcessId(hWnd, out uint pid);
            if ((int)pid == targetPid) return true;

            string cls = ReadClassName(hWnd);
            if (cls != "Windows.UI.Core.CoreWindow") return true;

            string title = ReadWindowTitle(hWnd);
            if (title.Contains("Notification", StringComparison.OrdinalIgnoreCase) ||
                title.Contains("通知", StringComparison.OrdinalIgnoreCase))
            {
                var r = GetVisibleWindowRect(hWnd).Intersect(monitorRect);
                if (!r.IsEmpty && r.Width < monitorRect.Width / 2 && r.Height < monitorRect.Height / 2)
                {
                    rects.Add(r);
                }
            }
            return true;
        }, IntPtr.Zero);
        return rects;
    }

    public static WindowSummary GetForegroundSummary()
    {
        bool secure = IsSecureDesktopActive();
        IntPtr hwnd = secure ? IntPtr.Zero : GetForegroundWindow();
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
        {
            var mon = GetMonitorForWindow(IntPtr.Zero);
            return new WindowSummary(
                "0x0", 0, 0, "", "", "", "", false, false, false, false, false, secure,
                mon.Rect, mon.Rect, false, mon
            );
        }

        GetWindowThreadProcessId(hwnd, out uint pidU);
        int pid = (int)pidU;
        string cls = ReadClassName(hwnd);
        string title = ReadWindowTitle(hwnd);
        string procName = SafeProcessName(pid);
        bool visible = IsWindowVisible(hwnd);
        bool enabled = IsWindowEnabled(hwnd);
        bool minimized = IsIconic(hwnd);
        bool elevated = IsProcessElevated(pid);
        var monitor = GetMonitorForWindow(hwnd);
        PixelRect winRect = minimized ? monitor.Rect : GetVisibleWindowRect(hwnd);
        var (cropRect, hasPopups) = minimized
            ? (monitor.Rect, false)
            : ComputeWindowWithPopupsRect(hwnd, pid, monitor.Rect);
        bool isChromium = cls.StartsWith("Chrome_WidgetWin", StringComparison.OrdinalIgnoreCase) ||
                          procName.Contains("chrome", StringComparison.OrdinalIgnoreCase) ||
                          procName.Contains("msedge", StringComparison.OrdinalIgnoreCase) ||
                          procName.Contains("code", StringComparison.OrdinalIgnoreCase) ||
                          procName.Contains("electron", StringComparison.OrdinalIgnoreCase);

        return new WindowSummary(
            $"0x{hwnd.ToInt64():x}",
            hwnd.ToInt64(),
            pid,
            procName,
            title,
            cls,
            ComputeWindowToken(hwnd, pid),
            visible,
            enabled,
            minimized,
            elevated,
            isChromium,
            secure,
            winRect,
            cropRect.IsEmpty ? monitor.Rect : cropRect,
            hasPopups,
            monitor
        );
    }

    public static bool RestoreForegroundWindow(IntPtr targetHwnd)
    {
        if (targetHwnd == IntPtr.Zero || !IsWindow(targetHwnd)) return false;
        if (GetForegroundWindow() == targetHwnd) return true;

        if (IsIconic(targetHwnd))
        {
            ShowWindow(targetHwnd, SW_RESTORE);
            Thread.Sleep(60);
        }

        IntPtr curFg = GetForegroundWindow();
        uint fgThread = curFg != IntPtr.Zero ? GetWindowThreadProcessId(curFg, out _) : 0;
        uint targetThread = GetWindowThreadProcessId(targetHwnd, out _);
        uint myThread = GetCurrentThreadId();

        bool attachedFg = false;
        bool attachedTarget = false;
        try
        {
            if (fgThread != 0 && fgThread != myThread)
                attachedFg = AttachThreadInput(myThread, fgThread, true);
            if (targetThread != 0 && targetThread != myThread && targetThread != fgThread)
                attachedTarget = AttachThreadInput(myThread, targetThread, true);

            BringWindowToTop(targetHwnd);
            SetForegroundWindow(targetHwnd);
        }
        finally
        {
            if (attachedTarget) AttachThreadInput(myThread, targetThread, false);
            if (attachedFg) AttachThreadInput(myThread, fgThread, false);
        }

        for (int i = 0; i < 6; i++)
        {
            if (GetForegroundWindow() == targetHwnd) return true;
            Thread.Sleep(25);
        }
        return GetForegroundWindow() == targetHwnd;
    }

    public static void WakeAccessibility(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            SendMessageTimeout(hwnd, WM_GETOBJECT, IntPtr.Zero, new IntPtr(-4), SMTO_ABORTIFHUNG, 150, out _);
        }
        catch { }
    }

    public static (bool ok, int previousMode) SetWindowImeEnglish(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return (false, 0);
        IntPtr imeWnd = ImmGetDefaultIMEWnd(hwnd);
        if (imeWnd == IntPtr.Zero) return (false, 0);

        IntPtr res = SendMessageTimeout(imeWnd, WM_IME_CONTROL, new IntPtr(IMC_GETCONVERSIONMODE), IntPtr.Zero, SMTO_ABORTIFHUNG, 120, out IntPtr prev);
        if (res == IntPtr.Zero) return (false, 0);
        int prevMode = prev.ToInt32();
        if (prevMode != 0)
        {
            SendMessageTimeout(imeWnd, WM_IME_CONTROL, new IntPtr(IMC_SETCONVERSIONMODE), IntPtr.Zero, SMTO_ABORTIFHUNG, 120, out _);
        }
        return (true, prevMode);
    }

    public static void RestoreWindowImeMode(IntPtr hwnd, int prevMode)
    {
        if (hwnd == IntPtr.Zero || prevMode == 0) return;
        IntPtr imeWnd = ImmGetDefaultIMEWnd(hwnd);
        if (imeWnd == IntPtr.Zero) return;
        SendMessageTimeout(imeWnd, WM_IME_CONTROL, new IntPtr(IMC_SETCONVERSIONMODE), new IntPtr(prevMode), SMTO_ABORTIFHUNG, 120, out _);
    }

    public static IntPtr ParseHwnd(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return IntPtr.Zero;
        string cleaned = hex.Trim();
        if (cleaned.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned[2..];
        return long.TryParse(cleaned, System.Globalization.NumberStyles.HexNumber, null, out long val)
            ? new IntPtr(val)
            : IntPtr.Zero;
    }

    private static readonly Dictionary<string, string[]> FriendlyWindowAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["wechat"] = new[] { "weixin", "wechat", "微信" },
        ["weixin"] = new[] { "weixin", "wechat", "微信" },
        ["微信"] = new[] { "weixin", "wechat", "微信" },
        ["vscode"] = new[] { "code", "visual studio code" },
        ["vs code"] = new[] { "code", "visual studio code" },
        ["chrome"] = new[] { "chrome", "google chrome" },
        ["edge"] = new[] { "msedge", "microsoft edge" },
        ["explorer"] = new[] { "explorer", "文件资源管理器", "file explorer" },
        ["notepad"] = new[] { "notepad", "记事本" },
        ["calculator"] = new[] { "calculatorapp", "计算器", "calculator" },
        ["settings"] = new[] { "systemsettings", "设置", "settings" },
        ["terminal"] = new[] { "windowsterminal", "wt", "终端", "terminal" },
        ["word"] = new[] { "winword", "word" },
        ["excel"] = new[] { "excel" },
    };

    public static List<ListedWindow> ListWindows(bool includeHiddenKnown = false)
    {
        var results = new List<ListedWindow>();
        int selfPid = Environment.ProcessId;

        EnumWindows((hWnd, _) =>
        {
            bool visible = IsWindowVisible(hWnd);
            if (!visible && !includeHiddenKnown) return true;

            GetWindowThreadProcessId(hWnd, out uint pidU);
            int pid = (int)pidU;
            if (pid <= 0 || pid == selfPid) return true;

            string title = ReadWindowTitle(hWnd);
            string cls = ReadClassName(hWnd);
            if (string.IsNullOrWhiteSpace(title)) return true;

            // Skip standard Windows shell background chrome
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow")
                return true;

            bool minimized = IsIconic(hWnd);
            PixelRect rect = minimized ? default : GetVisibleWindowRect(hWnd);
            if (visible && !minimized && (rect.Width < 80 || rect.Height < 40)) return true;

            string proc = SafeProcessName(pid);
            if (string.IsNullOrEmpty(proc)) return true;

            results.Add(new ListedWindow(
                $"0x{hWnd.ToInt64():x}",
                pid,
                proc,
                title,
                cls,
                minimized,
                visible,
                IsProcessElevated(pid),
                rect
            ));
            return true;
        }, IntPtr.Zero);

        return results;
    }

    public static (bool found, bool focused, ListedWindow? matched, WindowSummary foreground) FocusWindowByQuery(string query)
    {
        string q = (query ?? "").Trim();
        if (string.IsNullOrEmpty(q))
            return (false, false, null, GetForegroundSummary());

        // Direct HWND hex lookup
        if (q.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            IntPtr direct = ParseHwnd(q);
            if (direct != IntPtr.Zero && IsWindow(direct))
            {
                bool ok = RestoreForegroundWindow(direct);
                if (ok) Thread.Sleep(80);
                var fg = GetForegroundSummary();
                return (true, ok, null, fg);
            }
        }

        string[] needles = FriendlyWindowAliases.TryGetValue(q, out var mapped) ? mapped : new[] { q };
        var all = ListWindows(includeHiddenKnown: true);

        int Score(ListedWindow w)
        {
            int s = 0;
            foreach (var n in needles)
            {
                if (w.ProcessName.Equals(n, StringComparison.OrdinalIgnoreCase)) s = Math.Max(s, 100);
                else if (w.Title.Equals(n, StringComparison.OrdinalIgnoreCase)) s = Math.Max(s, 95);
                else if (w.ProcessName.Contains(n, StringComparison.OrdinalIgnoreCase)) s = Math.Max(s, 80);
                else if (w.Title.Contains(n, StringComparison.OrdinalIgnoreCase)) s = Math.Max(s, 70);
            }
            if (s == 0) return 0;
            if (w.Visible) s += 15;
            if (!w.Minimized) s += 5;
            return s;
        }

        var best = all
            .Select(w => (win: w, score: Score(w)))
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score)
            .FirstOrDefault();

        if (best.win == null)
            return (false, false, null, GetForegroundSummary());

        IntPtr target = ParseHwnd(best.win.HwndHex);
        if (!best.win.Visible)
        {
            ShowWindow(target, SW_RESTORE);
            Thread.Sleep(60);
        }
        bool focused = RestoreForegroundWindow(target);
        if (focused) Thread.Sleep(90);
        return (true, focused, best.win, GetForegroundSummary());
    }
}
