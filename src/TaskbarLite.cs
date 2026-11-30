// TaskbarLite - 任务栏实时监控：CPU 温度 / 显卡温度 / 网速
// 目标框架: .NET Framework 4.x (Windows 内置，无需安装运行时)
// 编译: build.ps1 (csc.exe)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("TaskbarLite")]
[assembly: System.Reflection.AssemblyProduct("TaskbarLite")]
[assembly: System.Reflection.AssemblyDescription("Windows 任务栏 CPU/显卡温度与网速监控")]
[assembly: System.Reflection.AssemblyVersion("1.0.2.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.2.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.0.2")]
[assembly: System.Reflection.AssemblyCopyright("MIT License")]

static class Program
{
    const string MutexName = "Local\\TaskbarLite.SingleInstance";

    [STAThread]
    static void Main(string[] args)
    {
        bool autostart = Array.IndexOf(args, "--autostart") >= 0;
        bool noElevate = Array.IndexOf(args, "--no-elevate") >= 0;
        bool elevatedTry = Array.IndexOf(args, "--elevated") >= 0;

        Config.Load();

        // 调试：自检后退出
        if (Array.IndexOf(args, "--selftest") >= 0)
        {
            string report = "";
            try
            {
                using (Widget wgt = new Widget())
                {
                    wgt.CreateControl();
                    report = wgt.Selftest();
                }
            }
            catch (Exception ex) { report = "SELFTEST FAILED: " + ex; }
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(
                System.IO.Path.GetDirectoryName(Application.ExecutablePath) ?? ".", "selftest.txt"),
                report, System.Text.Encoding.UTF8); } catch { }
            return;
        }

        // 调试：仅渲染一张预览图后退出
        int shotIdx = Array.IndexOf(args, "--shot");
        if (shotIdx >= 0 && shotIdx + 1 < args.Length)
        {
            try
            {
                using (Widget wgt = new Widget())
                {
                    wgt.CreateControl();
                    wgt.SaveShot(args[shotIdx + 1]);
                }
            }
            catch (Exception ex)
            {
                try { MessageBox.Show(ex.ToString(), "TaskbarLite"); } catch { }
            }
            return;
        }

        // CPU 温度需要经 WMI 访问 ACPI/EC，必须有管理员权限。
        // 开机自启走"任务计划程序(最高权限)"，所以日常不会有 UAC 弹窗。
        // elevatedTry：这是提权重启后的那一次，如果仍然不是管理员，说明系统拒绝了提权，
        // 此时绝不能再请求一次，否则会无限重启自己。
        if (!autostart && !noElevate && !elevatedTry && Config.RequestAdmin && !IsElevated())
        {
            if (TryElevate()) return;
        }

        bool created;
        using (var mutex = new System.Threading.Mutex(true, MutexName, out created))
        {
            if (!created) return;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new Widget());
        }
    }

    public static bool IsElevated()
    {
        try
        {
            using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    static bool TryElevate()
    {
        try
        {
            ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath);
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            psi.Arguments = "--elevated";
            Process.Start(psi);
            return true;
        }
        catch { return false; }   // 用户取消了 UAC：以普通权限继续（没有 CPU 温度）
    }
}

// ---------------------------------------------------------------- 配置
static class Config
{
    const string Key = @"Software\TaskbarLite";

    public static int FontSize = 14;
    public static int Interval = 1000;
    public static int TempEvery = 2;
    public static int OffsetX = 0;
    public static bool ShowCpu = true;
    public static bool ShowGpu = true;
    public static bool ShowDown = true;
    public static bool ShowUp = true;
    public static bool ColorTemps = true;
    public static bool RequestAdmin = true;
    public static bool TwoColumn = true;
    public static bool Reserve = true;      // 在任务栏上给自己占一块位置，程序按钮不会压过来

    public static void Load()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key))
            {
                if (k == null) return;
                FontSize = Int(k, "FontSize", FontSize);
                Interval = Int(k, "Interval", Interval);
                TempEvery = Int(k, "TempEvery", TempEvery);
                OffsetX = Int(k, "OffsetX", OffsetX);
                ShowCpu = Bool(k, "ShowCpu", ShowCpu);
                ShowGpu = Bool(k, "ShowGpu", ShowGpu);
                ShowDown = Bool(k, "ShowDown", ShowDown);
                ShowUp = Bool(k, "ShowUp", ShowUp);
                ColorTemps = Bool(k, "ColorTemps", ColorTemps);
                RequestAdmin = Bool(k, "RequestAdmin", RequestAdmin);
                TwoColumn = Bool(k, "TwoColumn", TwoColumn);
                Reserve = Bool(k, "Reserve", Reserve);
            }
        }
        catch { }
        if (FontSize < 8) FontSize = 8;
        if (FontSize > 40) FontSize = 40;
        if (Interval < 200) Interval = 200;
        if (Interval > 10000) Interval = 10000;
        if (TempEvery < 1) TempEvery = 1;
        if (TempEvery > 30) TempEvery = 30;
    }

    public static void Save()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key))
            {
                k.SetValue("FontSize", FontSize, RegistryValueKind.DWord);
                k.SetValue("Interval", Interval, RegistryValueKind.DWord);
                k.SetValue("TempEvery", TempEvery, RegistryValueKind.DWord);
                k.SetValue("OffsetX", OffsetX, RegistryValueKind.DWord);
                k.SetValue("ShowCpu", ShowCpu ? 1 : 0, RegistryValueKind.DWord);
                k.SetValue("ShowGpu", ShowGpu ? 1 : 0, RegistryValueKind.DWord);
                k.SetValue("ShowDown", ShowDown ? 1 : 0, RegistryValueKind.DWord);
                k.SetValue("ShowUp", ShowUp ? 1 : 0, RegistryValueKind.DWord);
                k.SetValue("ColorTemps", ColorTemps ? 1 : 0, RegistryValueKind.DWord);
                k.SetValue("RequestAdmin", RequestAdmin ? 1 : 0, RegistryValueKind.DWord);
                k.SetValue("TwoColumn", TwoColumn ? 1 : 0, RegistryValueKind.DWord);
                k.SetValue("Reserve", Reserve ? 1 : 0, RegistryValueKind.DWord);
            }
        }
        catch { }
    }

    static int Int(RegistryKey k, string n, int d)
    {
        object v = k.GetValue(n);
        return v is int ? (int)v : d;
    }

    static bool Bool(RegistryKey k, string n, bool d)
    {
        object v = k.GetValue(n);
        return v is int ? (int)v != 0 : d;
    }
}

// ---------------------------------------------------------------- Win32
static class Native
{
    public const int WM_RBUTTONUP = 0x0205;
    public const int WM_RBUTTONDOWN = 0x0204;
    public const int WM_LBUTTONUP = 0x0202;
    public const int WM_LBUTTONDOWN = 0x0201;
    public const int WM_LBUTTONDBLCLK = 0x0203;
    public const int WM_MBUTTONDOWN = 0x0207;
    public const int WM_MBUTTONUP = 0x0208;
    public const int WM_MOUSEACTIVATE = 0x0021;
    public const int MA_NOACTIVATE = 3;

    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_TOPMOST = 0x00000008;
    public const int WS_EX_LAYERED = 0x00080000;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    public const int WS_POPUP = unchecked((int)0x80000000);

    public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    public static readonly IntPtr HWND_TOP = IntPtr.Zero;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_NOOWNERZORDER = 0x0200;
    public const uint GW_HWNDNEXT = 0x0002;
    public const uint GA_ROOT = 2;

    [DllImport("user32.dll")]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);

    // ---- 任务栏按钮的 MSAA 查询（拿按钮真实矩形，位置对齐用）----
    public const uint OBJID_CLIENT = 0xFFFFFFFC;
    public const int ROLE_PUSHBUTTON = 43;
    public static readonly Guid IID_IAccessible = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");

    [DllImport("oleacc.dll")]
    public static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint objId, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out object ppv);

    [DllImport("user32.dll")]
    public static extern IntPtr GetTopWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);

    // 任务栏（explorer）会把自己重新顶到最前面，所以必须能判断"我们现在在上面吗"
    public static bool IsAbove(IntPtr hWnd, IntPtr competitor)
    {
        IntPtr h = GetTopWindow(IntPtr.Zero);
        int guard = 0;
        while (h != IntPtr.Zero && guard++ < 600)
        {
            if (h == hWnd) return true;
            if (h == competitor) return false;
            h = GetWindow(h, GW_HWNDNEXT);
        }
        return false;
    }

    public const int ULW_ALPHA = 0x00000002;
    public const byte AC_SRC_OVER = 0x00;
    public const byte AC_SRC_ALPHA = 0x01;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct SIZE { public int CX, CY; }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct BLENDFUNCTION
    {
        public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public int bmiColors;
    }

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, IntPtr pid);

    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    public static extern bool AttachThreadInput(uint attach, uint attachTo, bool doAttach);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    public const int GWL_EXSTYLE = -20;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int GetWindowLong(IntPtr hWnd, int index);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int SetWindowLong(IntPtr hWnd, int index, int value);

    // ---- 弹出菜单 ----
    public const uint MF_STRING = 0x0000;
    public const uint MF_POPUP = 0x0010;
    public const uint MF_SEPARATOR = 0x0800;
    public const uint MF_CHECKED = 0x0008;
    public const uint MF_GRAYED = 0x0001;
    public const uint TPM_RIGHTBUTTON = 0x0002;
    public const uint TPM_RETURNCMD = 0x0100;
    public const uint TPM_NONOTIFY = 0x0080;
    public const uint WM_NULL = 0x0000;

    [DllImport("user32.dll")]
    public static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll")]
    public static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern bool AppendMenuW(IntPtr hMenu, uint flags, IntPtr id, string text);

    [DllImport("user32.dll")]
    public static extern int TrackPopupMenuEx(IntPtr hMenu, uint flags, int x, int y, IntPtr hWnd, IntPtr lptpm);

    public const uint MF_BYCOMMAND = 0x0000;
    public const uint MF_BYPOSITION = 0x0400;

    [DllImport("user32.dll")]
    public static extern int GetMenuItemCount(IntPtr hMenu);

    [DllImport("user32.dll")]
    public static extern uint GetMenuState(IntPtr hMenu, int id, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetMenuString(IntPtr hMenu, int id, System.Text.StringBuilder text, int max, uint flags);

    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);

    // 让本窗口临时可以获得前台权限（否则弹出的菜单收不到点击）
    public static void ForceForeground(IntPtr hWnd)
    {
        IntPtr fg = GetForegroundWindow();
        uint fgTid = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, IntPtr.Zero);
        uint myTid = GetCurrentThreadId();
        bool attached = false;
        try
        {
            if (fgTid != 0 && fgTid != myTid) attached = AttachThreadInput(myTid, fgTid, true);
            SetForegroundWindow(hWnd);
        }
        finally
        {
            if (attached) AttachThreadInput(myTid, fgTid, false);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr FindWindow(string cls, string win);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string win);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    public static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDc);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UpdateLayeredWindow(IntPtr hWnd, IntPtr srcDc, ref POINT dst, ref SIZE size,
        IntPtr src, ref POINT srcPt, int colorKey, ref BLENDFUNCTION blend, int flags);

    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateCompatibleDC(IntPtr hDc);

    [DllImport("gdi32.dll")]
    public static extern bool DeleteDC(IntPtr hDc);

    [DllImport("gdi32.dll")]
    public static extern IntPtr SelectObject(IntPtr hDc, IntPtr obj);

    [DllImport("gdi32.dll")]
    public static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    public static extern IntPtr CreateDIBSection(IntPtr hDc, ref BITMAPINFO bmi, uint usage,
        out IntPtr bits, IntPtr section, uint offset);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr CreateFileW(string name, uint access, uint share,
        IntPtr sa, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool DeviceIoControl(IntPtr hDevice, uint code,
        byte[] inBuf, int inSize, byte[] outBuf, int outSize, out uint returned, IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr h);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr LoadLibraryW(string path);

    // ---- 网卡统计 ----
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MIB_IFROW
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256, ArraySubType = UnmanagedType.U2)]
        public ushort[] wszName;
        public uint dwIndex, dwType, dwMtu, dwSpeed, dwPhysAddrLen;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
        public byte[] bPhysAddr;
        public uint dwAdminStatus, dwOperStatus, dwLastChange;
        public uint dwInOctets, dwInUcastPkts, dwInNUcastPkts, dwInDiscards, dwInErrors, dwInUnknownProtos;
        public uint dwOutOctets, dwOutUcastPkts, dwOutNUcastPkts, dwOutDiscards, dwOutErrors, dwOutQLen;
        public uint dwDescrLen;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public byte[] bDescr;
    }

    [DllImport("iphlpapi.dll")]
    public static extern uint GetIfTable(IntPtr table, ref uint size, bool order);

    // ---- NVML (NVIDIA 显卡) ----
    [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")] public static extern int nvmlInit();
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetCount_v2")] public static extern int nvmlCount(out uint n);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByIndex_v2")] public static extern int nvmlHandle(uint i, out IntPtr d);
    [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetTemperature")] public static extern int nvmlTemp(IntPtr d, int sensor, out uint t);
}

// ---------------------------------------------------------------- 主题配色
static class Theme
{
    public static bool Dark = true;
    static long lastCheck = long.MinValue / 2;

    public static Color Label { get { return Dark ? Color.FromArgb(0xA9, 0xB4, 0xC2) : Color.FromArgb(0x5C, 0x66, 0x72); } }
    public static Color Value { get { return Dark ? Color.FromArgb(0xF2, 0xF5, 0xF9) : Color.FromArgb(0x14, 0x18, 0x1E); } }
    public static Color Warn { get { return Dark ? Color.FromArgb(0xFF, 0xB4, 0x4D) : Color.FromArgb(0xB2, 0x5A, 0x00); } }
    public static Color Hot { get { return Dark ? Color.FromArgb(0xFF, 0x6B, 0x6B) : Color.FromArgb(0xC6, 0x28, 0x28); } }
    public static Color Down { get { return Dark ? Color.FromArgb(0x82, 0xDE, 0xAB) : Color.FromArgb(0x00, 0x73, 0x3F); } }
    public static Color Up { get { return Dark ? Color.FromArgb(0x8C, 0xBB, 0xFF) : Color.FromArgb(0x0B, 0x57, 0xD0); } }

    public static void Refresh(bool force)
    {
        long now = Environment.TickCount;
        if (!force && now - lastCheck < 5000) return;
        lastCheck = now;
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                if (k == null) return;
                object light = k.GetValue("SystemUsesLightTheme");
                Dark = !(light is int && (int)light != 0);

                object accent = k.GetValue("ColorPrevalence");
                if (accent is int && (int)accent != 0)
                {
                    using (RegistryKey d = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\DWM"))
                    {
                        object ac = d == null ? null : d.GetValue("AccentColor");
                        if (ac is int)
                        {
                            int v = (int)ac;                       // 0xAABBGGRR
                            int b = (v >> 16) & 0xFF, g = (v >> 8) & 0xFF, r = v & 0xFF;
                            double lum = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0;
                            Dark = lum < 0.55;
                        }
                    }
                }
            }
        }
        catch { }
    }
}

// ---------------------------------------------------------------- 网速
class NetMeter
{
    IntPtr buf = IntPtr.Zero;
    uint bufSize;
    int rowSize;
    readonly Stopwatch clock = Stopwatch.StartNew();
    double lastMs;
    ulong lastIn, lastOut;
    bool primed;

    public double DownBps, UpBps;
    public string AdapterName = "";
    public uint AdapterIndex;

    public void Close()
    {
        if (buf != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(buf);
            buf = IntPtr.Zero;
            bufSize = 0;
        }
    }

    public void Poll()
    {
        if (rowSize == 0) rowSize = Marshal.SizeOf(typeof(Native.MIB_IFROW));
        if (buf == IntPtr.Zero)
        {
            uint need = 0;
            Native.GetIfTable(IntPtr.Zero, ref need, false);
            if (need == 0) need = 65536;
            buf = Marshal.AllocHGlobal((int)need);
            bufSize = need;
        }

        uint rc = Native.GetIfTable(buf, ref bufSize, false);
        if (rc == 122)                                    // ERROR_INSUFFICIENT_BUFFER
        {
            Marshal.FreeHGlobal(buf);
            buf = Marshal.AllocHGlobal((int)bufSize);
            return;
        }
        if (rc != 0)
        {
            DownBps = 0;
            UpBps = 0;
            return;
        }

        int count = Marshal.ReadInt32(buf);
        long pos = 4;
        Native.MIB_IFROW best = new Native.MIB_IFROW();
        uint bestSpeed = 0;
        bool found = false;

        for (int i = 0; i < count; i++, pos += rowSize)
        {
            Native.MIB_IFROW r = (Native.MIB_IFROW)Marshal.PtrToStructure(
                (IntPtr)((long)buf + pos), typeof(Native.MIB_IFROW));
            if (r.dwOperStatus < 4) continue;              // 必须已连通
            if (r.dwType == 24 || r.dwType == 131) continue;   // 排除 loopback / tunnel
            if (r.dwSpeed == 0) continue;
            if (r.dwSpeed > bestSpeed)
            {
                best = r;
                bestSpeed = r.dwSpeed;
                found = true;
            }
        }

        if (!found)
        {
            DownBps = 0;
            UpBps = 0;
            return;
        }

        double now = clock.Elapsed.TotalMilliseconds;
        if (!primed || best.dwIndex != AdapterIndex)
        {
            primed = true;
            lastMs = now;
            lastIn = best.dwInOctets;
            lastOut = best.dwOutOctets;
            AdapterIndex = best.dwIndex;
            AdapterName = A(best.bDescr);
            if (AdapterName.Length == 0) AdapterName = U(best.wszName);
            DownBps = 0;
            UpBps = 0;
            return;
        }

        double dt = (now - lastMs) / 1000.0;
        if (dt < 0.05) return;

        // 32 位计数器在 1 秒内不可能绕两圈，取差值天然正确
        ulong dIn = unchecked((uint)(best.dwInOctets - lastIn));
        ulong dOut = unchecked((uint)(best.dwOutOctets - lastOut));
        lastIn = best.dwInOctets;
        lastOut = best.dwOutOctets;
        lastMs = now;

        DownBps = dIn / dt;
        UpBps = dOut / dt;
    }

    static string U(ushort[] a)
    {
        if (a == null) return "";
        int n = 0;
        while (n < a.Length && a[n] != 0) n++;
        char[] c = new char[n];
        for (int i = 0; i < n; i++) c[i] = (char)a[i];
        return new string(c);
    }

    static string A(byte[] a)
    {
        if (a == null) return "";
        int n = a.Length;
        while (n > 0 && a[n - 1] == 0) n--;
        if (n <= 0) return "";
        return System.Text.Encoding.Default.GetString(a, 0, n).Trim();
    }
}

// ---------------------------------------------------------------- 开机启动
static class Autostart
{
    const string TaskName = "TaskbarLite";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    // 查询一次要起一个 schtasks 进程，右键菜单里别每次都查，缓存几秒
    static bool? cachedOn;
    static int cachedAt;

    public static bool IsEnabled()
    {
        if (cachedOn.HasValue && unchecked(Environment.TickCount - cachedAt) < 5000)
            return cachedOn.Value;
        bool v = Query();
        cachedOn = v;
        cachedAt = Environment.TickCount;
        return v;
    }

    static void Invalidate()
    {
        cachedOn = null;
    }

    static bool Query()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
            {
                if (k != null && k.GetValue(TaskName) != null) return true;
            }
        }
        catch { }

        try
        {
            using (Process p = Process.Start(Hidden("schtasks.exe", "/query /tn " + TaskName)))
            {
                p.WaitForExit(6000);
                return p.ExitCode == 0;
            }
        }
        catch { return false; }
    }

    // 返回 null 表示成功，否则返回提示信息
    public static string Enable()
    {
        string exe = Application.ExecutablePath;

        if (Program.IsElevated())
        {
            // 最高权限 + 登录触发 => 开机自启不弹 UAC，也能读 CPU 温度
            string args = "/create /tn " + TaskName + " /tr \"\\\"" + exe
                        + "\\\" --autostart\" /sc onlogon /rl highest /f";
            try
            {
                using (Process p = Process.Start(Hidden("schtasks.exe", args)))
                {
                    p.WaitForExit(8000);
                    if (p.ExitCode == 0)
                    {
                        RemoveRun();
                        Invalidate();
                        return null;
                    }
                }
            }
            catch { }
        }

        // 退路：普通权限开机启动（读不到 CPU 温度）
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                k.SetValue(TaskName, "\"" + exe + "\" --autostart", RegistryValueKind.String);
            Invalidate();
            return "已设为普通权限开机启动，但读取不到 CPU 温度。\n\n若要温度数据，请右键选择\"以管理员身份重启\"后再开启。";
        }
        catch (Exception ex) { return "设置开机启动失败: " + ex.Message; }
    }

    public static void Disable()
    {
        try
        {
            using (Process p = Process.Start(Hidden("schtasks.exe", "/delete /tn " + TaskName + " /f")))
                p.WaitForExit(6000);
        }
        catch { }
        RemoveRun();
        Invalidate();
    }

    static void RemoveRun()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true))
            {
                if (k != null) k.DeleteValue(TaskName, false);
            }
        }
        catch { }
    }

    static ProcessStartInfo Hidden(string file, string args)
    {
        ProcessStartInfo psi = new ProcessStartInfo(file, args);
        psi.CreateNoWindow = true;
        psi.UseShellExecute = false;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        return psi;
    }
}

// ---------------------------------------------------------------- 主窗口
class Widget : Form
{
    // 单元格：标签 + 数值（数值右对齐在固定槽宽内，避免数字变化时跳动）
    class Cell
    {
        public string Label = "";
        public string Value = "";
        public Color LabelColor = Color.White;
        public Color ValueColor = Color.White;
        public string Canonical = "100\u00B0C";
        public float LabelW, ValueW, Slot;
    }

    // 列：一列可含多行（两列布局时，温度一列两行、网速一列两行）
    class Column
    {
        public readonly List<Cell> Cells = new List<Cell>();
        public float LabelW, Slot, Width;
    }

    readonly List<Column> columns = new List<Column>();

    Sensors sensors;
    NetMeter net;
    System.Windows.Forms.Timer timer;
    System.Windows.Forms.Timer zTimer;
    System.Windows.Forms.Timer spaceTimer;
    Font font;
    Bitmap scratch;

    // 任务栏"占位"：把任务按钮列表（MSTaskListWClass）的右边界收到读数左边，
    // 空出来的地方就只属于读数，任务栏占满时程序按钮也不会排过来。
    IntPtr listHwnd;
    int savedListW;     // 收窄之前的宽度
    int spaceW;         // 我们实际设进去的宽度（对齐按钮边界后的）
    int spaceWant;      // 按读数位置算出来的目标宽度（对齐前）
    bool spaceSet;      // 现在是不是我们占着位

    float textScale = 1f;
    int lastDpi;
    int lastTbHeight;
    float padX = 6f, gap = 9f, rowGap = 0f;
    int curW, curH, posX, posY;
    string lastKey = "";
    bool firstDraw = true;
    bool menuOpen;
    int tick;

    public Widget()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.Black;
        Text = "TaskbarLite";
        SetStyle(ControlStyles.Opaque, true);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.Style |= Native.WS_POPUP;
            cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST
                        | Native.WS_EX_NOACTIVATE | Native.WS_EX_LAYERED;
            return cp;
        }
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        Theme.Refresh(true);
        CheckDpi();
        RebuildFont();

        sensors = new Sensors();
        try { sensors.Open(); sensors.Assign(); } catch { }

        net = new NetMeter();
        try { net.Poll(); } catch { }

        timer = new System.Windows.Forms.Timer();
        timer.Interval = Config.Interval;
        timer.Tick += delegate { OnTick(); };
        timer.Start();

        // 独立的小定时器只做 z 序维护：点击任务栏任何地方，explorer 都会把自己顶上来，
        // 200ms 内把读数重新置顶，肉眼基本看不到被盖住的瞬间。
        zTimer = new System.Windows.Forms.Timer();
        zTimer.Interval = 200;
        zTimer.Tick += delegate { if (!menuOpen) EnsureZOrder(); };
        zTimer.Start();

        // explorer 每次重排任务栏（新开/关闭程序、点任务栏）都会把任务按钮列表的宽度改回去，
        // 这里轻量核对一次：宽度被改回去了就再收窄。100ms 足够快，肉眼看不到按钮闪进来。
        spaceTimer = new System.Windows.Forms.Timer();
        spaceTimer.Interval = 100;
        spaceTimer.Tick += delegate { if (!menuOpen) KeepSpace(); };
        spaceTimer.Start();

        try { SystemEvents.DisplaySettingsChanged += delegate { firstDraw = true; Relayout(); }; } catch { }
        try { SystemEvents.UserPreferenceChanged += delegate { Theme.Refresh(true); firstDraw = true; }; } catch { }

        OnTick();
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e) { }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_MOUSEACTIVATE)
        {
            m.Result = (IntPtr)Native.MA_NOACTIVATE;   // 永不抢焦点
            return;
        }
        if (m.Msg == Native.WM_RBUTTONUP)
        {
            ShowMenu();                                // 只有右键弹菜单
            m.Result = IntPtr.Zero;
            return;
        }
        if (m.Msg == Native.WM_LBUTTONDOWN || m.Msg == Native.WM_LBUTTONUP
            || m.Msg == Native.WM_LBUTTONDBLCLK || m.Msg == Native.WM_RBUTTONDOWN
            || m.Msg == Native.WM_MBUTTONDOWN || m.Msg == Native.WM_MBUTTONUP)
        {
            m.Result = IntPtr.Zero;                    // 左键/中键：什么也不做
            return;
        }
        base.WndProc(ref m);
    }

    // 菜单打开期间停掉定时器（避免刷新时移动窗口/改 z 序把菜单顶掉），
    // 并且弹菜单前临时允许前台，否则模态菜单收不到点击。
    void ShowMenu()
    {
        if (menuOpen) return;
        menuOpen = true;
        IntPtr hMenu = IntPtr.Zero;
        IntPtr prevFg = IntPtr.Zero;
        bool allowActivate = false;
        try
        {
            CheckDpi();
            hMenu = BuildNativeMenu();

            prevFg = Native.GetForegroundWindow();
            allowActivate = true;
            Native.SetWindowLong(Handle, Native.GWL_EXSTYLE,
                Native.GetWindowLong(Handle, Native.GWL_EXSTYLE) & ~Native.WS_EX_NOACTIVATE);
            Native.ForceForeground(Handle);

            Point p = Cursor.Position;
            int cmd = Native.TrackPopupMenuEx(hMenu,
                Native.TPM_RETURNCMD | Native.TPM_RIGHTBUTTON | Native.TPM_NONOTIFY,
                p.X, p.Y, Handle, IntPtr.Zero);
            Native.PostMessage(Handle, Native.WM_NULL, IntPtr.Zero, IntPtr.Zero);

            if (cmd > 0) ExecuteCommand(cmd);
        }
        catch { }
        finally
        {
            if (hMenu != IntPtr.Zero) Native.DestroyMenu(hMenu);
            if (allowActivate)
            {
                Native.SetWindowLong(Handle, Native.GWL_EXSTYLE,
                    Native.GetWindowLong(Handle, Native.GWL_EXSTYLE) | Native.WS_EX_NOACTIVATE);
            }
            if (prevFg != IntPtr.Zero) Native.SetForegroundWindow(prevFg);
            menuOpen = false;
            firstDraw = true;
            AssertTop();
            Draw(true);
        }
    }

    void OnTick()
    {
        if (menuOpen) return;
        try
        {
            int every = Config.TempEvery < 1 ? 1 : Config.TempEvery;
            if (tick++ % every == 0)
            {
                try { sensors.Poll(); } catch { }
            }
            try { net.Poll(); } catch { }
            Draw(false);
        }
        catch { }
    }

    // -------- 尺寸 / 定位 --------
    int S(int logical)
    {
        return (int)Math.Round(logical * textScale);
    }

    void RebuildFont()
    {
        float px = EffectiveFontPx();
        if (font != null) font.Dispose();
        font = new Font("Segoe UI", px, FontStyle.Regular, GraphicsUnit.Pixel);
        padX = S(7);
        gap = S(11);
        rowGap = S(2);
    }

    // 两列布局要保证两行字装得进任务栏高度（Win10 100% 缩放下任务栏只有 40px，
    // 开了"小任务栏按钮"更是只有 30px），所以按任务栏高度自动降字号，最低 9px。
    float EffectiveFontPx()
    {
        float px = Math.Max(8, Config.FontSize) * textScale;
        if (!Config.TwoColumn) return px;
        int tbH = TaskbarHeight();
        if (tbH <= 8) return px;
        float maxPx = (tbH - S(4)) / 2.7f;
        if (maxPx < 9f) maxPx = 9f;
        return Math.Min(px, maxPx);
    }

    void CheckDpi()
    {
        IntPtr tb = FindTaskbar();
        uint dpi = 0;
        if (tb != IntPtr.Zero)
        {
            try { dpi = Native.GetDpiForWindow(tb); }   // Win10 1607 之前没有这个 API
            catch { dpi = 0; }
        }
        if (dpi == 0) dpi = 96;
        if ((int)dpi != lastDpi)
        {
            lastDpi = (int)dpi;
            textScale = dpi / 96f;
            RebuildFont();
            firstDraw = true;
        }

        // 任务栏高度变化（换 DPI、开小任务栏按钮）时按新高度重算字号
        int tbH = TaskbarHeight();
        if (tbH != lastTbHeight)
        {
            lastTbHeight = tbH;
            RebuildFont();
            firstDraw = true;
        }
    }

    static IntPtr FindTaskbar()
    {
        return Native.FindWindow("Shell_TrayWnd", "");
    }

    // 计算窗口位置；false = 任务栏不可用（此时应隐藏）
    bool PositionWindow(int w, int h)
    {
        IntPtr tb = FindTaskbar();
        if (tb == IntPtr.Zero) return false;

        Native.RECT r;
        if (!Native.GetWindowRect(tb, out r)) return false;

        int tw = r.Right - r.Left, th = r.Bottom - r.Top;
        if (tw < th) return false;                        // 竖排任务栏不支持

        Screen sc = Screen.FromHandle(tb);
        Rectangle sb = sc.Bounds;

        // 自动隐藏且当前收起：任务栏被推到屏幕外任一方向
        if (r.Bottom <= sb.Top + 2 || r.Top >= sb.Bottom - 2
            || r.Right <= sb.Left + 2 || r.Left >= sb.Right - 2) return false;

        int x = r.Right - S(6);
        IntPtr tray = Native.FindWindowEx(tb, IntPtr.Zero, "TrayNotifyWnd", null);
        if (tray != IntPtr.Zero)
        {
            Native.RECT tr;
            if (Native.GetWindowRect(tray, out tr) && tr.Left > r.Left) x = tr.Left - S(3);
        }

        x = x - w - S(Config.OffsetX);
        if (x < r.Left + S(2)) x = r.Left + S(2);

        // 默认贴任务栏下沿；内容比任务栏高（字号大）时向内长，别出屏
        int y = r.Bottom - h;
        if (y + h > sb.Bottom) y = sb.Bottom - h;
        if (y < sb.Top) y = sb.Top;

        posX = x;
        posY = y;

        if (Bounds.X != x || Bounds.Y != y || Width != w || Height != h)
            Bounds = new Rectangle(x, y, w, h);

        // 顺手把任务栏上这块位置占下来（任务栏占满时按钮不要排到读数上）
        ApplySpace(x, Config.Reserve);

        return true;
    }

    // -------- 任务栏占位 --------
    // 读数窗口本身是覆盖层，不占任务栏布局：任务栏按钮会一路排到它后面，任务栏占满时
    // 按钮就压在读数文字上。真正的"占位"只能是让任务栏自己少用一块宽度。
    // 这里把任务栏内部的"任务按钮列表"（MSTaskListWClass）收窄到读数窗口左边界，
    // explorer 于是只在这个宽度里排按钮，右边那块就空出来了。
    // 只对别人的窗口做 SetWindowPos（公开的消息），不去动 rebar band，也不注入 explorer，
    // 所以不会把 explorer 搞崩。
    static IntPtr FindChild(IntPtr parent, string cls, int depth)
    {
        if (depth < 0 || parent == IntPtr.Zero) return IntPtr.Zero;
        IntPtr hit = Native.FindWindowEx(parent, IntPtr.Zero, cls, null);
        if (hit != IntPtr.Zero) return hit;
        IntPtr child = IntPtr.Zero;
        int guard = 0;
        while ((child = Native.FindWindowEx(parent, child, null, null)) != IntPtr.Zero && guard++ < 64)
        {
            hit = FindChild(child, cls, depth - 1);
            if (hit != IntPtr.Zero) return hit;
        }
        return IntPtr.Zero;
    }

    // 任务按钮列表窗口；explorer 重启（句柄失效）后自动重新找
    IntPtr TaskListWindow()
    {
        if (listHwnd != IntPtr.Zero && Native.IsWindow(listHwnd)
            && Native.GetAncestor(listHwnd, Native.GA_ROOT) == FindTaskbar())
            return listHwnd;

        listHwnd = IntPtr.Zero;
        IntPtr tb = FindTaskbar();
        if (tb != IntPtr.Zero) listHwnd = FindChild(tb, "MSTaskListWClass", 6);
        return listHwnd;
    }

    // 只挪任务按钮列表的宽度：不动它的位置 / z 序，也不激活它
    bool SetListWidth(IntPtr list, int w, int h)
    {
        return Native.SetWindowPos(list, IntPtr.Zero, 0, 0, w, h,
            Native.SWP_NOMOVE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    // 任务按钮的真实矩形（MSAA 取得，屏幕坐标）。
    // 为什么需要：explorer 从左边一个个排按钮，超出任务按钮区的部分直接被裁掉。
    // 如果我们的边界正好切在某个按钮中间，读数左边就会留一条按钮残边
    // （看着还是"程序钻到读数下面"）。所以要按真实按钮位置把边界对齐。
    // 全程 try/catch：MSAA 是跨进程 COM，任何一步失败都退回"不对齐"，不能让读数消失。
    static List<int[]> TaskButtonRects(IntPtr list)
    {
        List<int[]> rects = new List<int[]>();
        try
        {
            object obj;
            Guid iid = Native.IID_IAccessible;
            if (Native.AccessibleObjectFromWindow(list, Native.OBJID_CLIENT,
                    ref iid, out obj) != 0 || obj == null) return rects;
            Accessibility.IAccessible acc = obj as Accessibility.IAccessible;
            if (acc == null) return rects;

            int n = acc.accChildCount;
            for (int i = 1; i <= n; i++)
            {
                object role = null;
                try { role = acc.get_accRole(i); } catch { continue; }
                if (role == null || Convert.ToInt32(role) != Native.ROLE_PUSHBUTTON) continue;
                int x, y, w, h;
                try { acc.accLocation(out x, out y, out w, out h, i); } catch { continue; }
                if (w <= 0 || h <= 0) continue;
                rects.Add(new int[] { x, w });
            }
        }
        catch { }
        return rects;
    }

    // 边界正好切掉某个按钮、只在边上留一条残影时，返回那个按钮的左边界（没有则 -1）
    static int CutButtonLeft(IntPtr list, int listLeft, int width)
    {
        if (width <= 0) return -1;
        int target = listLeft + width;
        List<int[]> rects = TaskButtonRects(list);
        for (int i = 0; i < rects.Count; i++)
        {
            int left = rects[i][0], right = left + rects[i][1];
            int visible = target - left;      // 这个按钮露在边界左边的部分
            int hidden = right - target;      // 被切掉的部分
            // hidden 只有 1~3px 的是相邻按钮矩形的取整误差（不是真的切到了）；
            // visible 为 0 说明边界正好落在按钮左边界上，已经对齐
            if (hidden >= 4 && visible >= 1) return left;
        }
        return -1;
    }

    // 收窄到 want，再按"设完之后 explorer 实际排出来的按钮"把边界对齐；
    // 按钮可能因为宽度变了重新排一次，所以最多修 3 遍
    bool ApplySnapped(IntPtr list, int listLeft, int want, int h, int minW, int maxW)
    {
        int w = want;
        if (w < minW) w = minW;
        if (w > maxW) w = maxW;
        if (!SetListWidth(list, w, h)) return false;

        for (int pass = 0; pass < 3; pass++)
        {
            Native.RECT nr;
            if (!Native.GetWindowRect(list, out nr)) return true;
            int now = nr.Right - nr.Left;
            int cut = CutButtonLeft(list, listLeft, now);
            if (cut < 0) return true;                       // 边界上没有半个按钮了
            int snapped = cut - listLeft;
            if (snapped < minW) snapped = minW;
            if (snapped >= now) return true;                // 不让再变窄了
            if (!SetListWidth(list, snapped, h)) return true;
        }
        return true;
    }

    // reserve=true: 把列表右边界收到 widgetLeft（读数窗口左边界）左边，空出读数这块位置。
    //               只有列表真的伸到读数下面时才动它（Win11 居中任务栏、按钮很少时列表本来就窄，
    //               这时不动，免得把居中的按钮挤歪）。
    // reserve=false: 还原成收窄之前的宽度。
    // 外面包一层 try/catch：占位是附带功能，出任何意外都不能影响读数显示。
    void ApplySpace(int widgetLeft, bool reserve)
    {
        try { ApplySpaceCore(widgetLeft, reserve); }
        catch { }
    }

    void ApplySpaceCore(int widgetLeft, bool reserve)
    {
        IntPtr list = TaskListWindow();
        if (list == IntPtr.Zero) return;

        Native.RECT lr;
        if (!Native.GetWindowRect(list, out lr)) return;
        int curW = lr.Right - lr.Left, h = lr.Bottom - lr.Top;
        if (curW <= 0 || h <= 0) return;

        // explorer 又自己排过一次（新开 / 关闭程序后会把宽度改回去）：以它这次给的宽度为准
        if (spaceSet && curW != spaceW)
        {
            savedListW = curW;
            spaceSet = false;
        }

        if (!reserve)                                   // 还回去
        {
            if (!spaceSet || savedListW <= 0) return;
            if (SetListWidth(list, savedListW, h))
            {
                spaceSet = false;
                spaceW = 0;
                spaceWant = 0;
                savedListW = 0;
            }
            return;
        }

        int want = widgetLeft - S(2) - lr.Left;
        if (spaceSet && curW == spaceW && want == spaceWant) return;   // 已经是最优状态，别重复折腾

        int fullW;
        if (spaceSet)
        {
            fullW = Math.Max(savedListW, curW);         // 占位时以 explorer 原本给的宽度为上限
        }
        else
        {
            if (want >= curW) return;                   // 列表本来就没伸过来：不动
            savedListW = curW;                          // 记下原始宽度
            fullW = curW;
        }

        int minW = fullW / 3;                           // 至少给程序按钮留 1/3 宽度
        if (minW < S(140)) minW = S(140);

        if (ApplySnapped(list, lr.Left, want, h, minW, fullW))
        {
            spaceSet = true;
            spaceWant = want;
            Native.RECT nr;
            spaceW = Native.GetWindowRect(list, out nr) ? nr.Right - nr.Left : want;
        }
    }

    // 定时核对：explorer 重排后把宽度改回去时，再收窄一次
    void KeepSpace()
    {
        if (sensors == null || !Visible) return;
        ApplySpace(posX, Config.Reserve);
    }

    void Relayout()
    {
        if (sensors == null) return;
        firstDraw = true;
        Draw(true);
        AssertTop();
    }

    // 任务栏每被点击/激活一次，explorer 都会把自己重新顶到最上面，把我们的覆盖层盖住。
    // 所以每次刷新都廉价地检查一次 z 序，只有被盖住时才重新置顶（避免无谓抢 z 序）。
    void EnsureZOrder()
    {
        IntPtr tb = FindTaskbar();
        if (tb == IntPtr.Zero || !IsHandleCreated) return;
        if (!Native.IsAbove(Handle, tb)) AssertTop();
    }

    void AssertTop()
    {
        if (!IsHandleCreated) return;
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    int TaskbarHeight()
    {
        IntPtr tb = FindTaskbar();
        if (tb != IntPtr.Zero)
        {
            Native.RECT r;
            if (Native.GetWindowRect(tb, out r))
            {
                int h = r.Bottom - r.Top;
                if (h > 8 && h < 200) return h;
            }
        }
        return Math.Max(1, S(40));
    }

    // -------- 数值格式 --------
    static string FmtTemp(double? c)
    {
        if (!c.HasValue) return "--";
        int v = (int)Math.Round(c.Value);
        if (v <= 0 || v > 125) return "--";
        return v.ToString() + "\u00B0C";
    }

    static string FmtSpeed(double bps)
    {
        if (bps < 0 || double.IsNaN(bps)) bps = 0;
        if (bps < 1000) return ((long)bps).ToString() + "B/s";
        if (bps < 1024.0 * 1024) return Math.Round(bps / 1024.0).ToString("0") + "K/s";
        if (bps < 1024.0 * 1024 * 1024) return (bps / (1024.0 * 1024)).ToString("0.0") + "M/s";
        return (bps / (1024.0 * 1024 * 1024)).ToString("0.00") + "G/s";
    }

    Color TempColor(double? c)
    {
        if (!Config.ColorTemps || !c.HasValue) return Theme.Value;
        if (c.Value >= 98) return Theme.Hot;
        if (c.Value >= 90) return Theme.Warn;
        return Theme.Value;
    }

    Cell TempCell(string label, double? v)
    {
        Cell c = new Cell();
        c.Label = label;
        c.LabelColor = Theme.Label;
        c.Value = FmtTemp(v);
        c.ValueColor = TempColor(v);
        c.Canonical = "100\u00B0C";
        return c;
    }

    Cell NetCell(string arrow, double bps, Color color)
    {
        Cell c = new Cell();
        c.Label = arrow;
        c.LabelColor = color;
        c.Value = FmtSpeed(bps);
        c.ValueColor = color;
        c.Canonical = "999K/s";
        return c;
    }

    // 两列：CPU/GPU 上下排一列，下行/上行网速上下排一列。
    // 单行模式：每个单元格各自成一列。
    void BuildColumns()
    {
        columns.Clear();

        Column temps = new Column();
        if (Config.ShowCpu) temps.Cells.Add(TempCell("CPU ", sensors.CpuTemp));
        if (Config.ShowGpu) temps.Cells.Add(TempCell("GPU ", sensors.GpuTemp));

        Column nets = new Column();
        if (Config.ShowDown) nets.Cells.Add(NetCell("\u2193", net.DownBps, Theme.Down));
        if (Config.ShowUp) nets.Cells.Add(NetCell("\u2191", net.UpBps, Theme.Up));

        if (Config.TwoColumn)
        {
            if (temps.Cells.Count > 0) columns.Add(temps);
            if (nets.Cells.Count > 0) columns.Add(nets);
        }
        else
        {
            foreach (Cell c in temps.Cells)
            {
                Column col = new Column();
                col.Cells.Add(c);
                columns.Add(col);
            }
            foreach (Cell c in nets.Cells)
            {
                Column col = new Column();
                col.Cells.Add(c);
                columns.Add(col);
            }
        }

        // 全部显示项都关掉时留一个占位符，否则窗口消失就再也右键不到了
        if (columns.Count == 0)
        {
            Column ph = new Column();
            Cell c = new Cell();
            c.Label = "";
            c.Value = "\u22EF";
            c.LabelColor = Theme.Label;
            c.ValueColor = Theme.Label;
            c.Canonical = "\u22EF";
            ph.Cells.Add(c);
            columns.Add(ph);
        }
    }

    int RowCount()
    {
        int rows = 0;
        foreach (Column col in columns)
            if (col.Cells.Count > rows) rows = col.Cells.Count;
        return rows;
    }


    Bitmap Scratch
    {
        get
        {
            if (scratch == null) scratch = new Bitmap(8, 8, PixelFormat.Format32bppArgb);
            return scratch;
        }
    }

    static StringFormat TypoFormat()
    {
        StringFormat fmt = (StringFormat)StringFormat.GenericTypographic.Clone();
        fmt.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip
                         | StringFormatFlags.MeasureTrailingSpaces;
        fmt.Trimming = StringTrimming.None;
        fmt.LineAlignment = StringAlignment.Near;
        fmt.Alignment = StringAlignment.Near;
        return fmt;
    }

    void Draw(bool force)
    {
        if (IsDisposed || Disposing || !IsHandleCreated) return;
        Theme.Refresh(false);
        CheckDpi();
        BuildColumns();
        if (!Visible) force = true;
        if (columns.Count == 0)
        {
            Hide();
            return;
        }

        string key = Key();
        if (!force && !firstDraw && key == lastKey) return;

        using (Graphics g = Graphics.FromImage(Scratch))
        using (StringFormat fmt = TypoFormat())
        {
            int w, h;
            MeasureContent(g, fmt, out w, out h);

            if (!PositionWindow(w, h))
            {
                ApplySpace(0, false);      // 任务栏不可用（自动隐藏 / 竖排）：把宽度还回去
                Hide();
                return;
            }
            if (!Visible) Visible = true;
            curW = w;
            curH = h;
            lastKey = key;

            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (Graphics bg = Graphics.FromImage(bmp))
                {
                    RenderContent(bg, w, h, fmt);
                }
                Present(bmp, posX, posY);
            }
        }
        firstDraw = false;
    }

    string Key()
    {
        string key = (Config.TwoColumn ? "2|" : "1|");
        foreach (Column col in columns)
        {
            foreach (Cell c in col.Cells)
            {
                key += c.Label + "\u0001" + c.Value + "\u0001"
                     + c.ValueColor.ToArgb().ToString() + "\u0001"
                     + c.LabelColor.ToArgb().ToString() + "\u0002";
            }
            key += "\u0003";
        }
        key += ((int)(textScale * 100)).ToString() + "|" + Config.FontSize + "|" + Config.OffsetX;
        return key;
    }

    // 计算列宽与窗口尺寸；h 为窗口高度（>= 任务栏高度）
    void MeasureContent(Graphics g, StringFormat fmt, out int w, out int h)
    {
        float lineH = font.GetHeight(g);
        double total = padX * 2;
        for (int ci = 0; ci < columns.Count; ci++)
        {
            Column col = columns[ci];
            col.LabelW = 0f;
            col.Slot = 0f;
            foreach (Cell c in col.Cells)
            {
                c.LabelW = g.MeasureString(c.Label, font, 1000, fmt).Width;
                c.ValueW = g.MeasureString(c.Value, font, 1000, fmt).Width;
                c.Slot = g.MeasureString(c.Canonical, font, 1000, fmt).Width;
                if (c.ValueW > c.Slot) c.Slot = c.ValueW;
                if (c.LabelW > col.LabelW) col.LabelW = c.LabelW;
                if (c.Slot > col.Slot) col.Slot = c.Slot;
            }
            col.Width = col.LabelW + col.Slot;
            total += col.Width;
            if (ci > 0) total += gap;
        }

        int rows = Math.Max(1, RowCount());
        float contentH = rows * lineH + (rows - 1) * rowGap;
        h = Math.Max(TaskbarHeight(), (int)Math.Ceiling(contentH) + S(2));
        w = Math.Max(1, (int)Math.Ceiling(total));
    }

    void RenderContent(Graphics bg, int w, int h, StringFormat fmt)
    {
        bg.SmoothingMode = SmoothingMode.None;
        bg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        bg.CompositingMode = CompositingMode.SourceOver;
        // 背景用 alpha=1（不是 0）：分层窗口对 alpha=0 的像素是"鼠标穿透"的，
        // 用 1 既能保证整块矩形都能接右键，视觉上又完全看不出来（0.4% 黑）。
        bg.Clear(Color.FromArgb(1, 0, 0, 0));

        float lineH = font.GetHeight(bg);
        int rows = Math.Max(1, RowCount());
        float blockH = rows * lineH + (rows - 1) * rowGap;
        float y0 = (h - blockH) / 2f;
        float x = padX;

        for (int ci = 0; ci < columns.Count; ci++)
        {
            Column col = columns[ci];
            for (int ri = 0; ri < col.Cells.Count; ri++)
            {
                Cell c = col.Cells[ri];
                float y = y0 + ri * (lineH + rowGap);
                using (SolidBrush lb = new SolidBrush(c.LabelColor))
                    bg.DrawString(c.Label, font, lb, new PointF(x, y), fmt);
                float vx = x + col.Width - c.ValueW;      // 数值右对齐到列右边界
                using (SolidBrush vb = new SolidBrush(c.ValueColor))
                    bg.DrawString(c.Value, font, vb, new PointF(vx, y), fmt);
            }
            x += col.Width + gap;
        }
    }

    /// <summary>调试用：渲染内容并检查菜单构建，输出报告文本（无界面）。</summary>
    public string Selftest()
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        Theme.Refresh(true);
        CheckDpi();
        RebuildFont();

        sensors = new Sensors();
        try { sensors.Open(); sensors.Assign(); } catch { }
        net = new NetMeter();
        try { net.Poll(); } catch { }
        try { System.Threading.Thread.Sleep(1200); net.Poll(); } catch { }
        try { sensors.Poll(); } catch { }
        BuildColumns();

        sb.AppendLine("elevated=" + Program.IsElevated());
        sb.AppendLine("diag=" + sensors.Diag);
        sb.AppendLine("cpuSensor=" + sensors.CpuIdHex + " gpuSensor=" + sensors.GpuIdHex
                    + " cpu=" + FmtTemp(sensors.CpuTemp) + " gpu=" + FmtTemp(sensors.GpuTemp));
        sb.AppendLine("adapter=" + net.AdapterName + " #" + net.AdapterIndex
                    + " down=" + FmtSpeed(net.DownBps) + " up=" + FmtSpeed(net.UpBps));
        sb.AppendLine("fmt: " + FmtTemp(94.6) + "|" + FmtTemp(null) + "|" + FmtTemp(0)
                    + "|" + FmtSpeed(0) + "|" + FmtSpeed(1234) + "|" + FmtSpeed(1536000)
                    + "|" + FmtSpeed(2684354560) + "|" + FmtSpeed(999) + "|" + FmtSpeed(-5));
        sb.AppendLine("scale=" + textScale.ToString("0.00") + " font=" + Config.FontSize
                    + "px size=" + curW + "x" + curH + " pos=" + posX + "," + posY);
        sb.AppendLine("autostart=" + Autostart.IsEnabled());

        using (Graphics g = Graphics.FromImage(Scratch))
        using (StringFormat fmt = TypoFormat())
        {
            int mw, mh;
            MeasureContent(g, fmt, out mw, out mh);
            sb.AppendLine("measure w=" + mw + " h=" + mh + " cols=" + columns.Count
                        + " rows=" + RowCount() + " twoColumn=" + Config.TwoColumn);
            for (int ci = 0; ci < columns.Count; ci++)
            {
                Column col = columns[ci];
                sb.AppendLine("  col" + ci + " labelW=" + col.LabelW.ToString("0.0")
                            + " slot=" + col.Slot.ToString("0.0") + " width=" + col.Width.ToString("0.0"));
                foreach (Cell c in col.Cells)
                    sb.AppendLine("     '" + c.Label + "' '" + c.Value + "' labelW=" + c.LabelW.ToString("0.0")
                        + " valW=" + c.ValueW.ToString("0.0") + " slot=" + c.Slot.ToString("0.0"));
            }
            float lineH = font.GetHeight(g);
            sb.AppendLine("font=" + font.Name + " px=" + font.Size.ToString("0.0")
                + " lineH=" + lineH.ToString("0.0") + " g.DpiX=" + g.DpiX
                + " padX=" + padX.ToString("0.0") + " gap=" + gap.ToString("0.0"));
        }

        IntPtr hMenu = BuildNativeMenu();
        int items = 0, subs = 0;
        try
        {
            items = Native.GetMenuItemCount(hMenu);
            subs = 3;                       // 文字大小 / 位置微调 / 刷新间隔
            System.Text.StringBuilder menuDump = new System.Text.StringBuilder();
            for (int i = 0; i < items; i++)
            {
                System.Text.StringBuilder sbText = new System.Text.StringBuilder(128);
                uint state = Native.GetMenuState(hMenu, i, Native.MF_BYPOSITION);
                Native.GetMenuString(hMenu, i, sbText, sbText.Capacity, Native.MF_BYPOSITION);
                menuDump.Append("\n  #" + i + " '" + sbText + "' state=0x" + state.ToString("X"));
            }
            sb.Append("menu items=" + items + " submenus=" + subs + menuDump);
        }
        finally
        {
            Native.DestroyMenu(hMenu);
        }
        return sb.ToString();
    }

    /// <summary>调试用：把组件内容渲染成 PNG（叠加一条模拟任务栏底色）。</summary>
    public void SaveShot(string path)
    {
        Theme.Refresh(true);
        CheckDpi();
        RebuildFont();
        sensors = new Sensors();
        try { sensors.Open(); sensors.Assign(); sensors.Poll(); } catch { }
        net = new NetMeter();
        try { net.Poll(); } catch { }
        BuildColumns();

        using (Graphics g = Graphics.FromImage(Scratch))
        using (StringFormat fmt = TypoFormat())
        {
            int w, h;
            MeasureContent(g, fmt, out w, out h);
            if (h < 20) h = 60;

            using (Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (Graphics bg = Graphics.FromImage(bmp))
                    RenderContent(bg, w, h, fmt);

                int cw = w + 60, ch = h + 40;
                using (Bitmap canvas = new Bitmap(cw, ch, PixelFormat.Format32bppArgb))
                {
                    using (Graphics cg = Graphics.FromImage(canvas))
                    {
                        using (LinearGradientBrush br = new LinearGradientBrush(
                            new Rectangle(0, 0, cw, ch),
                            Color.FromArgb(0x5A, 0x1F, 0x1F), Color.FromArgb(0x3A, 0x14, 0x18),
                            LinearGradientMode.Vertical))
                            cg.FillRectangle(br, 0, 0, cw, ch);
                        cg.SmoothingMode = SmoothingMode.None;
                        cg.DrawImageUnscaled(bmp, 30, 20);
                    }
                    canvas.Save(path, ImageFormat.Png);
                }
            }
        }
    }

    // -------- 逐像素 alpha 绘制到分层窗口 --------
    void Present(Bitmap bmp, int x, int y)
    {
        if (!IsHandleCreated) return;

        IntPtr screenDc = Native.GetDC(IntPtr.Zero);
        IntPtr memDc = Native.CreateCompatibleDC(screenDc);
        IntPtr hBmp = IntPtr.Zero;
        IntPtr oldObj = IntPtr.Zero;
        try
        {
            Native.BITMAPINFO bi = new Native.BITMAPINFO();
            bi.bmiHeader.biSize = Marshal.SizeOf(typeof(Native.BITMAPINFOHEADER));
            bi.bmiHeader.biWidth = bmp.Width;
            bi.bmiHeader.biHeight = -bmp.Height;
            bi.bmiHeader.biPlanes = 1;
            bi.bmiHeader.biBitCount = 32;
            bi.bmiHeader.biCompression = 0;

            IntPtr bits;
            hBmp = Native.CreateDIBSection(memDc, ref bi, 0, out bits, IntPtr.Zero, 0);
            if (hBmp == IntPtr.Zero || bits == IntPtr.Zero) return;

            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            int len = bd.Stride * bmp.Height;
            byte[] px = new byte[len];
            Marshal.Copy(bd.Scan0, px, 0, len);
            bmp.UnlockBits(bd);

            // GDI+ 给的是直通 alpha，UpdateLayeredWindow 需要预乘 alpha
            for (int i = 0; i < len; i += 4)
            {
                int a = px[i + 3];
                if (a == 255) continue;
                if (a == 0)
                {
                    px[i] = 0;
                    px[i + 1] = 0;
                    px[i + 2] = 0;
                    continue;
                }
                px[i] = (byte)(px[i] * a / 255);
                px[i + 1] = (byte)(px[i + 1] * a / 255);
                px[i + 2] = (byte)(px[i + 2] * a / 255);
            }
            Marshal.Copy(px, 0, bits, len);

            oldObj = Native.SelectObject(memDc, hBmp);

            Native.POINT dst = new Native.POINT();
            dst.X = x;
            dst.Y = y;
            Native.SIZE size = new Native.SIZE();
            size.CX = bmp.Width;
            size.CY = bmp.Height;
            Native.POINT src = new Native.POINT();
            src.X = 0;
            src.Y = 0;
            Native.BLENDFUNCTION blend = new Native.BLENDFUNCTION();
            blend.BlendOp = Native.AC_SRC_OVER;
            blend.BlendFlags = 0;
            blend.SourceConstantAlpha = 255;
            blend.AlphaFormat = Native.AC_SRC_ALPHA;

            Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0,
                ref blend, Native.ULW_ALPHA);
        }
        catch { }
        finally
        {
            if (oldObj != IntPtr.Zero) Native.SelectObject(memDc, oldObj);
            if (hBmp != IntPtr.Zero) Native.DeleteObject(hBmp);
            if (memDc != IntPtr.Zero) Native.DeleteDC(memDc);
            if (screenDc != IntPtr.Zero) Native.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    // -------- 右键菜单：Win32 原生弹出菜单 --------
    // WinForms 的 ContextMenuStrip 在这种"从不激活的分层窗口"上收不到点击
    // （悬停高亮正常，但点菜单项无效/一瞬消失），所以改用模态的原生菜单。
    const int CMD_CPU = 1001, CMD_GPU = 1002, CMD_DOWN = 1003, CMD_UP = 1004;
    const int CMD_COLOR = 1005, CMD_TWOCOL = 1006, CMD_ADMIN = 1007;
    const int CMD_FONT = 1100;
    const int CMD_LEFT = 1200, CMD_RIGHT = 1201, CMD_RESETPOS = 1202;
    const int CMD_RATE = 1300;
    const int CMD_AUTOSTART = 1400, CMD_ELEVATE = 1401, CMD_REDETECT = 1402;
    const int CMD_DIAG = 1403, CMD_EXIT = 1404, CMD_HELP = 1405, CMD_RESERVE = 1406;

    static readonly int[] FontSizes = { 11, 13, 14, 16, 18, 22 };
    static readonly int[] Rates = { 500, 1000, 2000, 5000 };

    static void AddItem(IntPtr hMenu, uint flags, int id, string text)
    {
        if ((flags & Native.MF_SEPARATOR) != 0) Native.AppendMenuW(hMenu, flags, IntPtr.Zero, null);
        else Native.AppendMenuW(hMenu, flags, new IntPtr(id), text);
    }

    static uint Check(bool on, bool enabled)
    {
        uint f = Native.MF_STRING;
        if (on) f |= Native.MF_CHECKED;
        if (!enabled) f |= Native.MF_GRAYED;
        return f;
    }

    IntPtr BuildNativeMenu()
    {
        IntPtr h = Native.CreatePopupMenu();

        AddItem(h, Native.MF_STRING | Native.MF_GRAYED, 0,
            "CPU " + FmtTemp(sensors.CpuTemp) + "    显卡 " + FmtTemp(sensors.GpuTemp)
            + "    \u2193 " + FmtSpeed(net.DownBps) + "  \u2191 " + FmtSpeed(net.UpBps));
        AddItem(h, Native.MF_SEPARATOR, 0, null);

        AddItem(h, Check(Config.ShowCpu, true), CMD_CPU, "CPU 温度");
        AddItem(h, Check(Config.ShowGpu, true), CMD_GPU, "显卡温度");
        AddItem(h, Check(Config.ShowDown, true), CMD_DOWN, "下载速度");
        AddItem(h, Check(Config.ShowUp, true), CMD_UP, "上传速度");
        AddItem(h, Check(Config.ColorTemps, true), CMD_COLOR, "高温变色 (≥90°C 橙 / ≥98°C 红)");
        AddItem(h, Check(Config.TwoColumn, true), CMD_TWOCOL, "分两列显示 (温度一列 / 网速一列)");
        AddItem(h, Check(Config.Reserve, true), CMD_RESERVE, "预留任务栏位置 (程序按钮不会压到读数上)");

        AddItem(h, Native.MF_SEPARATOR, 0, null);

        IntPtr fontMenu = Native.CreatePopupMenu();
        for (int i = 0; i < FontSizes.Length; i++)
            AddItem(fontMenu, Check(Config.FontSize == FontSizes[i], true), CMD_FONT + i, FontSizes[i] + " px");
        AddItem(fontMenu, Native.MF_SEPARATOR, 0, null);
        AddItem(fontMenu, Native.MF_STRING, CMD_FONT + 98, "放大 (+)");
        AddItem(fontMenu, Native.MF_STRING, CMD_FONT + 99, "缩小 (-)");
        Native.AppendMenuW(h, Native.MF_POPUP | Native.MF_STRING, fontMenu, "文字大小");

        IntPtr posMenu = Native.CreatePopupMenu();
        AddItem(posMenu, Native.MF_STRING, CMD_LEFT, "左移 10px");
        AddItem(posMenu, Native.MF_STRING, CMD_RIGHT, "右移 10px");
        AddItem(posMenu, Native.MF_SEPARATOR, 0, null);
        AddItem(posMenu, Native.MF_STRING, CMD_RESETPOS, "恢复默认");
        Native.AppendMenuW(h, Native.MF_POPUP | Native.MF_STRING, posMenu, "位置微调");

        IntPtr rateMenu = Native.CreatePopupMenu();
        for (int i = 0; i < Rates.Length; i++)
            AddItem(rateMenu, Check(Config.Interval == Rates[i], true), CMD_RATE + i,
                (Rates[i] / 1000.0).ToString("0.#") + " 秒");
        Native.AppendMenuW(h, Native.MF_POPUP | Native.MF_STRING, rateMenu, "刷新间隔");

        AddItem(h, Native.MF_SEPARATOR, 0, null);

        AddItem(h, Check(Autostart.IsEnabled(), true), CMD_AUTOSTART, "开机自动启动");

        bool elevated = Program.IsElevated();
        if (elevated)
        {
            AddItem(h, Native.MF_STRING | Native.MF_GRAYED, 0, "权限: 管理员（可读 EC/ACPI 温度）");
        }
        else
        {
            AddItem(h, Check(Config.RequestAdmin, true), CMD_ADMIN, "启动时请求管理员权限");
            AddItem(h, Native.MF_STRING, CMD_ELEVATE, "以管理员身份重启");
        }

        AddItem(h, Native.MF_STRING, CMD_REDETECT, "重新检测硬件");
        AddItem(h, Native.MF_STRING, CMD_DIAG, "诊断信息");
        AddItem(h, Native.MF_STRING, CMD_HELP, "读不到温度？");

        AddItem(h, Native.MF_SEPARATOR, 0, null);
        AddItem(h, Native.MF_STRING, CMD_EXIT, "退出");

        return h;
    }

    void ExecuteCommand(int cmd)
    {
        if (cmd == CMD_CPU) { Config.ShowCpu = !Config.ShowCpu; SaveRedraw(); }
        else if (cmd == CMD_GPU) { Config.ShowGpu = !Config.ShowGpu; SaveRedraw(); }
        else if (cmd == CMD_DOWN) { Config.ShowDown = !Config.ShowDown; SaveRedraw(); }
        else if (cmd == CMD_UP) { Config.ShowUp = !Config.ShowUp; SaveRedraw(); }
        else if (cmd == CMD_COLOR) { Config.ColorTemps = !Config.ColorTemps; SaveRedraw(); }
        else if (cmd == CMD_TWOCOL) { Config.TwoColumn = !Config.TwoColumn; SaveRedraw(); }
        else if (cmd == CMD_RESERVE)
        {
            Config.Reserve = !Config.Reserve;
            Config.Save();
            ApplySpace(Config.Reserve ? posX : 0, Config.Reserve);
            firstDraw = true;
            Draw(true);
        }
        else if (cmd == CMD_ADMIN) { Config.RequestAdmin = !Config.RequestAdmin; Config.Save(); }
        else if (cmd == CMD_LEFT) { Config.OffsetX += 10; SaveRedraw(); }
        else if (cmd == CMD_RIGHT) { Config.OffsetX -= 10; SaveRedraw(); }
        else if (cmd == CMD_RESETPOS) { Config.OffsetX = 0; SaveRedraw(); }
        else if (cmd >= CMD_FONT && cmd < CMD_FONT + 98)
        {
            int i = cmd - CMD_FONT;
            if (i >= 0 && i < FontSizes.Length) ChangeFont(FontSizes[i]);
        }
        else if (cmd == CMD_FONT + 98) ChangeFont(Math.Min(40, Config.FontSize + 1));
        else if (cmd == CMD_FONT + 99) ChangeFont(Math.Max(8, Config.FontSize - 1));
        else if (cmd >= CMD_RATE && cmd < CMD_RATE + Rates.Length)
        {
            Config.Interval = Rates[cmd - CMD_RATE];
            Config.Save();
            timer.Interval = Config.Interval;
        }
        else if (cmd == CMD_AUTOSTART)
        {
            if (Autostart.IsEnabled())
            {
                Autostart.Disable();
            }
            else
            {
                string msg = Autostart.Enable();
                if (msg != null) MessageBox.Show(msg, "TaskbarLite", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        else if (cmd == CMD_ELEVATE)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
                Close();
            }
            catch { }
        }
        else if (cmd == CMD_REDETECT)
        {
            try { sensors.Open(); sensors.Assign(); } catch { }
            SaveRedraw();
        }
        else if (cmd == CMD_DIAG)
        {
            ShowDiag();
        }
        else if (cmd == CMD_HELP)
        {
            ShowHelp();
        }
        else if (cmd == CMD_EXIT)
        {
            Close();
        }
    }

    void ShowHelp()
    {
        string s = "";
        s += "读不到温度时，可以按顺序试试：" + Environment.NewLine + Environment.NewLine;
        s += "1. 以管理员身份运行（CPU 温度基本都需要管理员权限）。" + Environment.NewLine;
        s += "2. 菜单「重新检测硬件」再看一次；显卡刚被唤醒时也可能先显示 --。" + Environment.NewLine;
        s += "3. 戴尔/外星人、联想拯救者/LOQ 等机型有厂商 EC 接口，可以直接读到 CPU/显卡温度；" + Environment.NewLine;
        s += "   其他品牌如果系统只提供 ACPI 热区，只能给出近似值（可能偏高或偏低）。" + Environment.NewLine;
        s += "4. 想要任意品牌都精确，可以另外运行 LibreHardwareMonitor 或 OpenHardwareMonitor" + Environment.NewLine;
        s += "   （它们自带驱动），本程序会自动读取它们发布的温度，不需要改任何设置。" + Environment.NewLine;
        s += "5. 菜单「诊断信息」会列出每个温度来源是否可用、当前用的是哪个，便于排查。";
        MessageBox.Show(s, "任务栏监控 · 温度来源", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    void ShowDiag()
    {
        string s = "";
        s += "系统: " + Environment.OSVersion.VersionString + "  (" + (Environment.Is64BitProcess ? "64" : "32") + " 位进程)" + Environment.NewLine;
        s += "管理员权限: " + (Program.IsElevated() ? "是" : "否") + Environment.NewLine;
        s += "温度来源探测: " + sensors.Diag + Environment.NewLine;
        s += "采用: CPU=" + sensors.CpuIdHex + " / 显卡=" + sensors.GpuIdHex + Environment.NewLine;
        s += "当前: CPU " + FmtTemp(sensors.CpuTemp) + "  显卡 " + FmtTemp(sensors.GpuTemp) + Environment.NewLine;
        s += "网卡: " + net.AdapterName + " (#" + net.AdapterIndex + ")" + Environment.NewLine;
        s += "DPI 缩放: " + textScale.ToString("0.00") + "  设置字号: " + Config.FontSize
           + "px  实际字号: " + (font == null ? "-" : font.Size.ToString("0.0")) + "px" + Environment.NewLine;
        s += "开机启动: " + (Autostart.IsEnabled() ? "已启用" : "未启用") + Environment.NewLine;
        s += "任务栏占位: " + (Config.Reserve ? "已预留" : "未启用") + "  任务按钮区宽度: " + ListWidthText() + Environment.NewLine;
        s += "窗口: " + curW + "x" + curH + " @ " + posX + "," + posY;
        MessageBox.Show(s, "TaskbarLite 诊断", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // 诊断用：当前任务按钮区宽度（收窄后 / 原始 都能看出来）
    string ListWidthText()
    {
        IntPtr list = TaskListWindow();
        if (list == IntPtr.Zero) return "找不到任务按钮区";
        Native.RECT r;
        if (!Native.GetWindowRect(list, out r)) return "读不到";
        return (r.Right - r.Left) + "px (占位前 " + (savedListW > 0 ? savedListW + "px" : "未收窄") + ")";
    }

    void SaveRedraw()
    {
        Config.Save();
        firstDraw = true;
        Draw(true);
    }

    void ChangeFont(int size)
    {
        Config.FontSize = size;
        Config.Save();
        RebuildFont();
        firstDraw = true;
        Draw(true);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        try { if (timer != null) timer.Stop(); } catch { }
        try { if (zTimer != null) zTimer.Stop(); } catch { }
        try { if (spaceTimer != null) spaceTimer.Stop(); } catch { }
        try { ApplySpace(0, false); } catch { }    // 退出时把任务栏宽度还原
        try { if (sensors != null) sensors.Close(); } catch { }
        try { if (net != null) net.Close(); } catch { }
        base.OnFormClosing(e);
    }
}
