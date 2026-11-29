// 温度来源插件层：每个来源自己探测是否可用，Sensors 自动挑选"最优可用"的那个。
// 优先级数字越小越优先：厂商 EC/驱动接口 > 通用 ACPI 热区 > 性能计数器。
using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;

abstract class TempSource
{
    public string Name = "";
    public int Priority = 100;
    public bool ProvidesCpu;
    public bool ProvidesGpu;
    public bool Available;
    public double? Cpu;
    public double? Gpu;
    public string Detail = "";

    public void Open()
    {
        try
        {
            Available = Probe();
            if (!Available && Detail.Length == 0) Detail = "不可用";
        }
        catch (Exception ex)
        {
            Available = false;
            Detail = Short(ex);
        }
    }

    protected abstract bool Probe();
    public abstract void Poll();
    public virtual void Close() { }

    public static bool Plausible(double? v)
    {
        return v.HasValue && v.Value >= 1 && v.Value <= 125;
    }

    protected static string Short(Exception ex)
    {
        string m = ex.Message;
        if (m == null) m = "";
        if (m.Length > 48) m = m.Substring(0, 48);
        return ex.GetType().Name + ":" + m;
    }

    protected static double? KelvinTenthsToC(object raw)
    {
        if (raw == null) return null;
        double v = Convert.ToDouble(raw) / 10.0 - 273.15;   // 0.1K -> °C
        if (v < 1 || v > 125) return null;
        return v;
    }
}

// ---------------------------------------------------------------- NVIDIA NVML
static class NvmlHw
{
    static bool tried;
    static bool ok;
    static IntPtr dev = IntPtr.Zero;
    static string detail = "未初始化";
    static bool dllReady;

    public static string Detail { get { return detail; } }

    // 老驱动把 nvml.dll 放在 NVSMI 目录，先按名字加载一次，再回退到该路径
    static bool EnsureDll()
    {
        if (dllReady) return true;
        try
        {
            if (Native.LoadLibraryW("nvml.dll") != IntPtr.Zero) { dllReady = true; return true; }
        }
        catch { }
        try
        {
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (pf.Length > 0)
            {
                string p = pf + @"\NVIDIA Corporation\NVSMI\nvml.dll";
                if (Native.LoadLibraryW(p) != IntPtr.Zero) { dllReady = true; return true; }
            }
        }
        catch { }
        return false;
    }

    public static bool Ensure()
    {
        if (tried) return ok;
        tried = true;
        try
        {
            EnsureDll();
            if (Native.nvmlInit() != 0) { detail = "nvmlInit 失败"; return false; }
            uint n;
            if (Native.nvmlCount(out n) != 0 || n == 0) { detail = "无 NVIDIA 设备"; return false; }
            for (uint i = 0; i < n; i++)
            {
                IntPtr d;
                if (Native.nvmlHandle(i, out d) == 0)
                {
                    dev = d;
                    ok = true;
                    detail = "OK";
                    return true;
                }
            }
            detail = "取句柄失败";
        }
        catch (Exception ex)
        {
            detail = ex.GetType().Name;
        }
        return ok;
    }

    public static bool TryTemp(out double t)
    {
        t = 0;
        if (!Ensure()) return false;
        try
        {
            uint v;
            if (Native.nvmlTemp(dev, 0, out v) == 0 && v > 0 && v < 130)
            {
                t = v;
                return true;
            }
        }
        catch { ok = false; }
        return false;
    }
}

class NvmlSource : TempSource
{
    public NvmlSource()
    {
        Name = "NVIDIA NVML";
        Priority = 3;
        ProvidesGpu = true;
    }

    protected override bool Probe()
    {
        Detail = NvmlHw.Detail;
        bool ok = NvmlHw.Ensure();
        Detail = "驱动直读 " + NvmlHw.Detail;
        return ok;
    }

    public override void Poll()
    {
        double t;
        Gpu = NvmlHw.TryTemp(out t) ? t : (double?)null;
    }
}

// ---------------------------------------------------------------- Dell / Alienware EC
// root\wmi: AWCCWmiMethodFunction（ACPI\PNP0C14）的 Thermal_Information：
//   op 0x02 取传感器数量、0x03 枚举 ID、0x04 读温度。需要管理员。
class DellAwccSource : TempSource
{
    ManagementObject awcc;
    readonly List<uint> ids = new List<uint>();
    uint cpuId, gpuId;
    bool assigned;

    public DellAwccSource()
    {
        Name = "Dell/Alienware AWCC (EC)";
        Priority = 5;
        ProvidesCpu = true;
        ProvidesGpu = true;
    }

    protected override bool Probe()
    {
        try
        {
            ManagementScope scope = new ManagementScope(@"root\wmi");
            using (ManagementClass cls = new ManagementClass(scope, new ManagementPath("AWCCWmiMethodFunction"), null))
            {
                foreach (ManagementObject o in cls.GetInstances())
                {
                    awcc = o;
                    break;
                }
            }
            if (awcc == null) return false;

            uint desc = Info(0x02, 0);
            int fans = (int)(desc & 0xFF);
            int nTemps = (int)((desc >> 8) & 0xFF);
            if (nTemps <= 0 || nTemps > 32 || fans < 0 || fans > 32)
            {
                awcc.Dispose();
                awcc = null;
                return false;
            }

            for (int i = 0; i < nTemps; i++)
            {
                uint id = Info(0x03, fans + i);
                if (id != 0xFFFFFFFF && id != 0) ids.Add(id);
            }
            if (ids.Count == 0)
            {
                awcc.Dispose();
                awcc = null;
                return false;
            }

            Detail = "传感器 " + Ids() + "，风扇 " + fans + " 个";
            return true;
        }
        catch
        {
            try { if (awcc != null) awcc.Dispose(); } catch { }
            awcc = null;
            return false;
        }
    }

    string Ids()
    {
        string s = "";
        for (int i = 0; i < ids.Count; i++) s += (i > 0 ? "," : "") + "0x" + ids[i].ToString("X3");
        return s;
    }

    uint Info(int op, int arg)
    {
        if (awcc == null) return 0xFFFF;
        try
        {
            ManagementBaseObject p = awcc.GetMethodParameters("Thermal_Information");
            p["arg2"] = (uint)(op | (arg << 8));
            ManagementBaseObject r = awcc.InvokeMethod("Thermal_Information", p, null);
            if (r == null) return 0xFFFF;
            object v = r["argr"];
            uint[] arr = v as uint[];
            if (arr != null) return arr.Length > 0 ? arr[0] : 0xFFFF;
            return Convert.ToUInt32(v);
        }
        catch { return 0xFFFF; }
    }

    double? ReadTemp(uint id)
    {
        if (id == 0 || awcc == null) return null;
        uint v = Info(0x04, (int)id);
        if (v == 0xFFFF || v == 0 || v > 130) return null;
        return v;
    }

    // 判断哪个 EC 传感器是显卡：与 NVML 读数最接近的那个，剩下的当 CPU。
    void Assign()
    {
        assigned = true;
        cpuId = 0;
        gpuId = 0;
        if (ids.Count == 0) return;

        if (ids.Count >= 2)
        {
            double? t0 = ReadTemp(ids[0]);
            double? t1 = ReadTemp(ids[1]);
            double v0 = t0.HasValue ? t0.Value : -1;
            double v1 = t1.HasValue ? t1.Value : -1;
            int gpuIdx;
            double nv;
            if (NvmlHw.TryTemp(out nv)) gpuIdx = Math.Abs(v0 - nv) <= Math.Abs(v1 - nv) ? 0 : 1;
            else gpuIdx = v0 >= v1 ? 1 : 0;      // 笔记本上 CPU 通常更热
            cpuId = ids[1 - gpuIdx];
            gpuId = ids[gpuIdx];
        }
        else
        {
            cpuId = ids[0];
        }
    }

    public override void Poll()
    {
        if (awcc == null) return;
        if (!assigned) Assign();
        Cpu = ReadTemp(cpuId);
        if (gpuId != 0) Gpu = ReadTemp(gpuId);
    }

    public override void Close()
    {
        try { if (awcc != null) awcc.Dispose(); } catch { }
        awcc = null;
        ids.Clear();
        assigned = false;
        Cpu = null;
        Gpu = null;
    }
}

// ---------------------------------------------------------------- Lenovo Legion / LOQ (GameZone)
// root\WMI: LENOVO_GAMEZONE_DATA 的方法 GetCPUTemp / GetGPUTemp（[out] uint32 Data，单位 °C）
// 2025 之后部分机型改到 LENOVO_OTHER_METHOD.GetFeatureValue(0x05040000 / 0x05050000)
class LenovoSource : TempSource
{
    ManagementObject gamezone;
    ManagementObject other;
    bool useFeature;

    public LenovoSource()
    {
        Name = "Lenovo GameZone (EC)";
        Priority = 7;
        ProvidesCpu = true;
        ProvidesGpu = true;
    }

    protected override bool Probe()
    {
        // 老接口
        try
        {
            ManagementScope scope = new ManagementScope(@"root\wmi");
            using (ManagementClass cls = new ManagementClass(scope, new ManagementPath("LENOVO_GAMEZONE_DATA"), null))
            {
                foreach (ManagementObject o in cls.GetInstances())
                {
                    gamezone = o;
                    break;
                }
            }
            if (gamezone != null)
            {
                double v;
                if (InvokeData("GetCPUTemp", out v))
                {
                    Detail = "GameZone.GetCPUTemp";
                    return true;
                }
                try { gamezone.Dispose(); } catch { }
                gamezone = null;
            }
        }
        catch { gamezone = null; }

        // 新接口（2025+ 拯救者）
        try
        {
            ManagementScope scope = new ManagementScope(@"root\wmi");
            using (ManagementClass cls = new ManagementClass(scope, new ManagementPath("LENOVO_OTHER_METHOD"), null))
            {
                foreach (ManagementObject o in cls.GetInstances())
                {
                    other = o;
                    break;
                }
            }
            if (other != null)
            {
                double v;
                if (InvokeFeature(0x05040000, out v))
                {
                    useFeature = true;
                    Detail = "OTHER_METHOD 0x05040000";
                    return true;
                }
                try { other.Dispose(); } catch { }
                other = null;
            }
        }
        catch { other = null; }

        return false;
    }

    bool InvokeData(string method, out double value)
    {
        value = 0;
        if (gamezone == null) return false;
        try
        {
            ManagementBaseObject inParams = gamezone.GetMethodParameters(method);
            ManagementBaseObject outParams = gamezone.InvokeMethod(method, inParams, null);
            if (outParams == null) return false;
            return FirstNumber(outParams, out value);
        }
        catch { return false; }
    }

    bool InvokeFeature(uint featureId, out double value)
    {
        value = 0;
        if (other == null) return false;
        try
        {
            ManagementBaseObject inParams = other.GetMethodParameters("GetFeatureValue");
            if (inParams == null) return false;
            inParams["IDs"] = featureId;
            ManagementBaseObject outParams = other.InvokeMethod("GetFeatureValue", inParams, null);
            if (outParams == null) return false;
            return FirstNumber(outParams, out value);
        }
        catch { return false; }
    }

    // 不同机型输出参数名不一致（Data / value），取第一个合理数值
    static bool FirstNumber(ManagementBaseObject o, out double value)
    {
        value = 0;
        foreach (PropertyData pd in o.Properties)
        {
            object raw = pd.Value;
            if (raw is uint || raw is int || raw is ushort || raw is short || raw is byte)
            {
                double v = Convert.ToDouble(raw);
                if (v >= 1 && v <= 125) { value = v; return true; }
            }
        }
        return false;
    }

    public override void Poll()
    {
        Cpu = null;
        Gpu = null;
        double v;
        if (useFeature)
        {
            if (InvokeFeature(0x05040000, out v)) Cpu = v;
            if (InvokeFeature(0x05050000, out v)) Gpu = v;
        }
        else
        {
            if (InvokeData("GetCPUTemp", out v)) Cpu = v;
            if (InvokeData("GetGPUTemp", out v)) Gpu = v;
        }
    }

    public override void Close()
    {
        try { if (gamezone != null) gamezone.Dispose(); } catch { }
        try { if (other != null) other.Dispose(); } catch { }
        gamezone = null;
        other = null;
        Cpu = null;
        Gpu = null;
    }
}

// ---------------------------------------------------------------- ASUS ATKACPI (EC)
// \\.\ATKACPI + DeviceIoControl(DSTS, deviceId)，返回 0x10000 + 摄氏度。
// 只发只读的 DSTS，绝不发 DEVS/SetFan 之类的写指令。
class AsusSource : TempSource
{
    const uint IOCTL_ATK = 0x0022240C;
    const uint DSTS = 0x53545344;
    const uint ID_CPU = 0x00120094;
    const uint ID_GPU = 0x00120097;

    IntPtr handle = IntPtr.Zero;

    public AsusSource()
    {
        Name = "ASUS ATKACPI (EC)";
        Priority = 5;
        ProvidesCpu = true;
        ProvidesGpu = true;
    }

    protected override bool Probe()
    {
        try
        {
            handle = Native.CreateFileW(@"\\.\ATKACPI",
                0x80000000u | 0x40000000u, 3u, IntPtr.Zero, 3u, 0x80u, IntPtr.Zero);
            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
            {
                handle = IntPtr.Zero;
                return false;
            }
            double v;
            if (!Read(ID_CPU, out v))
            {
                Close();
                return false;
            }
            Detail = "DSTS 可用，CPU " + ((int)Math.Round(v)) + "°C";
            return true;
        }
        catch { return false; }
    }

    int Call(uint method, uint[] args, int outLen)
    {
        if (handle == IntPtr.Zero) return int.MinValue;
        try
        {
            int inLen = 8 + args.Length * 4;
            byte[] inBuf = new byte[inLen];
            BitConverter.GetBytes(method).CopyTo(inBuf, 0);
            BitConverter.GetBytes(args.Length * 4).CopyTo(inBuf, 4);
            for (int i = 0; i < args.Length; i++)
                BitConverter.GetBytes(args[i]).CopyTo(inBuf, 8 + i * 4);

            byte[] outBuf = new byte[outLen];
            uint returned;
            if (!Native.DeviceIoControl(handle, IOCTL_ATK, inBuf, inLen, outBuf, outLen, out returned, IntPtr.Zero))
                return int.MinValue;
            return BitConverter.ToInt32(outBuf, 0);
        }
        catch { return int.MinValue; }
    }

    bool Read(uint deviceId, out double celsius)
    {
        celsius = 0;
        int raw = Call(DSTS, new uint[] { deviceId, 0 }, 16);
        if (raw == int.MinValue) return false;
        int c = raw - 0x10000;                       // 低 16 位是摄氏度
        if (c < 1 || c > 125) return false;
        celsius = c;
        return true;
    }

    public override void Poll()
    {
        Cpu = null;
        Gpu = null;
        double v;
        if (Read(ID_CPU, out v)) Cpu = v;
        if (Read(ID_GPU, out v)) Gpu = v;
    }

    public override void Close()
    {
        try { if (handle != IntPtr.Zero) Native.CloseHandle(handle); } catch { }
        handle = IntPtr.Zero;
        Cpu = null;
        Gpu = null;
    }
}

// ---------------------------------------------------------------- AMD GPU (ADL)
// atiadlxx.dll（AMD 显卡驱动自带）：优先 PMLog 遥测（RDNA 及以后），
// 退回 OverdriveN / Overdrive5。全部只读。
class AmdAdlSource : TempSource
{
    [StructLayout(LayoutKind.Sequential)]
    struct SingleSensor
    {
        public int supported;
        public int value;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PMLogData
    {
        public int size;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)]
        public SingleSensor[] sensors;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct OverdriveTemp
    {
        public int iSize;
        public int iTemperature;      // 毫摄氏度
    }

    delegate IntPtr AllocCallback(int size);

    [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
    static extern int ADL2_Main_Control_Create(AllocCallback callback, int enumConnectedAdapters, out IntPtr ctx);

    [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
    static extern int ADL2_Adapter_NumberOfAdapters_Get(IntPtr ctx, out int numAdapters);

    [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
    static extern int ADL2_New_QueryPMLogData_Get(IntPtr ctx, int adapterIndex, ref PMLogData data);

    [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
    static extern int ADL2_OverdriveN_Temperature_Get(IntPtr ctx, int adapterIndex, int type, ref int temperature);

    [DllImport("atiadlxx.dll", CallingConvention = CallingConvention.Cdecl)]
    static extern int ADL2_Overdrive5_Temperature_Get(IntPtr ctx, int adapterIndex, int controller, ref OverdriveTemp temperature);

    static AllocCallback allocKeepAlive;      // 回调必须一直被引用，否则会被 GC 回收
    static IntPtr context = IntPtr.Zero;
    static bool initTried;
    static bool initOk;
    static string initDetail = "";

    int adapter = -1;

    public AmdAdlSource()
    {
        Name = "AMD ADL (atiadlxx)";
        Priority = 4;
        ProvidesGpu = true;
    }

    static IntPtr Alloc(int size)
    {
        return Marshal.AllocHGlobal(size);
    }

    static bool EnsureControl()
    {
        if (initTried) return initOk;
        initTried = true;
        try
        {
            allocKeepAlive = Alloc;
            IntPtr ctx;
            if (ADL2_Main_Control_Create(allocKeepAlive, 1, out ctx) != 0)
            {
                initDetail = "Main_Control_Create 失败";
                return false;
            }
            context = ctx;
            initOk = true;
            initDetail = "OK";
        }
        catch (DllNotFoundException) { initDetail = "无 atiadlxx.dll（未装 AMD 驱动）"; }
        catch (EntryPointNotFoundException) { initDetail = "atiadlxx 版本太旧"; }
        catch (Exception ex) { initDetail = ex.GetType().Name; }
        return initOk;
    }

    protected override bool Probe()
    {
        if (!EnsureControl()) { Detail = initDetail; return false; }

        int count;
        try
        {
            if (ADL2_Adapter_NumberOfAdapters_Get(context, out count) != 0 || count <= 0)
            {
                Detail = "没有 AMD 适配器";
                return false;
            }
        }
        catch { return false; }

        for (int i = 0; i < count && i < 8; i++)
        {
            double v;
            if (TryRead(i, out v))
            {
                adapter = i;
                Detail = "适配器 " + i + "，GPU " + ((int)Math.Round(v)) + "°C";
                return true;
            }
        }
        Detail = "读不到温度（vBIOS 可能锁了 Overdrive）";
        return false;
    }

    bool TryRead(int index, out double celsius)
    {
        celsius = 0;

        // 1) PMLog 遥测（RDNA 及以后）
        try
        {
            PMLogData data = new PMLogData();
            data.size = Marshal.SizeOf(typeof(PMLogData));
            data.sensors = new SingleSensor[256];
            if (ADL2_New_QueryPMLogData_Get(context, index, ref data) == 0 && data.sensors != null)
            {
                int[] order = { 8, 28, 29, 32 };        // EDGE / GFX / SOC / APU-CPU
                for (int k = 0; k < order.Length; k++)
                {
                    SingleSensor s = data.sensors[order[k]];
                    if (s.supported != 0 && s.value > 1 && s.value <= 125)
                    {
                        celsius = s.value;
                        return true;
                    }
                }
            }
        }
        catch (EntryPointNotFoundException) { }
        catch (Exception) { }

        // 2) OverdriveN
        try
        {
            int t = 0;
            if (ADL2_OverdriveN_Temperature_Get(context, index, 1, ref t) == 0 && t > 1 && t <= 125)
            {
                celsius = t;
                return true;
            }
        }
        catch (EntryPointNotFoundException) { }
        catch (Exception) { }

        // 3) Overdrive5（老卡，毫摄氏度）
        try
        {
            OverdriveTemp od = new OverdriveTemp();
            od.iSize = Marshal.SizeOf(typeof(OverdriveTemp));
            if (ADL2_Overdrive5_Temperature_Get(context, index, 0, ref od) == 0)
            {
                double c = od.iTemperature / 1000.0;
                if (c > 1 && c <= 125)
                {
                    celsius = c;
                    return true;
                }
            }
        }
        catch (EntryPointNotFoundException) { }
        catch (Exception) { }

        return false;
    }

    public override void Poll()
    {
        Gpu = null;
        if (adapter < 0) return;
        double v;
        if (TryRead(adapter, out v)) Gpu = v;
    }

    public override void Close()
    {
        Gpu = null;
        adapter = -1;
    }
}

// ---------------------------------------------------------------- HP（商用机型）
// root\HP\InstrumentedBIOS: HP_BIOSNumericSensor（SensorType=2 温度；
// BaseUnits 2=°C / 3=°F / 4=K，真实值 = CurrentReading * 10^UnitModifier）
class HpSource : TempSource
{
    ManagementObjectSearcher searcher;

    public HpSource()
    {
        Name = "HP InstrumentedBIOS";
        Priority = 8;
        ProvidesCpu = true;
        ProvidesGpu = true;
    }

    protected override bool Probe()
    {
        try
        {
            searcher = new ManagementObjectSearcher(new ManagementScope(@"root\HP\InstrumentedBIOS"),
                new WqlObjectQuery("SELECT Name, Description, SensorType, BaseUnits, UnitModifier, CurrentReading FROM HP_BIOSNumericSensor"));
            int n = 0;
            foreach (ManagementObject o in searcher.Get())
            {
                n++;
                o.Dispose();
            }
            if (n == 0) { searcher.Dispose(); searcher = null; return false; }
            Detail = n + " 个传感器";
            return true;
        }
        catch
        {
            searcher = null;
            return false;
        }
    }

    public override void Poll()
    {
        Cpu = null;
        Gpu = null;
        if (searcher == null) return;

        double cpu = 0, gpu = 0;
        try
        {
            foreach (ManagementObject o in searcher.Get())
            {
                try
                {
                    int type = Convert.ToInt32(o["SensorType"]);
                    if (type != 2) continue;                        // 2 = 温度
                    int baseUnits = Convert.ToInt32(o["BaseUnits"]);
                    int modifier = Convert.ToInt32(o["UnitModifier"]);
                    double v = Convert.ToDouble(o["CurrentReading"]) * Math.Pow(10, modifier);
                    if (baseUnits == 3) v = (v - 32.0) * 5.0 / 9.0;
                    else if (baseUnits == 4) v = v - 273.15;
                    if (v < 1 || v > 125) continue;

                    string text = (Convert.ToString(o["Name"]) + " " + Convert.ToString(o["Description"])).ToLower();
                    if (text.IndexOf("gpu") >= 0)
                    {
                        if (v > gpu) gpu = v;
                    }
                    else if (text.IndexOf("cpu") >= 0)
                    {
                        if (v > cpu) cpu = v;
                    }
                }
                catch { }
                finally { o.Dispose(); }
            }
        }
        catch { searcher = null; return; }

        if (cpu > 0) Cpu = cpu;
        if (gpu > 0) Gpu = gpu;
    }

    public override void Close()
    {
        try { if (searcher != null) searcher.Dispose(); } catch { }
        searcher = null;
        Cpu = null;
        Gpu = null;
    }
}

// ---------------------------------------------------------------- 通用 ACPI 热区
// root\wmi: MSAcpi_ThermalZoneTemperature，单位 0.1K。取所有热区里最高的那个作为 CPU 近似值。
class AcpiZoneSource : TempSource
{
    ManagementObjectSearcher searcher;

    public AcpiZoneSource()
    {
        Name = "ACPI 热区 (近似)";
        Priority = 50;
        ProvidesCpu = true;
    }

    protected override bool Probe()
    {
        try
        {
            searcher = new ManagementObjectSearcher(new ManagementScope(@"root\wmi"),
                new WqlObjectQuery("SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"));
            int n = 0;
            foreach (ManagementObject o in searcher.Get())
            {
                n++;
                o.Dispose();
            }
            if (n == 0) { searcher.Dispose(); searcher = null; return false; }
            Detail = n + " 个热区";
            return true;
        }
        catch
        {
            searcher = null;
            return false;
        }
    }

    public override void Poll()
    {
        Cpu = null;
        if (searcher == null) return;
        try
        {
            double best = 0;
            foreach (ManagementObject o in searcher.Get())
            {
                double? c = KelvinTenthsToC(o["CurrentTemperature"]);
                if (c.HasValue && c.Value > best) best = c.Value;
                o.Dispose();
            }
            if (best > 0) Cpu = best;
        }
        catch { searcher = null; }
    }

    public override void Close()
    {
        try { if (searcher != null) searcher.Dispose(); } catch { }
        searcher = null;
        Cpu = null;
    }
}

// ---------------------------------------------------------------- 通用性能计数器热区
// Win32_PerfFormattedData_Counters_ThermalZoneInformation，单位 0.1K（HighPrecision 为 0.01K）
class PdhThermalSource : TempSource
{
    ManagementObjectSearcher searcher;

    public PdhThermalSource()
    {
        Name = "性能计数器热区 (近似)";
        Priority = 60;
        ProvidesCpu = true;
    }

    protected override bool Probe()
    {
        try
        {
            searcher = new ManagementObjectSearcher(
                "SELECT Temperature, HighPrecisionTemperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");
            int n = 0;
            foreach (ManagementObject o in searcher.Get())
            {
                n++;
                o.Dispose();
            }
            if (n == 0) { searcher.Dispose(); searcher = null; return false; }
            Detail = n + " 个热区";
            return true;
        }
        catch
        {
            searcher = null;
            return false;
        }
    }

    public override void Poll()
    {
        Cpu = null;
        if (searcher == null) return;
        try
        {
            double best = 0;
            foreach (ManagementObject o in searcher.Get())
            {
                double? c = null;
                object hp = o["HighPrecisionTemperature"];
                if (hp != null)
                {
                    double v = Convert.ToDouble(hp) / 100.0 - 273.15;
                    if (v >= 1 && v <= 125) c = v;
                }
                if (!c.HasValue) c = KelvinTenthsToC(o["Temperature"]);
                if (c.HasValue && c.Value > best) best = c.Value;
                o.Dispose();
            }
            if (best > 0) Cpu = best;
        }
        catch { searcher = null; }
    }

    public override void Close()
    {
        try { if (searcher != null) searcher.Dispose(); } catch { }
        searcher = null;
        Cpu = null;
    }
}

// ---------------------------------------------------------------- 共享 WMI（可选）
// 如果本机正在运行 LibreHardwareMonitor / OpenHardwareMonitor（它们自己带驱动），
// 这两个工具会把传感器发布到 WMI，我们直接读，覆盖绝大多数品牌/硬件。
class SharedWmiSource : TempSource
{
    ManagementObjectSearcher searcher;

    public SharedWmiSource()
    {
        Name = "LibreHardwareMonitor/OpenHardwareMonitor WMI";
        Priority = 10;
        ProvidesCpu = true;
        ProvidesGpu = true;
    }

    protected override bool Probe()
    {
        string[] namespaces = { @"root\LibreHardwareMonitor", @"root\OpenHardwareMonitor" };
        for (int i = 0; i < namespaces.Length; i++)
        {
            try
            {
                ManagementObjectSearcher s = new ManagementObjectSearcher(new ManagementScope(namespaces[i]),
                    new WqlObjectQuery("SELECT Name, SensorType, Value FROM Sensor WHERE SensorType='Temperature'"));
                int n = 0;
                foreach (ManagementObject o in s.Get())
                {
                    n++;
                    o.Dispose();
                }
                if (n > 0)
                {
                    searcher = s;
                    Detail = (i == 0 ? "LHM" : "OHM") + " 提供 " + n + " 个温度点";
                    return true;
                }
                s.Dispose();
            }
            catch { }
        }
        return false;
    }

    public override void Poll()
    {
        Cpu = null;
        Gpu = null;
        if (searcher == null) return;

        double cpu = 0, gpu = 0;
        try
        {
            foreach (ManagementObject o in searcher.Get())
            {
                string name = Convert.ToString(o["Name"]);
                object raw = o["Value"];
                o.Dispose();
                if (raw == null) continue;

                double v;
                try { v = Convert.ToDouble(raw); }
                catch { continue; }
                if (v < 1 || v > 125) continue;

                string n = (name == null ? "" : name.ToLower());
                if (n.IndexOf("gpu") >= 0)
                {
                    if (v > gpu) gpu = v;
                }
                else if (n.IndexOf("cpu") >= 0 || n.IndexOf("package") >= 0
                      || n.IndexOf("tctl") >= 0 || n.IndexOf("tdie") >= 0
                      || n.IndexOf("core") >= 0)
                {
                    if (v > cpu) cpu = v;
                }
            }
        }
        catch { searcher = null; return; }

        if (cpu > 0) Cpu = cpu;
        if (gpu > 0) Gpu = gpu;
    }

    public override void Close()
    {
        try { if (searcher != null) searcher.Dispose(); } catch { }
        searcher = null;
        Cpu = null;
        Gpu = null;
    }
}

// ---------------------------------------------------------------- 调度：自动挑最优来源
class Sensors
{
    readonly List<TempSource> all = new List<TempSource>();
    TempSource cpuSrc, gpuSrc;
    int miss;

    public double? CpuTemp;
    public double? GpuTemp;
    public string Diag = "未初始化";

    public string CpuIdHex { get { return cpuSrc == null ? "无" : cpuSrc.Name; } }
    public string GpuIdHex { get { return gpuSrc == null ? "无" : gpuSrc.Name; } }

    public void Open()
    {
        Close();

        all.Clear();
        all.Add(new NvmlSource());          // 3  NVIDIA 显卡直读
        all.Add(new AmdAdlSource());        // 4  AMD 显卡直读
        all.Add(new AsusSource());          // 5  华硕 EC（CPU+GPU）
        all.Add(new DellAwccSource());      // 6  戴尔/外星人 EC（CPU+GPU）
        all.Add(new LenovoSource());        // 7  联想拯救者 GameZone
        all.Add(new HpSource());            // 8  惠普商用 InstrumentedBIOS
        all.Add(new SharedWmiSource());     // 10 LHM/OHM 共享 WMI（可选）
        all.Add(new AcpiZoneSource());      // 50 通用近似
        all.Add(new PdhThermalSource());    // 60 通用近似

        foreach (TempSource s in all)
        {
            s.Open();
            try { s.Poll(); } catch { }
        }

        Select();

        // 诊断信息：每个来源是否可用、探测细节、当前读数
        string d = "";
        foreach (TempSource s in all)
        {
            d += (d.Length > 0 ? " | " : "") + s.Name + "=" + (s.Available ? "OK" : "无");
            if (s.Available && s.Detail.Length > 0) d += "(" + s.Detail + ")";
        }
        Diag = d;
        miss = 0;
    }

    void Select()
    {
        cpuSrc = Pick(true);
        gpuSrc = Pick(false);
    }

    TempSource Pick(bool cpu)
    {
        TempSource best = null;
        foreach (TempSource s in all)
        {
            if (!s.Available) continue;
            if (cpu ? !s.ProvidesCpu : !s.ProvidesGpu) continue;
            double? v = cpu ? s.Cpu : s.Gpu;
            if (!TempSource.Plausible(v)) continue;
            if (best == null || s.Priority < best.Priority) best = s;
        }
        return best;
    }

    // 兼容旧调用：重新选一次（"重新检测硬件"菜单项）
    public void Assign()
    {
        Select();
    }

    public void Poll()
    {
        CpuTemp = null;
        GpuTemp = null;

        TempSource c = cpuSrc;
        TempSource g = gpuSrc;
        if (c != null)
        {
            try { c.Poll(); } catch { }
            if (TempSource.Plausible(c.Cpu)) CpuTemp = c.Cpu;
        }
        if (g != null)
        {
            try { g.Poll(); } catch { }
            if (TempSource.Plausible(g.Gpu)) GpuTemp = g.Gpu;
        }

        // 选中的来源连续失效（比如显卡休眠/接口临时不可用）时，隔一段时间重新挑一遍
        if (CpuTemp == null || GpuTemp == null)
        {
            if (++miss >= 30)
            {
                miss = 0;
                foreach (TempSource s in all)
                {
                    try { s.Poll(); } catch { }
                }
                Select();
            }
        }
        else
        {
            miss = 0;
        }
    }

    public void Close()
    {
        foreach (TempSource s in all)
        {
            try { s.Close(); } catch { }
        }
        all.Clear();
        cpuSrc = null;
        gpuSrc = null;
        CpuTemp = null;
        GpuTemp = null;
    }
}
