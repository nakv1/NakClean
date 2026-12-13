using System.IO;
using System.IO.Compression;
using System.Security.Principal;
using System.Text;

namespace NakClean.Services;

public readonly record struct FeedbackReportResult(string ZipPath, string FileName, bool HasErrorLog, long SizeBytes);

/// <summary>
/// Сбор диагностического ZIP-отчёта для обратной связи и формирование ссылок на Telegram-бота и GitHub Issues.
/// Никаких личных файлов, паролей, имени пользователя или имени компьютера в отчёт не попадает.
/// </summary>
public static class FeedbackService
{
    public const string TelegramBotHandle = "@nakclean_support_bot";
    public const string TelegramBotUrl = "https://t.me/nakclean_support_bot";
    public const string GithubIssuesBaseUrl = "https://github.com/nakv1/NakClean/issues/new";

    public static FeedbackReportResult CreateBugReportZip(
        string userNote,
        string appVersion,
        string osInfo,
        string cpu,
        string ram,
        IEnumerable<string> gpus,
        string language)
    {
        string dir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NakClean");
            Directory.CreateDirectory(dir);
        }

        string baseName = $"NakClean-report-{DateTime.Now:yyyyMMdd-HHmmss}";
        string zipPath = Path.Combine(dir, baseName + ".zip");
        for (int n = 2; File.Exists(zipPath); n++)
            zipPath = Path.Combine(dir, $"{baseName}-{n}.zip");

        string logPath = Path.Combine(AppContext.BaseDirectory, "nakclean-errors.log");
        string? errorLog = TryReadSharedText(logPath);
        bool hasLog = !string.IsNullOrWhiteSpace(errorLog);

        string reportText = BuildReportText(userNote, appVersion, osInfo, cpu, ram, gpus, language, hasLog);

        using (var fs = new FileStream(zipPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
        {
            WriteUtf8Entry(zip, "report.txt", reportText);
            if (hasLog && errorLog is not null)
                WriteUtf8Entry(zip, "nakclean-errors.log", errorLog);
        }

        long size = new FileInfo(zipPath).Length;
        return new FeedbackReportResult(zipPath, Path.GetFileName(zipPath), hasLog, size);
    }

    public static string BuildGithubIssueUrl(
        bool isBug,
        string userNote,
        string appVersion,
        string osInfo,
        string cpu,
        string ram,
        IEnumerable<string> gpus,
        bool reportCreated,
        bool isEn)
    {
        string note = (userNote ?? "").Trim();
        string firstLine = ExtractFirstLine(note, 85);

        string label = isBug ? "bug" : "enhancement";
        string title = isBug
            ? (firstLine.Length > 0 ? $"[Bug] {firstLine}" : (isEn ? "[Bug] " : "[Ошибка] "))
            : (firstLine.Length > 0 ? $"[Idea] {firstLine}" : (isEn ? "[Idea] " : "[Идея] "));

        var body = new StringBuilder();
        if (isBug)
        {
            body.AppendLine(isEn ? "### What happened" : "### Что случилось");
            body.AppendLine(note.Length > 0 ? Clamp(note, 850) : (isEn ? "_Describe the issue here_" : "_Опишите проблему здесь_"));
            body.AppendLine();
            body.AppendLine(isEn ? "### Environment" : "### Система");
            body.AppendLine($"- NakClean: {appVersion} ({(UpdateService.CanSelfUpdate ? "Portable" : "Standard")})");
            if (!string.IsNullOrWhiteSpace(osInfo)) body.AppendLine($"- OS: {osInfo}");
            if (!string.IsNullOrWhiteSpace(cpu)) body.AppendLine($"- CPU: {cpu}");
            if (!string.IsNullOrWhiteSpace(ram)) body.AppendLine($"- RAM: {ram}");
            string gpuLine = string.Join(", ", gpus.Where(g => !string.IsNullOrWhiteSpace(g)));
            if (gpuLine.Length > 0) body.AppendLine($"- GPU: {gpuLine}");
            if (reportCreated)
            {
                body.AppendLine();
                body.AppendLine(isEn
                    ? "_Drag & drop the generated NakClean-report-*.zip from your Desktop here._"
                    : "_Перетащите сюда собранный файл NakClean-report-*.zip с рабочего стола._");
            }
        }
        else
        {
            body.AppendLine(isEn ? "### Idea / suggestion" : "### Идея / предложение");
            body.AppendLine(note.Length > 0 ? Clamp(note, 1100) : (isEn ? "_Describe the feature or app to add_" : "_Опишите новую функцию или программу для каталога_"));
            body.AppendLine();
            body.AppendLine($"_NakClean {appVersion}_");
        }

        return $"{GithubIssuesBaseUrl}?labels={Uri.EscapeDataString(label)}" +
               $"&title={Uri.EscapeDataString(title)}" +
               $"&body={Uri.EscapeDataString(Clamp(body.ToString().TrimEnd(), 1350))}";
    }

    public static string BuildTelegramDraft(
        bool isBug,
        string userNote,
        string appVersion,
        string osInfo,
        string cpu,
        string ram,
        IEnumerable<string> gpus,
        bool isEn)
    {
        string note = (userNote ?? "").Trim();
        var sb = new StringBuilder();
        string tag = isBug ? (isEn ? "[Bug]" : "[Ошибка]") : (isEn ? "[Idea]" : "[Идея]");
        sb.AppendLine($"{tag} NakClean {appVersion}");
        if (note.Length > 0)
        {
            sb.AppendLine();
            sb.AppendLine(note);
        }
        if (isBug)
        {
            var sys = new List<string>();
            if (!string.IsNullOrWhiteSpace(osInfo)) sys.Add(osInfo);
            if (!string.IsNullOrWhiteSpace(cpu)) sys.Add(cpu);
            if (!string.IsNullOrWhiteSpace(ram)) sys.Add(ram);
            string gpuLine = string.Join(", ", gpus.Where(g => !string.IsNullOrWhiteSpace(g)));
            if (gpuLine.Length > 0) sys.Add(gpuLine);
            if (sys.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine(string.Join(" | ", sys));
            }
        }
        return sb.ToString().Trim();
    }

    private static string BuildReportText(
        string userNote,
        string appVersion,
        string osInfo,
        string cpu,
        string ram,
        IEnumerable<string> gpus,
        string language,
        bool hasLog)
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== NakClean Diagnostic Report ===");
        sb.AppendLine($"Created (local): {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Created (UTC):   {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"App Version:     {appVersion}");
        sb.AppendLine($"Build Mode:      {(UpdateService.CanSelfUpdate ? "Portable (single-file)" : "Standard")}");
        sb.AppendLine($"UI Language:     {language}");
        sb.AppendLine($"Administrator:   {(IsAdministrator() ? "Yes" : "No")}");
        sb.AppendLine($".NET Runtime:    {Environment.Version}");
        sb.AppendLine($"OS:              {(string.IsNullOrWhiteSpace(osInfo) ? Environment.OSVersion.VersionString : osInfo)}");
        sb.AppendLine($"OS Arch:         {(Environment.Is64BitOperatingSystem ? "x64" : "x86")}");
        if (!string.IsNullOrWhiteSpace(cpu)) sb.AppendLine($"CPU:             {cpu}");
        if (!string.IsNullOrWhiteSpace(ram)) sb.AppendLine($"RAM:             {ram}");
        string gpuLine = string.Join("; ", gpus.Where(g => !string.IsNullOrWhiteSpace(g)));
        if (gpuLine.Length > 0) sb.AppendLine($"GPU:             {gpuLine}");
        sb.AppendLine($"Error Log:       {(hasLog ? "included (nakclean-errors.log)" : "empty (no recorded errors)")}");

        string note = (userNote ?? "").Trim();
        sb.AppendLine();
        sb.AppendLine("=== User Description ===");
        sb.AppendLine(note.Length > 0 ? note : "(not provided)");
        return sb.ToString();
    }

    private static void WriteUtf8Entry(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var sw = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        sw.Write(content);
    }

    private static string? TryReadSharedText(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return sr.ReadToEnd();
        }
        catch
        {
            return null;
        }
    }

    private static bool IsAdministrator()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static string ExtractFirstLine(string text, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        int nl = text.IndexOfAny(['\r', '\n']);
        string line = (nl >= 0 ? text[..nl] : text).Trim();
        return Clamp(line, maxLen);
    }

    private static string Clamp(string s, int maxLen)
        => s.Length <= maxLen ? s : s[..(maxLen - 1)] + "…";
}
