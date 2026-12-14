using System.IO;
using System.Text.Json;

namespace NakClean.Services;

/// <summary>Настройки между запусками (язык, тема). JSON в %AppData%\NakClean.</summary>
public sealed class AppSettings
{
    public string Language { get; set; } = "ru";
    public string Theme { get; set; } = "dark";

    // версия при прошлом запуске - чтобы после обновления показать «Что нового»
    public string LastVersion { get; set; } = "";

    // приветственное уведомление во вкладке «Установка программ» уже показано
    public bool InstallIntroSeen { get; set; }

    // последний выставленный лимит заряда батареи ноутбука (ASUS: 60 / 80 / 100; 0 - не задавался)
    public int BatteryLimitPercent { get; set; }

    // встроенные приложения Windows, удалённые через NakClean (чтобы оставалась кнопка «Вернуть из Store»)
    public List<string> RemovedBuiltinApps { get; set; } = new();

    private static string PathFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "NakClean", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(PathFile))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(PathFile)) ?? FirstRun();
        }
        catch { }
        return FirstRun();
    }

    // первый запуск: язык как у интерфейса Windows (русская Windows - русский, любая другая - английский)
    private static AppSettings FirstRun() => new() { Language = DetectLanguage() };

    public static string DetectLanguage()
        => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru" ? "ru" : "en";

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathFile)!);
            File.WriteAllText(PathFile, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
