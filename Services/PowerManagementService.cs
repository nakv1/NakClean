using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace NakClean.Services;

public enum PowerPlanSlot { None, PowerSaver, Balanced, HighPerformance, UltimatePerformance }
public enum HibernateMode { Off, Reduced, Full }
public enum BatteryLimitVendor { NotLaptop, Asus, Lenovo, Unsupported }

public sealed record PowerStateSnapshot(
    PowerPlanSlot ActivePlan,
    string ActivePlanName,
    HibernateMode HiberMode,
    long HiberFileBytes,
    long EstFullBytes,
    long EstReducedBytes,
    string SystemDrive,
    BatteryLimitVendor BatteryVendor,
    int BatteryLimitPercent); // ASUS: 60/80/100 (0 = неизвестно); Lenovo: 80 (Conservation On) / 100 (Off)

/// <summary>
/// Реальное управление питанием Windows:
/// 1) схемы электропитания (powrprof.dll + powercfg, включая разблокировку «Максимальной производительности»);
/// 2) файл гибернации hiberfil.sys (Полная / Сжатая / Отключена через powercfg /h);
/// 3) честный аппаратный лимит заряда батареи ноутбука для ASUS (\\.\ATKACPI) и Lenovo (\\.\EnergyDrv).
/// </summary>
public static class PowerManagementService
{
    public static readonly Guid GuidPowerSaver = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    public static readonly Guid GuidBalanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid GuidHighPerf = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public static readonly Guid GuidUltimate = new("e9a42b02-d5df-448d-aa00-03f14749eb61");

    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_RW = 0x3;
    private const uint OPEN_EXISTING = 3;

    // ASUS ATKACPI (MyASUS / G-Helper протокол без сторонних драйверов)
    private const uint IOCTL_ATKACPI = 0x0022240C;
    private const uint ASUS_DEVS = 0x53564544; // "DEVS"
    private const uint ASUS_DEV_BATTERY_LIMIT = 0x00120057;

    // Lenovo Energy Management ACPI (Conservation Mode)
    private const uint IOCTL_LENOVO_QUERY = 0x831020E4;
    private const uint IOCTL_LENOVO_SET = 0x831020E8;

    [DllImport("powrprof.dll")]
    private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share,
        IntPtr sec, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code,
        byte[] inBuf, uint inSize, byte[] outBuf, uint outSize, out uint returned, IntPtr ov);

    private readonly record struct SchemeInfo(Guid Guid, string Name, bool Active);

    public static PowerStateSnapshot ReadState(bool isLaptop, int savedAsusLimit)
    {
        var schemes = ListSchemes();
        Guid activeGuid = GetActiveSchemeGuid();
        var active = schemes.FirstOrDefault(s => s.Guid == activeGuid);
        if (active.Guid == Guid.Empty)
            active = schemes.FirstOrDefault(s => s.Active);

        var slot = ClassifySlot(active.Guid, active.Name);
        string activeName = active.Name ?? "";

        string sysDrive = GetSystemDrive();
        var (hMode, hBytes, estFull, estRed) = ReadHibernateState(sysDrive);
        var (vendor, limitPct) = ProbeBatteryLimit(isLaptop, savedAsusLimit);

        return new PowerStateSnapshot(slot, activeName, hMode, hBytes, estFull, estRed, sysDrive, vendor, limitPct);
    }

    public static bool SetPowerPlan(PowerPlanSlot slot)
    {
        Guid stdGuid = slot switch
        {
            PowerPlanSlot.PowerSaver => GuidPowerSaver,
            PowerPlanSlot.Balanced => GuidBalanced,
            PowerPlanSlot.HighPerformance => GuidHighPerf,
            PowerPlanSlot.UltimatePerformance => GuidUltimate,
            _ => GuidBalanced
        };

        var schemes = ListSchemes();
        Guid target = FindSchemeForSlot(schemes, slot, stdGuid);

        // Если схемы нет в списке — дублируем встроенный шаблон Windows (например, скрытый Ultimate Performance)
        if (target == Guid.Empty)
        {
            string outText = RunPowerCfg($"/duplicatescheme {stdGuid:D}");
            var m = Regex.Match(outText, @"[0-9a-fA-F]{8}-([0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}");
            if (m.Success && Guid.TryParse(m.Value, out var created))
                target = created;
        }

        if (target == Guid.Empty) return false;

        // Активируем через Win32 API (и резервно powercfg /setactive)
        if (PowerSetActiveScheme(IntPtr.Zero, ref target) != 0)
            RunPowerCfg($"/setactive {target:D}");

        return GetActiveSchemeGuid() == target;
    }

    public static bool SetHibernateMode(HibernateMode mode)
    {
        switch (mode)
        {
            case HibernateMode.Off:
                RunPowerCfg("/h off");
                break;
            case HibernateMode.Reduced:
                RunPowerCfg("/h on");
                RunPowerCfg("/h /type reduced");
                break;
            case HibernateMode.Full:
                RunPowerCfg("/h on");
                RunPowerCfg("/h /type full");
                break;
        }

        var (actual, _, _, _) = ReadHibernateState(GetSystemDrive());
        return actual == mode;
    }

    public static bool SetBatteryLimit(BatteryLimitVendor vendor, int percent)
    {
        int clamped = Math.Clamp(percent, 60, 100);
        return vendor switch
        {
            BatteryLimitVendor.Asus => SetAsusBatteryLimit(clamped),
            BatteryLimitVendor.Lenovo => SetLenovoConservation(clamped < 100),
            _ => false
        };
    }

    private static (BatteryLimitVendor Vendor, int LimitPct) ProbeBatteryLimit(bool isLaptop, int savedAsusLimit)
    {
        if (!isLaptop) return (BatteryLimitVendor.NotLaptop, 0);

        // 1. Проверяем ASUS ATKACPI
        try
        {
            using var h = CreateFile(@"\\.\ATKACPI", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_RW, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (!h.IsInvalid)
            {
                int cur = savedAsusLimit is 60 or 80 or 100 ? savedAsusLimit : 0;
                return (BatteryLimitVendor.Asus, cur);
            }
        }
        catch { }

        // 2. Проверяем Lenovo EnergyDrv (Conservation Mode)
        try
        {
            using var h = CreateFile(@"\\.\EnergyDrv", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_RW, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (!h.IsInvalid)
            {
                var inBuf = BitConverter.GetBytes(0u);
                var outBuf = new byte[4];
                int pct = 0;
                if (DeviceIoControl(h, IOCTL_LENOVO_QUERY, inBuf, 4, outBuf, 4, out uint ret, IntPtr.Zero) && ret >= 4)
                {
                    uint state = BitConverter.ToUInt32(outBuf, 0);
                    bool conservationOn = (state & 0x20u) != 0; // бит 5 = Conservation Mode активен
                    pct = conservationOn ? 80 : 100;
                }
                return (BatteryLimitVendor.Lenovo, pct);
            }
        }
        catch { }

        return (BatteryLimitVendor.Unsupported, 0);
    }

    private static bool SetAsusBatteryLimit(int percent)
    {
        try
        {
            using var h = CreateFile(@"\\.\ATKACPI", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_RW, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (h.IsInvalid) return false;

            var inBuf = new byte[16];
            BitConverter.GetBytes(ASUS_DEVS).CopyTo(inBuf, 0);
            BitConverter.GetBytes(8u).CopyTo(inBuf, 4);
            BitConverter.GetBytes(ASUS_DEV_BATTERY_LIMIT).CopyTo(inBuf, 8);
            BitConverter.GetBytes((uint)percent).CopyTo(inBuf, 12);

            var outBuf = new byte[16];
            if (!DeviceIoControl(h, IOCTL_ATKACPI, inBuf, (uint)inBuf.Length, outBuf, (uint)outBuf.Length, out uint ret, IntPtr.Zero))
                return false;
            return ret >= 4 && BitConverter.ToUInt32(outBuf, 0) == 1u;
        }
        catch
        {
            return false;
        }
    }

    private static bool SetLenovoConservation(bool enable)
    {
        try
        {
            using var h = CreateFile(@"\\.\EnergyDrv", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_RW, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            if (h.IsInvalid) return false;

            // 0x03 = включить Conservation Mode (~60-80%), 0x05 = выключить (100%)
            var inBuf = BitConverter.GetBytes(enable ? 0x03u : 0x05u);
            var outBuf = new byte[4];
            return DeviceIoControl(h, IOCTL_LENOVO_SET, inBuf, 4, outBuf, 4, out _, IntPtr.Zero);
        }
        catch
        {
            return false;
        }
    }

    private static Guid GetActiveSchemeGuid()
    {
        try
        {
            if (PowerGetActiveScheme(IntPtr.Zero, out IntPtr ptr) == 0 && ptr != IntPtr.Zero)
            {
                try { return Marshal.PtrToStructure<Guid>(ptr); }
                finally { LocalFree(ptr); }
            }
        }
        catch { }
        return Guid.Empty;
    }

    private static List<SchemeInfo> ListSchemes()
    {
        var list = new List<SchemeInfo>();
        string output = RunPowerCfg("/list");
        var rx = new Regex(@"([0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12})\s*\(([^)]+)\)(\s*\*)?");
        foreach (Match m in rx.Matches(output))
        {
            if (Guid.TryParse(m.Groups[1].Value, out var g))
                list.Add(new SchemeInfo(g, m.Groups[2].Value.Trim(), m.Groups[3].Success));
        }
        return list;
    }

    private static PowerPlanSlot ClassifySlot(Guid g, string? name)
    {
        if (g == GuidPowerSaver) return PowerPlanSlot.PowerSaver;
        if (g == GuidBalanced) return PowerPlanSlot.Balanced;
        if (g == GuidHighPerf) return PowerPlanSlot.HighPerformance;
        if (g == GuidUltimate) return PowerPlanSlot.UltimatePerformance;

        string n = (name ?? "").ToLowerInvariant();
        if (n.Contains("максимальн") || n.Contains("ultimate")) return PowerPlanSlot.UltimatePerformance;
        if (n.Contains("высок") || n.Contains("high perf")) return PowerPlanSlot.HighPerformance;
        if (n.Contains("эконом") || n.Contains("power saver")) return PowerPlanSlot.PowerSaver;
        if (n.Contains("сбаланс") || n.Contains("balanced")) return PowerPlanSlot.Balanced;
        return PowerPlanSlot.None;
    }

    private static Guid FindSchemeForSlot(List<SchemeInfo> schemes, PowerPlanSlot slot, Guid stdGuid)
    {
        foreach (var s in schemes)
            if (s.Guid == stdGuid) return s.Guid;
        foreach (var s in schemes)
            if (ClassifySlot(s.Guid, s.Name) == slot) return s.Guid;
        return Guid.Empty;
    }

    private static (HibernateMode Mode, long Bytes, long EstFull, long EstReduced) ReadHibernateState(string sysDrive)
    {
        long ram = (long)Native.GetInstalledMemoryBytes();
        if (ram <= 0) ram = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        if (ram <= 0) ram = 16L * 1024 * 1024 * 1024;

        long estFull = (long)(ram * 0.40);
        long estReduced = (long)(ram * 0.20);

        long fileBytes = 0;
        bool exists = false;
        try
        {
            var fi = new FileInfo(sysDrive + @"\hiberfil.sys");
            if (fi.Exists) { exists = true; fileBytes = fi.Length; }
        }
        catch { }

        int? hiberType = null;
        int? hiberEnabled = null;
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
            if (k?.GetValue("HiberFileType") is int t) hiberType = t;
            if (k?.GetValue("HibernateEnabled") is int en) hiberEnabled = en;
        }
        catch { }

        if (!exists || fileBytes <= 0 || hiberEnabled == 0)
            return (HibernateMode.Off, 0, estFull, estReduced);

        if (hiberType == 1 || fileBytes <= ram * 0.28)
            return (HibernateMode.Reduced, fileBytes, Math.Max(estFull, fileBytes * 2), fileBytes);

        return (HibernateMode.Full, fileBytes, fileBytes, fileBytes / 2);
    }

    private static string GetSystemDrive()
    {
        try
        {
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (win.Length >= 2 && win[1] == ':')
                return char.ToUpperInvariant(win[0]) + ":";
        }
        catch { }
        return "C:";
    }

    private static string RunPowerCfg(string args)
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var psi = new ProcessStartInfo("powercfg.exe", args)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage)
            };
            using var p = Process.Start(psi);
            if (p is null) return "";
            string s = p.StandardOutput.ReadToEnd();
            p.WaitForExit(8000);
            return s;
        }
        catch
        {
            return "";
        }
    }
}
