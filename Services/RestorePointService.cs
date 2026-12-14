using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace NakClean.Services;

public sealed record RestorePointEntry(
    uint SequenceNumber,
    string Description,
    uint RestorePointType,
    DateTime CreatedLocal);

public sealed record ShadowStorageInfo(
    string SystemDrive,
    long UsedBytes,
    long MaxBytes,
    bool ProtectionEnabled);

public sealed record RestorePointsSnapshot(
    List<RestorePointEntry> Points,
    ShadowStorageInfo Storage,
    bool AccessDenied);

public enum RestorePointCreateOutcome
{
    Created,
    RecentExists,
    Cancelled,
    Failed
}

/// <summary>
/// Работа с точками восстановления Windows:
/// чтение списка через WMI (root\default\SystemRestore), учёт объёма теневых копий (Win32_ShadowStorage + vssadmin),
/// создание через WMI SystemRestore.CreateRestorePoint с чистой отменой (удаляет созданную точку без мусора)
/// и точечное удаление через официальный API srclient.dll (SRRemoveRestorePoint).
/// </summary>
public static class RestorePointService
{
    [DllImport("srclient.dll", SetLastError = true)]
    private static extern int SRRemoveRestorePoint(uint dwRPNum);

    public static RestorePointsSnapshot LoadSnapshot()
    {
        string sysDrive = GetSystemDrive();
        var points = new List<RestorePointEntry>();
        bool accessDenied = false;

        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\default",
                "SELECT SequenceNumber, Description, RestorePointType, CreationTime FROM SystemRestore");
            foreach (ManagementObject obj in searcher.Get())
            {
                using (obj)
                {
                    uint seq = Convert.ToUInt32(obj["SequenceNumber"] ?? 0u);
                    string desc = Convert.ToString(obj["Description"])?.Trim() ?? "";
                    uint rpType = Convert.ToUInt32(obj["RestorePointType"] ?? 0u);
                    DateTime created = DateTime.MinValue;
                    if (obj["CreationTime"] is string rawTime && !string.IsNullOrWhiteSpace(rawTime))
                    {
                        try { created = ManagementDateTimeConverter.ToDateTime(rawTime).ToLocalTime(); }
                        catch { }
                    }
                    points.Add(new RestorePointEntry(seq, desc, rpType, created));
                }
            }
        }
        catch (ManagementException mex) when (mex.ErrorCode == ManagementStatus.AccessDenied)
        {
            accessDenied = true;
        }
        catch (UnauthorizedAccessException)
        {
            accessDenied = true;
        }
        catch
        {
            // защита системы может быть выключена или служба VSS остановлена
        }

        points.Sort((a, b) => b.SequenceNumber.CompareTo(a.SequenceNumber));
        var storage = QueryShadowStorage(sysDrive, points.Count > 0);
        return new RestorePointsSnapshot(points, storage, accessDenied);
    }

    /// <summary>
    /// Создаёт точку восстановления Windows. Если во время создания нажата Отмена,
    /// дожидается завершения атомарной транзакции VSS (чтобы не повредить службу)
    /// и сразу удаляет только что созданную точку через SRRemoveRestorePoint — в системе не остаётся мусора.
    /// </summary>
    public static (RestorePointCreateOutcome Outcome, DateTime? Last) CreateCancellable(
        string description,
        Func<bool> isCancelled,
        Action? onCleanupStart = null)
    {
        if (isCancelled()) return (RestorePointCreateOutcome.Cancelled, null);

        string safe = string.IsNullOrWhiteSpace(description) ? "NakClean" : description.Trim();
        if (safe.Length > 120) safe = safe[..120];

        var before = LatestRestorePoint();

        // Прямой вызов WMI SystemRestore.CreateRestorePoint (быстрее PowerShell, без лишнего процесса)
        bool wmiCalled = false;
        try
        {
            using var srClass = new ManagementClass(@"root\default", "SystemRestore", null);
            using var inParams = srClass.GetMethodParameters("CreateRestorePoint");
            inParams["Description"] = safe;
            inParams["RestorePointType"] = 12u; // MODIFY_SETTINGS
            inParams["EventType"] = 100u;       // BEGIN_SYSTEM_CHANGE
            using var outParams = srClass.InvokeMethod("CreateRestorePoint", inParams, null);
            wmiCalled = true;
        }
        catch
        {
            // Откат на проверенный Checkpoint-Computer, если прямой вызов WMI не сработал
        }

        if (!wmiCalled && !isCancelled())
            OptimizationService.CreateRestorePoint(safe);

        var after = LatestRestorePoint();

        // Если пользователь нажал Отмена — чисто удаляем только что созданную точку
        if (isCancelled())
        {
            onCleanupStart?.Invoke();
            if (after is null || (before is { } b0 && after.Value.Seq <= b0.Seq))
            {
                Thread.Sleep(350);
                after = LatestRestorePoint();
            }

            if (after is { } created && (before is null || created.Seq > before.Value.Seq))
            {
                if (!Delete(created.Seq))
                {
                    Thread.Sleep(400);
                    Delete(created.Seq);
                }
            }
            return (RestorePointCreateOutcome.Cancelled, null);
        }

        if (after is { } a && (before is null || a.Seq > before.Value.Seq))
            return (RestorePointCreateOutcome.Created, a.When);
        if (before is { } b && DateTime.Now - b.When < TimeSpan.FromHours(24))
            return (RestorePointCreateOutcome.RecentExists, b.When);
        return (RestorePointCreateOutcome.Failed, null);
    }

    public static bool Delete(uint sequenceNumber)
    {
        try
        {
            return SRRemoveRestorePoint(sequenceNumber) == 0;
        }
        catch
        {
            return false;
        }
    }

    public static (int Deleted, int Failed) DeleteMany(IEnumerable<uint> sequenceNumbers)
    {
        int ok = 0, fail = 0;
        foreach (uint seq in sequenceNumbers)
        {
            if (Delete(seq)) ok++;
            else fail++;
        }
        return (ok, fail);
    }

    public static void OpenSystemRestoreWizard()
    {
        try
        {
            Process.Start(new ProcessStartInfo("rstrui.exe") { UseShellExecute = true });
        }
        catch { }
    }

    public static void OpenProtectionSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("SystemPropertiesProtection.exe") { UseShellExecute = true });
        }
        catch { }
    }

    private static (uint Seq, DateTime When)? LatestRestorePoint()
    {
        try
        {
            using var s = new ManagementObjectSearcher(@"root\default",
                "SELECT SequenceNumber, CreationTime FROM SystemRestore");
            (uint Seq, DateTime When)? best = null;
            foreach (ManagementObject o in s.Get())
            {
                using (o)
                {
                    uint seq = Convert.ToUInt32(o["SequenceNumber"] ?? 0u);
                    DateTime when = DateTime.MinValue;
                    if (o["CreationTime"] is string raw && !string.IsNullOrWhiteSpace(raw))
                    {
                        try { when = ManagementDateTimeConverter.ToDateTime(raw).ToLocalTime(); }
                        catch { }
                    }
                    if (best is null || seq > best.Value.Seq)
                        best = (seq, when);
                }
            }
            return best;
        }
        catch
        {
            return null;
        }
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

    private static ShadowStorageInfo QueryShadowStorage(string sysDrive, bool hasPoints)
    {
        long used = 0, max = 0;
        bool foundRow = false;

        try
        {
            // Получаем GUID системного тома ({xxxxxxxx-...}), чтобы не зависеть от экранирования обратных слэшей в WMI-ссылке
            string? sysVolGuid = null;
            using (var vs = new ManagementObjectSearcher(@"root\cimv2",
                $"SELECT DeviceID, DriveLetter FROM Win32_Volume WHERE DriveLetter = '{sysDrive}'"))
            {
                foreach (ManagementObject v in vs.Get())
                {
                    using (v)
                    {
                        string? devId = Convert.ToString(v["DeviceID"]);
                        sysVolGuid = ExtractVolumeGuid(devId);
                        break;
                    }
                }
            }

            var rows = new List<(string VolRef, long Used, long Max)>();
            using (var ss = new ManagementObjectSearcher(@"root\cimv2",
                "SELECT Volume, UsedSpace, MaxSpace FROM Win32_ShadowStorage"))
            {
                foreach (ManagementObject s in ss.Get())
                {
                    using (s)
                    {
                        string volRef = Convert.ToString(s["Volume"]) ?? "";
                        long u = Convert.ToInt64(s["UsedSpace"] ?? 0L);
                        long rawMax = Convert.ToInt64(s["MaxSpace"] ?? 0L);
                        long m = rawMax > 0 && rawMax < 100L * 1024 * 1024 * 1024 * 1024 ? rawMax : 0L;
                        rows.Add((volRef, u, m));
                    }
                }
            }

            (string VolRef, long Used, long Max)? matched = null;
            if (!string.IsNullOrEmpty(sysVolGuid))
            {
                foreach (var r in rows)
                {
                    if (r.VolRef.Contains(sysVolGuid, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = r;
                        break;
                    }
                }
            }
            if (matched is null && rows.Count == 1)
                matched = rows[0];

            if (matched is { } hit)
            {
                used = hit.Used;
                max = hit.Max;
                foundRow = true;
            }
        }
        catch { }

        // Резервный вариант через vssadmin, если WMI Win32_ShadowStorage не отдал размер
        if ((!foundRow || (used == 0 && max == 0)) && TryReadVssAdminStorage(sysDrive, out long vUsed, out long vMax))
        {
            used = vUsed;
            max = vMax;
            foundRow = true;
        }

        bool enabled = hasPoints || foundRow || IsProtectionEnabledInRegistry();
        return new ShadowStorageInfo(sysDrive, used, max, enabled);
    }

    private static string? ExtractVolumeGuid(string? deviceId)
    {
        if (string.IsNullOrEmpty(deviceId)) return null;
        int a = deviceId.IndexOf('{');
        int b = deviceId.IndexOf('}');
        return a >= 0 && b > a ? deviceId[a..(b + 1)] : null;
    }

    private static bool TryReadVssAdminStorage(string sysDrive, out long usedBytes, out long maxBytes)
    {
        usedBytes = 0;
        maxBytes = 0;
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            var psi = new ProcessStartInfo("vssadmin.exe", $"list shadowstorage /for={sysDrive}")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage)
            };
            using var p = Process.Start(psi);
            if (p is null) return false;
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);

            // В выводе vssadmin идут подряд 3 строки с объёмами: Used (использовано), Allocated (выделено), Maximum (максимум)
            var sizeRx = new Regex(@":\s*([\d\s]+[.,]?\d*)\s*(ТБ|ГБ|МБ|КБ|Б|TB|GB|MB|KB|B)\b", RegexOptions.IgnoreCase);
            var values = new List<long>();
            foreach (string line in output.Split('\n'))
            {
                var m = sizeRx.Match(line);
                if (!m.Success) continue;
                string numStr = m.Groups[1].Value.Replace(" ", "").Replace(',', '.');
                if (!double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double val)) continue;
                string unit = m.Groups[2].Value.ToUpperInvariant();
                double mul = unit switch
                {
                    "KB" or "КБ" => 1024d,
                    "MB" or "МБ" => 1024d * 1024d,
                    "GB" or "ГБ" => 1024d * 1024d * 1024d,
                    "TB" or "ТБ" => 1024d * 1024d * 1024d * 1024d,
                    _ => 1d
                };
                values.Add((long)Math.Round(val * mul));
            }

            if (values.Count >= 1)
            {
                usedBytes = values[0];
                maxBytes = values.Count >= 3 ? values[2] : 0;
                return true;
            }
        }
        catch { }
        return false;
    }

    private static bool IsProtectionEnabledInRegistry()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore\SPP\Clients");
            if (k is null) return false;
            foreach (var name in k.GetValueNames())
            {
                if (k.GetValue(name) is string[] arr && arr.Length > 0)
                    return true;
            }
        }
        catch { }
        return false;
    }
}
