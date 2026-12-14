using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace NakClean.Services;

public enum DebloatBadgeKind
{
    Safe,
    Games,
    Connect,
    Media,
    Camera,
    Utility,
}

public sealed record DebloatAppSpec(
    string PackageName,
    string LocKey,
    DebloatBadgeKind BadgeKind,
    string StoreId,
    string SearchFallback)
{
    public bool IsSafe => BadgeKind == DebloatBadgeKind.Safe;
}

public sealed record DebloatInstalledInfo(string PackageName, string PackageFullName);

public sealed record DebloatScanResult(
    IReadOnlyList<DebloatInstalledInfo> Installed,
    bool AccessDenied,
    string? ErrorMessage);

public sealed record DebloatRemoveResult(bool Success, string? ErrorMessage);

/// <summary>
/// Безопасное управление встроенными пользовательскими приложениями Windows (Appx).
/// Использует строгий белый список (allowlist): системные пакеты ядра, Microsoft Store,
/// WebView2, VCLibs, Windows Security и Shell сюда попасть не могут.
/// </summary>
public static class DebloatService
{
    public static IReadOnlyList<DebloatAppSpec> Catalog { get; } =
    [
        // Безопасные (зелёный бейдж, выбираются кнопкой «Выбрать безопасные»)
        new("Microsoft.BingNews", "deb_bingnews", DebloatBadgeKind.Safe, "9WZDNCRFHVFW", "Microsoft News"),
        new("Microsoft.BingWeather", "deb_bingweather", DebloatBadgeKind.Safe, "9WZDNCRFJ3Q2", "MSN Weather"),
        new("Microsoft.BingSearch", "deb_bingsearch", DebloatBadgeKind.Safe, "9NZBF4GT040C", "Microsoft Bing"),
        new("Microsoft.MicrosoftSolitaireCollection", "deb_solitaire", DebloatBadgeKind.Safe, "9WZDNCRFHWD2", "Microsoft Solitaire Collection"),
        new("Microsoft.Getstarted", "deb_getstarted", DebloatBadgeKind.Safe, "9WZDNCRDT234", "Microsoft Tips"),
        new("Microsoft.GetHelp", "deb_gethelp", DebloatBadgeKind.Safe, "9PKDZBMV1H3T", "Get Help"),
        new("Microsoft.WindowsFeedbackHub", "deb_feedback", DebloatBadgeKind.Safe, "9NBLGGH4R32N", "Feedback Hub"),
        new("Clipchamp.Clipchamp", "deb_clipchamp", DebloatBadgeKind.Safe, "9P1J8S7CCWWT", "Clipchamp"),
        new("Microsoft.Copilot", "deb_copilot", DebloatBadgeKind.Safe, "9NHT9RB2F4HD", "Microsoft Copilot"),
        new("Microsoft.MicrosoftOfficeHub", "deb_officehub", DebloatBadgeKind.Safe, "9WZDNCRD29V9", "Microsoft 365"),
        new("Microsoft.OutlookForWindows", "deb_outlook", DebloatBadgeKind.Safe, "9NRX63209R7B", "Outlook for Windows"),
        new("MSTeams", "deb_teams", DebloatBadgeKind.Safe, "XP8BT8DW290MPQ", "Microsoft Teams"),
        new("Microsoft.SkypeApp", "deb_skype", DebloatBadgeKind.Safe, "9WZDNCRFJ364", "Skype"),
        new("Microsoft.WindowsMaps", "deb_maps", DebloatBadgeKind.Safe, "9WZDNCRDTBVB", "Windows Maps"),
        new("Microsoft.People", "deb_people", DebloatBadgeKind.Safe, "9NBLGGH10PG8", "Microsoft People"),
        new("Microsoft.Todos", "deb_todos", DebloatBadgeKind.Safe, "9NBLGGH5R558", "Microsoft To Do"),
        new("Microsoft.PowerAutomateDesktop", "deb_powerautomate", DebloatBadgeKind.Safe, "9NFTCH6J7FHV", "Power Automate"),
        new("Microsoft.Windows.DevHome", "deb_devhome", DebloatBadgeKind.Safe, "9N8MHTPHNGVV", "Dev Home"),
        new("MicrosoftCorporationII.MicrosoftFamily", "deb_family", DebloatBadgeKind.Safe, "9PDJDJS743XF", "Microsoft Family"),
        new("MicrosoftCorporationII.QuickAssist", "deb_quickassist", DebloatBadgeKind.Safe, "9P7BP5VNWKX5", "Quick Assist"),
        new("Microsoft.ZuneVideo", "deb_zunevideo", DebloatBadgeKind.Safe, "9WZDNCRFJ3P2", "Movies & TV"),
        new("Microsoft.Microsoft3DViewer", "deb_3dviewer", DebloatBadgeKind.Safe, "9NBLGGH42THS", "3D Viewer"),
        new("Microsoft.MSPaint", "deb_paint3d", DebloatBadgeKind.Safe, "9NBLGGH5FV99", "Paint 3D"),
        new("Microsoft.549981C3F5F10", "deb_cortana", DebloatBadgeKind.Safe, "9NFFX4SZZ23L", "Cortana"),
        new("Microsoft.MicrosoftJournal", "deb_journal", DebloatBadgeKind.Safe, "9N318R854RHH", "Microsoft Journal"),

        // Игры / связь / медиа / утилиты (золотой бейдж, не выбираются автоматически)
        new("Microsoft.XboxGamingOverlay", "deb_gamebar", DebloatBadgeKind.Games, "9NZKPSTSNW4P", "Game Bar"),
        new("Microsoft.GamingApp", "deb_xboxapp", DebloatBadgeKind.Games, "9MV0B5HZVK9Z", "Xbox"),
        new("Microsoft.YourPhone", "deb_yourphone", DebloatBadgeKind.Connect, "9NMPJ99VJBWV", "Phone Link"),
        new("Microsoft.ZuneMusic", "deb_mediaplayer", DebloatBadgeKind.Media, "9WZDNCRFJ3PT", "Windows Media Player"),
        new("Microsoft.WindowsCamera", "deb_camera", DebloatBadgeKind.Camera, "9WZDNCRFJBBG", "Windows Camera"),
        new("Microsoft.WindowsSoundRecorder", "deb_soundrec", DebloatBadgeKind.Utility, "9WZDNCRFHWKN", "Sound Recorder"),
        new("Microsoft.WindowsAlarms", "deb_alarms", DebloatBadgeKind.Utility, "9WZDNCRFJ3PR", "Windows Clock"),
        new("Microsoft.MicrosoftStickyNotes", "deb_stickynotes", DebloatBadgeKind.Utility, "9NBLGGH4QGHW", "Microsoft Sticky Notes"),
    ];

    private static readonly Dictionary<string, DebloatAppSpec> CatalogByName =
        Catalog.ToDictionary(s => s.PackageName, StringComparer.OrdinalIgnoreCase);

    public static DebloatScanResult Scan()
    {
        const string script =
            "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " +
            "$ErrorActionPreference = 'Stop'; " +
            "try { " +
            "$list = @(Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable } | Select-Object Name, PackageFullName); " +
            "if ($list.Count -eq 0) { '[]' } else { ConvertTo-Json -InputObject $list -Compress } " +
            "} catch { Write-Output ('NAKERR:' + $_.Exception.Message); exit 1 }";

        var (exitCode, stdout, stderr) = RunPowerShell(script, timeoutMs: 25000);
        if (exitCode != 0)
        {
            string msg = ExtractError(stdout, stderr);
            bool denied = ContainsAccessDenied(msg) || ContainsAccessDenied(stderr) || ContainsAccessDenied(stdout);
            return new DebloatScanResult(Array.Empty<DebloatInstalledInfo>(), denied, msg);
        }

        var found = new List<DebloatInstalledInfo>();
        string json = stdout.Trim();
        if (string.IsNullOrEmpty(json) || json == "null")
            return new DebloatScanResult(found, false, null);

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in doc.RootElement.EnumerateArray())
                    TryAddPackage(el, found);
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                TryAddPackage(doc.RootElement, found);
            }
        }
        catch (Exception ex)
        {
            return new DebloatScanResult(found, false, ex.Message);
        }

        // Оставляем только пакеты из строгого белого списка (дедупликация по Name)
        var dedup = new Dictionary<string, DebloatInstalledInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in found)
        {
            if (CatalogByName.ContainsKey(item.PackageName) && !dedup.ContainsKey(item.PackageName))
                dedup[item.PackageName] = item;
        }

        return new DebloatScanResult(dedup.Values.ToList(), false, null);
    }

    public static DebloatRemoveResult Remove(string packageName, string packageFullName)
    {
        if (string.IsNullOrWhiteSpace(packageName) || !CatalogByName.ContainsKey(packageName))
            return new DebloatRemoveResult(false, "Package is not in the allowlist.");

        if (string.IsNullOrWhiteSpace(packageFullName) || packageFullName.Any(char.IsControl))
            return new DebloatRemoveResult(false, "Invalid package identifier.");

        string escaped = packageFullName.Replace("'", "''");
        string script =
            "[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " +
            "$ErrorActionPreference = 'Stop'; " +
            $"try {{ Remove-AppxPackage -Package '{escaped}' }} catch {{ Write-Output ('NAKERR:' + $_.Exception.Message); exit 1 }}";

        var (exitCode, stdout, stderr) = RunPowerShell(script, timeoutMs: 45000);
        if (exitCode == 0)
            return new DebloatRemoveResult(true, null);

        string msg = ExtractError(stdout, stderr);
        return new DebloatRemoveResult(false, string.IsNullOrWhiteSpace(msg) ? $"Exit code {exitCode}" : msg);
    }

    public static bool OpenInStore(DebloatAppSpec spec)
    {
        try
        {
            string uri = !string.IsNullOrWhiteSpace(spec.StoreId)
                ? $"ms-windows-store://pdp/?productid={spec.StoreId}"
                : $"ms-windows-store://search/?query={Uri.EscapeDataString(spec.SearchFallback)}";
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return true;
        }
        catch
        {
            try
            {
                string webUrl = !string.IsNullOrWhiteSpace(spec.StoreId)
                    ? $"https://apps.microsoft.com/detail/{spec.StoreId}"
                    : $"https://apps.microsoft.com/search?query={Uri.EscapeDataString(spec.SearchFallback)}";
                Process.Start(new ProcessStartInfo(webUrl) { UseShellExecute = true });
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    private static void TryAddPackage(JsonElement el, List<DebloatInstalledInfo> target)
    {
        string? name = el.TryGetProperty("Name", out var nProp) ? nProp.GetString() : null;
        string? full = el.TryGetProperty("PackageFullName", out var fProp) ? fProp.GetString() : null;
        if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(full))
            target.Add(new DebloatInstalledInfo(name, full));
    }

    private static (int ExitCode, string StdOut, string StdErr) RunPowerShell(string script, int timeoutMs)
    {
        try
        {
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            var psi = new ProcessStartInfo("powershell.exe",
                $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            using var proc = Process.Start(psi);
            if (proc is null) return (-1, "", "Failed to start PowerShell.");

            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();

            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return (-2, "", "Operation timed out.");
            }

            return (proc.ExitCode, outTask.GetAwaiter().GetResult(), errTask.GetAwaiter().GetResult());
        }
        catch (Exception ex)
        {
            return (-1, "", ex.Message);
        }
    }

    private static bool ContainsAccessDenied(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        return text.Contains("Access is denied", StringComparison.OrdinalIgnoreCase)
            || text.Contains("UnauthorizedAccess", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Отказано в доступе", StringComparison.OrdinalIgnoreCase)
            || text.Contains("0x80070005", StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractError(string? stdout, string? stderr)
    {
        if (!string.IsNullOrWhiteSpace(stdout))
        {
            foreach (var raw in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var s = raw.Trim();
                if (s.StartsWith("NAKERR:", StringComparison.Ordinal))
                    return s["NAKERR:".Length..].Trim();
            }
        }
        return FirstLine(string.IsNullOrWhiteSpace(stderr) ? stdout : stderr);
    }

    private static string FirstLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var s = raw.Trim();
            if (s.Length == 0 || s.StartsWith("#< CLIXML", StringComparison.Ordinal) || s.StartsWith("<Objs ", StringComparison.Ordinal))
                continue;
            return s;
        }
        return "";
    }
}
