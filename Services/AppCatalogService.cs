using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NakClean.Services;

/// <summary>Одна программа в каталоге установки через Winget.</summary>
public sealed record CatalogApp(
    string Id,
    string Name,
    string CategoryKey,
    string IconKey,
    string DescRu,
    string DescEn,
    string Url,
    string[] RegistryNames);

/// <summary>Программа, найденная на текущем ПК и доступная в Winget (для подвкладки «С этого ПК»).</summary>
public sealed record PcWingetApp(string Id, string Name, string Version, string? IconKey, string? Url);

/// <summary>Результат онлайн-поиска по всей базе Winget.</summary>
public sealed record WingetSearchHit(string Id, string Name, string Version);

/// <summary>Запись при импорте набора программ из файла.</summary>
public sealed record ImportedApp(string Id, string Name);

public enum WingetOpStatus { Ok, AlreadyInstalled, NotInstalled, Cancelled, Failed }

public sealed record WingetOpResult(WingetOpStatus Status, int ExitCode, string Detail = "");

/// <summary>
/// Каталог популярных программ и работа с Microsoft Winget:
/// проверка наличия, точное определение установленных (реестр + Winget),
/// сканирование программ с этого ПК для переноса, онлайн-поиск по всей базе Winget,
/// установка/удаление и экспорт/импорт набора.
/// </summary>
public static class AppCatalogService
{
    public const string WingetDownloadUrl = "https://aka.ms/getwinget";

    // Коды возврата Winget (HRESULT):
    private const int CodeNoApplicableUpgrade = unchecked((int)0x8A15002B);
    private const int CodeAlreadyInstalled = unchecked((int)0x8A150061);
    private const int CodeNotFound = unchecked((int)0x8A150014);
    private const int CodeHashMismatch = unchecked((int)0x8A150010);
    private const int CodeDownloadFailed = unchecked((int)0x8A150011);
    private const int CodeNoNetwork = unchecked((int)0x8A150026);
    private const int CodeAppRunning = unchecked((int)0x8A150030);

    public static readonly string[] CategoryOrder =
    {
        "ic_browsers", "ic_comm", "ic_net", "ic_media", "ic_games", "ic_utils", "ic_system", "ic_work"
    };

    // Внутренние системные пакеты, которые не имеет смысла переносить в пользовательский набор
    private static readonly string[] IgnoredPcPrefixes =
    {
        "Microsoft.UI.Xaml", "Microsoft.VCLibs", "Microsoft.WindowsAppRuntime",
        "Microsoft.NET.Native", "Microsoft.Services.Store", "Microsoft.DesktopAppInstaller", "Microsoft.AppInstaller",
        "Microsoft.EdgeWebView2", "Microsoft.WebMediaExtensions", "Microsoft.HEIFImageExtension",
        "Microsoft.VP9VideoExtensions", "Microsoft.WebpImageExtension", "Microsoft.RawImageExtension",
        "Microsoft.AV1VideoExtension", "Microsoft.HEVCVideoExtension", "Microsoft.MPEG2VideoExtension",
        "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.SecHealthUI",
        "Microsoft.XboxIdentityProvider", "Microsoft.GamingServices", "Microsoft.UpdateHealthTools",
    };

    public static IReadOnlyList<CatalogApp> BuildCatalog() => new CatalogApp[]
    {
        // ---- Браузеры (обычные, приватные и антидетект) ----
        new("Google.Chrome", "Google Chrome", "ic_browsers", "chrome",
            "Популярный веб-браузер от Google", "Popular web browser by Google", "https://www.google.com/chrome/",
            new[] { "Google Chrome" }),
        new("Mozilla.Firefox", "Mozilla Firefox", "ic_browsers", "firefox",
            "Быстрый и приватный браузер", "Fast and privacy-focused browser", "https://www.mozilla.org/firefox/",
            new[] { "Mozilla Firefox" }),
        new("Yandex.Browser", "Яндекс Браузер", "ic_browsers", "yandex",
            "Браузер с защитой и сервисами Яндекса", "Browser with Yandex services and protection", "https://browser.yandex.ru/",
            new[] { "Яндекс Браузер", "Yandex Browser", "Yandex" }),
        new("Brave.Brave", "Brave", "ic_browsers", "brave",
            "Браузер со встроенной блокировкой рекламы", "Browser with built-in ad blocker", "https://brave.com/",
            new[] { "Brave" }),
        new("Opera.Opera", "Opera", "ic_browsers", "opera",
            "Браузер с боковой панелью и инструментами", "Browser with sidebar and built-in tools", "https://www.opera.com/",
            new[] { "Opera Stable", "Opera Browser", "Opera" }),
        new("Opera.OperaGX", "Opera GX", "ic_browsers", "operagx",
            "Игровой браузер с ограничением ОЗУ и ЦП", "Gaming browser with RAM and CPU limiters", "https://www.opera.com/gx",
            new[] { "Opera GX" }),
        new("Vivaldi.Vivaldi", "Vivaldi", "ic_browsers", "vivaldi",
            "Гибко настраиваемый браузер для профи", "Highly customizable power-user browser", "https://vivaldi.com/",
            new[] { "Vivaldi" }),
        new("Zen-Team.Zen-Browser", "Zen Browser", "ic_browsers", "zen",
            "Современный быстрый браузер на движке Firefox", "Modern fast Firefox-based browser", "https://zen-browser.app/",
            new[] { "Zen Browser", "Zen" }),
        new("MullvadVPN.MullvadBrowser", "Mullvad Browser", "ic_browsers", "mullvad",
            "Приватный браузер с защитой от отпечатков (от команды Tor)", "Privacy browser with anti-fingerprinting by Tor team", "https://mullvad.net/browser",
            new[] { "Mullvad Browser" }),
        new("LibreWolf.LibreWolf", "LibreWolf", "ic_browsers", "librewolf",
            "Очищенный Firefox без телеметрии и слежки", "Privacy-hardened Firefox without telemetry", "https://librewolf.net/",
            new[] { "LibreWolf" }),
        new("TorProject.TorBrowser", "Tor Browser", "ic_browsers", "tor",
            "Анонимный браузер для сети Tor", "Anonymous browser over the Tor network", "https://www.torproject.org/",
            new[] { "Tor Browser" }),
        new("AdsPower.AdsPower", "AdsPower", "ic_browsers", "adspower",
            "Антидетект-браузер для работы с профилями", "Antidetect browser for multi-profile management", "https://www.adspower.com/",
            new[] { "AdsPower" }),
        new("Gologin.Gologin", "GoLogin", "ic_browsers", "gologin",
            "Антидетект-браузер с подменой отпечатков", "Antidetect browser with fingerprint profiles", "https://gologin.com/",
            new[] { "GoLogin", "Gologin" }),

        // ---- Общение ----
        new("Telegram.TelegramDesktop", "Telegram Desktop", "ic_comm", "telegram",
            "Быстрый и удобный мессенджер", "Fast cloud desktop messenger", "https://desktop.telegram.org/",
            new[] { "Telegram Desktop", "Telegram" }),
        new("Discord.Discord", "Discord", "ic_comm", "discord",
            "Голосовой и текстовый чат для игр", "Voice and text chat for gaming", "https://discord.com/",
            new[] { "Discord" }),
        new("Zoom.Zoom", "Zoom", "ic_comm", "zoom",
            "Видеозвонки и онлайн-встречи", "Video meetings and conferencing", "https://zoom.us/",
            new[] { "Zoom Workplace", "Zoom" }),
        new("Microsoft.Teams", "Microsoft Teams", "ic_comm", "teams",
            "Рабочие чаты и видеоконференции", "Team chat and video conferencing", "https://www.microsoft.com/microsoft-teams/",
            new[] { "Microsoft Teams" }),

        // ---- Сеть и VPN ----
        new("AmneziaVPN.AmneziaVPN", "AmneziaVPN", "ic_net", "amnezia",
            "Клиент для собственного защищённого VPN", "Self-hosted private VPN client", "https://amnezia.org/",
            new[] { "AmneziaVPN" }),
        new("WireGuard.WireGuard", "WireGuard", "ic_net", "wireguard",
            "Лёгкий и быстрый VPN-клиент", "Fast lightweight VPN tunnel client", "https://www.wireguard.com/",
            new[] { "WireGuard" }),
        new("Famatech.RadminVPN", "Radmin VPN", "ic_net", "radminvpn",
            "Локальная сеть через интернет для игр", "Virtual LAN for gaming with friends", "https://www.radmin-vpn.com/",
            new[] { "Radmin VPN" }),
        new("WiresharkFoundation.Wireshark", "Wireshark", "ic_net", "wireshark",
            "Анализатор сетевого трафика и пакетов", "Network protocol and packet analyzer", "https://www.wireshark.org/",
            new[] { "Wireshark" }),

        // ---- Медиа ----
        new("VideoLAN.VLC", "VLC Media Player", "ic_media", "vlc",
            "Плеер для любых видео и аудио", "Media player for any video and audio", "https://www.videolan.org/vlc/",
            new[] { "VLC media player" }),
        new("Daum.PotPlayer", "PotPlayer", "ic_media", "potplayer",
            "Мощный видеоплеер с тонкими настройками", "Feature-rich video player", "https://potplayer.tv/",
            new[] { "PotPlayer" }),
        new("AIMP.AIMP", "AIMP", "ic_media", "aimp",
            "Лёгкий музыкальный плеер с эквалайзером", "Lightweight audio player with equalizer", "https://www.aimp.ru/",
            new[] { "AIMP" }),
        new("Spotify.Spotify", "Spotify", "ic_media", "spotify",
            "Стриминг музыки и подкастов", "Music and podcast streaming app", "https://www.spotify.com/",
            new[] { "Spotify" }),
        new("ByteDance.CapCut", "CapCut", "ic_media", "capcut",
            "Удобный видеоредактор с эффектами", "Popular video editor with effects", "https://www.capcut.com/",
            new[] { "CapCut" }),
        new("OBSProject.OBSStudio", "OBS Studio", "ic_media", "obs",
            "Запись экрана и проведение стримов", "Screen recording and live streaming", "https://obsproject.com/",
            new[] { "OBS Studio" }),
        new("ShareX.ShareX", "ShareX", "ic_media", "sharex",
            "Скриншоты и запись области экрана", "Screenshots and screen capture tool", "https://getsharex.com/",
            new[] { "ShareX" }),
        new("dotPDN.PaintDotNet", "Paint.NET", "ic_media", "paintdotnet",
            "Быстрый редактор фото и изображений", "Fast image and photo editor", "https://www.getpaint.net/",
            new[] { "paint.net" }),
        new("GIMP.GIMP", "GIMP", "ic_media", "gimp",
            "Бесплатный редактор графики и фото", "Free open-source image editor", "https://www.gimp.org/",
            new[] { "GIMP" }),
        new("KDE.Krita", "Krita", "ic_media", "krita",
            "Профессиональная программа для рисования", "Digital painting and illustration app", "https://krita.org/",
            new[] { "Krita" }),
        new("BlenderFoundation.Blender", "Blender", "ic_media", "blender",
            "3D-моделирование, анимация и рендер", "3D modeling, animation and rendering", "https://www.blender.org/",
            new[] { "Blender" }),
        new("IrfanSkiljan.IrfanView", "IrfanView", "ic_media", "irfanview",
            "Мгновенный просмотр и конвертер фото", "Fast image viewer and converter", "https://www.irfanview.com/",
            new[] { "IrfanView" }),
        new("DuongDieuPhap.ImageGlass", "ImageGlass", "ic_media", "imageglass",
            "Современный красивый просмотрщик фото", "Modern lightweight image viewer", "https://imageglass.org/",
            new[] { "ImageGlass" }),
        new("Audacity.Audacity", "Audacity", "ic_media", "audacity",
            "Запись и монтаж звуковых дорожек", "Free audio recorder and editor", "https://www.audacityteam.org/",
            new[] { "Audacity" }),
        new("CodecGuide.K-LiteCodecPack.Full", "K-Lite Codec Pack", "ic_media", "klite",
            "Набор кодеков для любых видеоформатов", "Video and audio codecs pack", "https://codecguide.com/",
            new[] { "K-Lite Codec Pack" }),

        // ---- Игры и лаунчеры ----
        new("Valve.Steam", "Steam", "ic_games", "steam",
            "Главная игровая платформа и магазин", "Main PC gaming platform and store", "https://store.steampowered.com/",
            new[] { "Steam" }),
        new("EpicGames.EpicGamesLauncher", "Epic Games Launcher", "ic_games", "epicgames",
            "Магазин игр и раздачи от Epic Games", "Epic Games store and launcher", "https://store.epicgames.com/",
            new[] { "Epic Games Launcher" }),
        new("ElectronicArts.EADesktop", "EA App", "ic_games", "ea",
            "Лаунчер игр Electronic Arts", "Electronic Arts games launcher", "https://www.ea.com/ea-app",
            new[] { "EA app", "EA Desktop" }),
        new("Blizzard.BattleNet", "Battle.net", "ic_games", "battlenet",
            "Лаунчер игр Blizzard и Activision", "Blizzard and Activision launcher", "https://www.battle.net/",
            new[] { "Battle.net" }),
        new("Ubisoft.Connect", "Ubisoft Connect", "ic_games", "ubisoft",
            "Лаунчер игр Ubisoft", "Ubisoft games launcher", "https://www.ubisoft.com/ubisoft-connect",
            new[] { "Ubisoft Connect", "Uplay" }),
        new("GOG.Galaxy", "GOG Galaxy", "ic_games", "gog",
            "Игры без DRM и единая библиотека", "DRM-free games and unified library", "https://www.gog.com/galaxy",
            new[] { "GOG GALAXY" }),
        new("Mojang.MinecraftLauncher", "Minecraft Launcher", "ic_games", "minecraft",
            "Официальный лаунчер Minecraft", "Official Minecraft launcher", "https://www.minecraft.net/",
            new[] { "Minecraft Launcher" }),
        new("PrismLauncher.PrismLauncher", "Prism Launcher", "ic_games", "prism",
            "Удобный лаунчер сборок и модов Minecraft", "Custom launcher for Minecraft mods", "https://prismlauncher.org/",
            new[] { "Prism Launcher" }),

        // ---- Утилиты ----
        new("7zip.7zip", "7-Zip", "ic_utils", "7zip",
            "Лёгкий и быстрый бесплатный архиватор", "Fast lightweight file archiver", "https://www.7-zip.org/",
            new[] { "7-Zip" }),
        new("RARLab.WinRAR", "WinRAR", "ic_utils", "winrar",
            "Классический архиватор для RAR и ZIP", "Classic RAR and ZIP archiver", "https://www.win-rar.com/",
            new[] { "WinRAR" }),
        new("Henry++.MemReduct", "Mem Reduct", "ic_utils", "memreduct",
            "Очистка кэша оперативной памяти", "System memory cache cleaner", "https://www.henrypp.org/product/memreduct",
            new[] { "Mem Reduct" }),
        new("qBittorrent.qBittorrent", "qBittorrent", "ic_utils", "qbittorrent",
            "Торрент-клиент без рекламы", "Ad-free open-source torrent client", "https://www.qbittorrent.org/",
            new[] { "qBittorrent" }),
        new("Notepad++.Notepad++", "Notepad++", "ic_utils", "notepadpp",
            "Быстрый текстовый редактор и блокнот", "Fast advanced text and code editor", "https://notepad-plus-plus.org/",
            new[] { "Notepad++" }),
        new("Rufus.Rufus", "Rufus", "ic_utils", "rufus",
            "Создание загрузочных флешек Windows", "Create bootable USB drives", "https://rufus.ie/",
            new[] { "Rufus" }),
        new("Microsoft.PowerToys", "PowerToys", "ic_utils", "powertoys",
            "Набор полезных утилит от Microsoft", "Microsoft power-user utilities suite", "https://learn.microsoft.com/windows/powertoys/",
            new[] { "PowerToys" }),
        new("CharlesMilette.TranslucentTB", "TranslucentTB", "ic_utils", "translucenttb",
            "Прозрачная и стильная панель задач Windows", "Transparent Windows taskbar utility", "https://github.com/TranslucentTB/TranslucentTB",
            new[] { "TranslucentTB" }),
        new("Flameshot.Flameshot", "Flameshot", "ic_utils", "flameshot",
            "Быстрые скриншоты со стрелками и текстом", "Fast screenshots with annotations", "https://flameshot.org/",
            new[] { "Flameshot" }),
        new("Bitwarden.Bitwarden", "Bitwarden", "ic_utils", "bitwarden",
            "Открытый менеджер паролей с синхронизацией", "Open-source cloud password manager", "https://bitwarden.com/",
            new[] { "Bitwarden" }),
        new("KeePassXCTeam.KeePassXC", "KeePassXC", "ic_utils", "keepassxc",
            "Локальный офлайн-менеджер паролей", "Offline local password manager", "https://keepassxc.org/",
            new[] { "KeePassXC" }),
        new("AnyDesk.AnyDesk", "AnyDesk", "ic_utils", "anydesk",
            "Быстрый удалённый доступ к рабочему столу", "Fast remote desktop access", "https://anydesk.com/",
            new[] { "AnyDesk" }),
        new("Guru3D.Afterburner", "MSI Afterburner", "ic_utils", "afterburner",
            "Мониторинг FPS, температур и разгон GPU", "FPS overlay, monitoring and GPU tuning", "https://www.msi.com/Landing/afterburner/graphics-cards",
            new[] { "MSI Afterburner" }),
        new("Rem0o.FanControl", "Fan Control", "ic_utils", "fancontrol",
            "Гибкое управление вентиляторами ПК", "Custom PC fan curve controller", "https://getfancontrol.com/",
            new[] { "Fan Control", "FanControl" }),
        new("Wagnardsoft.DisplayDriverUninstaller", "DDU", "ic_utils", "ddu",
            "Чистое удаление драйверов видеокарты", "Clean display driver uninstaller", "https://www.wagnardsoft.com/",
            new[] { "Display Driver Uninstaller" }),
        new("CPUID.CPU-Z", "CPU-Z", "ic_utils", "cpuz",
            "Подробная информация о процессоре и ОЗУ", "Detailed CPU, board and RAM info", "https://www.cpuid.com/softwares/cpu-z.html",
            new[] { "CPUID CPU-Z", "CPU-Z" }),
        new("TechPowerUp.GPU-Z", "GPU-Z", "ic_utils", "gpuz",
            "Подробные датчики и данные видеокарты", "Detailed graphics card info and sensors", "https://www.techpowerup.com/gpuz/",
            new[] { "TechPowerUp GPU-Z", "GPU-Z" }),
        new("REALiX.HWiNFO", "HWiNFO", "ic_utils", "hwinfo",
            "Глубокий мониторинг всех датчиков ПК", "Comprehensive hardware sensor monitoring", "https://www.hwinfo.com/",
            new[] { "HWiNFO" }),

        // ---- Система и библиотеки ----
        new("Microsoft.VCRedist.2015+.x64", "Visual C++ (x64)", "ic_system", "vcredist",
            "Библиотеки для запуска игр и программ (64-бит)", "C++ runtime libraries for apps and games (64-bit)", "https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist",
            new[] { "Microsoft Visual C++ 2015-2022 Redistributable (x64)", "Microsoft Visual C++ v14 Redistributable (x64)" }),
        new("Microsoft.VCRedist.2015+.x86", "Visual C++ (x86)", "ic_system", "vcredist",
            "Библиотеки для старых игр и программ (32-бит)", "C++ runtime libraries for older apps (32-bit)", "https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist",
            new[] { "Microsoft Visual C++ 2015-2022 Redistributable (x86)", "Microsoft Visual C++ v14 Redistributable (x86)" }),
        new("Microsoft.DotNet.DesktopRuntime.8", ".NET 8 Desktop", "ic_system", "dotnet",
            "Среда выполнения для программ на .NET 8", "Runtime required by .NET 8 apps", "https://dotnet.microsoft.com/download/dotnet/8.0",
            new[] { "Microsoft Windows Desktop Runtime - 8.", "Microsoft Windows Desktop Runtime 8." }),
        new("Microsoft.DotNet.DesktopRuntime.10", ".NET 10 Desktop", "ic_system", "dotnet",
            "Среда выполнения для новых программ на .NET 10", "Runtime required by .NET 10 apps", "https://dotnet.microsoft.com/download/dotnet/10.0",
            new[] { "Microsoft Windows Desktop Runtime - 10.", "Microsoft Windows Desktop Runtime 10." }),
        new("Microsoft.DirectX", "DirectX Runtime", "ic_system", "directx",
            "Компоненты DirectX для классических игр", "Legacy DirectX components for older games", "https://www.microsoft.com/download/details.aspx?id=35",
            new[] { "DirectX" }),

        // ---- Учёба и работа ----
        new("TheDocumentFoundation.LibreOffice", "LibreOffice", "ic_work", "libreoffice",
            "Бесплатный офисный пакет (документы, таблицы)", "Free office suite for docs and sheets", "https://www.libreoffice.org/",
            new[] { "LibreOffice" }),
        new("SumatraPDF.SumatraPDF", "SumatraPDF", "ic_work", "sumatrapdf",
            "Мгновенная читалка PDF, DJVU и книг", "Instant reader for PDF, DJVU and eBooks", "https://www.sumatrapdfreader.org/",
            new[] { "SumatraPDF" }),
        new("Obsidian.Obsidian", "Obsidian", "ic_work", "obsidian",
            "Локальные заметки и база знаний", "Private local notes and knowledge base", "https://obsidian.md/",
            new[] { "Obsidian" }),
        new("Notion.Notion", "Notion", "ic_work", "notion",
            "Заметки, задачи и учебные проекты", "Workspace for notes, tasks and docs", "https://www.notion.so/",
            new[] { "Notion" }),
        new("OpenAI.ChatGPT", "ChatGPT", "ic_work", "chatgpt",
            "Официальное приложение ChatGPT для Windows", "Official ChatGPT desktop app for Windows", "https://chatgpt.com/download",
            new[] { "ChatGPT" }),
        new("Microsoft.VisualStudioCode", "Visual Studio Code", "ic_work", "vscode",
            "Популярный редактор кода от Microsoft", "Popular code editor by Microsoft", "https://code.visualstudio.com/",
            new[] { "Microsoft Visual Studio Code" }),
        new("JetBrains.PyCharm", "PyCharm", "ic_work", "pycharm",
            "Среда разработки для Python от JetBrains", "Python IDE by JetBrains", "https://www.jetbrains.com/pycharm/",
            new[] { "PyCharm" }),
        new("JetBrains.IntelliJIDEA", "IntelliJ IDEA", "ic_work", "intellij",
            "Среда разработки для Java и Kotlin", "Java and Kotlin IDE by JetBrains", "https://www.jetbrains.com/idea/",
            new[] { "IntelliJ IDEA" }),
        new("Git.Git", "Git", "ic_work", "git",
            "Система контроля версий для разработки", "Version control system for development", "https://git-scm.com/",
            new[] { "Git" }),
        new("Python.Python.3.13", "Python 3.13", "ic_work", "python",
            "Язык программирования для учёбы и скриптов", "Programming language for study and scripts", "https://www.python.org/",
            new[] { "Python 3.13" }),
        new("Oracle.VirtualBox", "VirtualBox", "ic_work", "virtualbox",
            "Виртуальные машины для тестов и других ОС", "Virtual machines for testing other OSes", "https://www.virtualbox.org/",
            new[] { "Oracle VirtualBox", "Oracle VM VirtualBox" }),
    };

    /// <summary>Ищет winget.exe в стандартных папках (важно при запуске от админа).</summary>
    public static string FindWingetExe()
    {
        string alias = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", "winget.exe");
        if (File.Exists(alias)) return alias;

        try
        {
            string appsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
            if (Directory.Exists(appsDir))
            {
                var found = Directory.EnumerateDirectories(appsDir, "Microsoft.DesktopAppInstaller_*_x64__8wekyb3d8bbwe")
                    .OrderByDescending(d => d)
                    .Select(d => Path.Combine(d, "winget.exe"))
                    .FirstOrDefault(File.Exists);
                if (found is not null) return found;
            }
        }
        catch { }

        return "winget.exe";
    }

    /// <summary>Проверяет наличие Winget и возвращает его версию.</summary>
    public static async Task<(bool Available, string? Version)> CheckWingetAsync(CancellationToken ct = default)
    {
        var (code, stdout, _) = await RunWingetAsync("--version", TimeSpan.FromSeconds(10), ct);
        if (code != 0) return (false, null);
        string ver = stdout.Trim().Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";
        return (ver.Length > 0, ver.Length > 0 ? ver : null);
    }

    /// <summary>Мгновенно проверяет установленные программы каталога через реестр Windows.</summary>
    public static Dictionary<string, string> MatchCatalogByRegistry(IReadOnlyList<CatalogApp> catalog)
    {
        var matched = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        List<Models.InstalledApp> regApps;
        try { regApps = InstalledAppsService.GetRegistryApps(); }
        catch { return matched; }

        foreach (var app in catalog)
        {
            foreach (var r in regApps)
            {
                if (MatchesAnyPattern(r.Name, app.RegistryNames, app.Id))
                {
                    matched[app.Id] = r.Version ?? "";
                    break;
                }
            }
        }
        return matched;
    }

    private static bool MatchesAnyPattern(string displayName, string[] patterns, string appId)
    {
        if (string.IsNullOrWhiteSpace(displayName)) return false;
        string d = displayName.Trim();

        if (appId == "Opera.Opera" && d.Contains("GX", StringComparison.OrdinalIgnoreCase))
            return false;

        foreach (var p in patterns)
        {
            if (p.EndsWith('.'))
            {
                if (d.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return true;
                continue;
            }
            if (d.Equals(p, StringComparison.OrdinalIgnoreCase)) return true;
            if (d.StartsWith(p, StringComparison.OrdinalIgnoreCase) && d.Length > p.Length)
            {
                char next = d[p.Length];
                if (next is ' ' or '-' or '(' or '/' or '_' or '.') return true;
            }
        }
        return false;
    }

    private static readonly Regex IdTokenRx = new(@"^[A-Za-z0-9_+][A-Za-z0-9_.+-]*\.[A-Za-z0-9_.+-]+$", RegexOptions.Compiled);

    /// <summary>
    /// Сканирует установленные программы с Winget ID (реестр + winget list --source winget).
    /// </summary>
    public static async Task<(HashSet<string> CatalogInstalled, List<PcWingetApp> PcApps)> ScanInstalledAsync(
        IReadOnlyList<CatalogApp> catalog, CancellationToken ct = default)
    {
        var byId = catalog.ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);
        var catalogInstalled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pcMap = new Dictionary<string, PcWingetApp>(StringComparer.OrdinalIgnoreCase);

        var regMatched = await Task.Run(() => MatchCatalogByRegistry(catalog), ct);
        foreach (var (id, ver) in regMatched)
        {
            catalogInstalled.Add(id);
            if (byId.TryGetValue(id, out var c))
                pcMap[id] = new PcWingetApp(c.Id, c.Name, ver, c.IconKey, c.Url);
        }

        var (code, stdout, _) = await RunWingetAsync(
            "list --source winget --accept-source-agreements --disable-interactivity",
            TimeSpan.FromSeconds(35), ct);

        if (code == 0 && !string.IsNullOrEmpty(stdout))
        {
            foreach (var (name, id, ver) in ParseWingetTable(stdout))
            {
                if (byId.TryGetValue(id, out var cat))
                {
                    catalogInstalled.Add(cat.Id);
                    pcMap[cat.Id] = new PcWingetApp(cat.Id, cat.Name, ver, cat.IconKey, cat.Url);
                    continue;
                }
                if (IsIgnoredPcPackage(id)) continue;
                if (!pcMap.ContainsKey(id))
                    pcMap[id] = new PcWingetApp(id, name, ver, null, null);
            }
        }

        var pcList = pcMap.Values
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return (catalogInstalled, pcList);
    }

    /// <summary>Онлайн-поиск программ по всей базе Microsoft Winget (до 15 результатов).</summary>
    public static async Task<List<WingetSearchHit>> SearchWingetAsync(string query, CancellationToken ct = default)
    {
        string clean = new string(query.Trim().Where(c => c >= ' ' && c != '"' && c != '\r' && c != '\n').ToArray());
        if (clean.Length < 2) return new();

        var (code, stdout, _) = await RunWingetAsync(
            $"search \"{clean}\" --source winget --accept-source-agreements --disable-interactivity -n 15",
            TimeSpan.FromSeconds(20), ct);

        var hits = new List<WingetSearchHit>();
        if (code != 0 || string.IsNullOrEmpty(stdout)) return hits;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, id, ver) in ParseWingetTable(stdout))
        {
            if (seen.Add(id))
                hits.Add(new WingetSearchHit(id, name, ver));
        }
        return hits;
    }

    private static IEnumerable<(string Name, string Id, string Version)> ParseWingetTable(string stdout)
    {
        bool afterHeader = false;
        foreach (string rawLine in stdout.Split('\n'))
        {
            string trimmed = rawLine.TrimEnd('\r').Trim();
            if (!afterHeader)
            {
                if (trimmed.StartsWith("----")) afterHeader = true;
                continue;
            }
            if (trimmed.Length < 4) continue;

            var cols = Regex.Split(trimmed, @"\s{2,}");
            string? id = null;
            int idIdx = -1;
            for (int i = 1; i < cols.Length; i++)
            {
                if (IdTokenRx.IsMatch(cols[i]))
                {
                    id = cols[i];
                    idIdx = i;
                    break;
                }
            }
            if (id is null) continue;

            string name = cols[0].Trim();
            string ver = idIdx + 1 < cols.Length ? CleanVersion(cols[idIdx + 1]) : "";
            yield return (name.Length > 0 ? name : id, id, ver);
        }
    }

    private static bool IsIgnoredPcPackage(string id)
        => IgnoredPcPrefixes.Any(p => id.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    private static string CleanVersion(string v)
    {
        v = v.Trim();
        return v.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ? "" : v;
    }

    /// <summary>Устанавливает пакет через Winget.</summary>
    public static async Task<WingetOpResult> InstallAsync(string id, bool silent, CancellationToken ct)
    {
        string mode = silent ? "--silent --disable-interactivity" : "--interactive";
        string args = $"install --id \"{id}\" --exact --source winget --accept-package-agreements --accept-source-agreements {mode}";
        var (code, stdout, stderr) = await RunWingetAsync(args, TimeSpan.FromMinutes(20), ct);
        if (ct.IsCancellationRequested) return new(WingetOpStatus.Cancelled, code);
        if (code == 0) return new(WingetOpStatus.Ok, 0);
        if (code is CodeNoApplicableUpgrade or CodeAlreadyInstalled) return new(WingetOpStatus.AlreadyInstalled, code);
        return new(WingetOpStatus.Failed, code, ExplainError(code, LastMeaningfulLine(stderr, stdout)));
    }

    /// <summary>Удаляет пакет через Winget.</summary>
    public static async Task<WingetOpResult> UninstallAsync(string id, bool silent, CancellationToken ct)
    {
        string mode = silent ? "--silent --disable-interactivity" : "--interactive";
        string args = $"uninstall --id \"{id}\" --exact --source winget --accept-source-agreements {mode}";
        var (code, stdout, stderr) = await RunWingetAsync(args, TimeSpan.FromMinutes(15), ct);
        if (ct.IsCancellationRequested) return new(WingetOpStatus.Cancelled, code);
        if (code == 0) return new(WingetOpStatus.Ok, 0);
        if (code == CodeNotFound) return new(WingetOpStatus.NotInstalled, code);
        return new(WingetOpStatus.Failed, code, ExplainError(code, LastMeaningfulLine(stderr, stdout)));
    }

    /// <summary>Понятное объяснение ошибки Winget (для всплывающего окна при клике на плашку «Ошибка»).</summary>
    public static string ExplainError(int code, string rawLine)
    {
        string low = rawLine.ToLowerInvariant();
        string hint;
        if (code is CodeDownloadFailed or CodeNoNetwork
            || low.Contains("download") || low.Contains("internet") || low.Contains("network")
            || low.Contains("connection") || low.Contains("timeout") || low.Contains("0x80072"))
            hint = Loc.I["ins_err_net"];
        else if (code == CodeHashMismatch || low.Contains("hash"))
            hint = Loc.I["ins_err_hash"];
        else if (code == CodeAppRunning || code == 1618 || low.Contains("running") || low.Contains("in use"))
            hint = Loc.I["ins_err_busy"];
        else if (code is 1602 or 1223)
            hint = Loc.I["ins_err_cancelled"];
        else
            hint = Loc.I["ins_err_generic"];

        string hex = $"0x{unchecked((uint)code):X8}";
        return string.IsNullOrEmpty(rawLine)
            ? $"{hint}\n\n{Loc.I["ins_err_code"]}: {hex}"
            : $"{hint}\n\n{rawLine}\n({Loc.I["ins_err_code"]}: {hex})";
    }

    // ---- Экспорт / импорт набора программ ----

    private sealed record ExportItem(string Id, string Name);
    private sealed record ExportDoc(string Source, List<ExportItem> Apps);

    public static void ExportList(string path, IEnumerable<(string Id, string Name)> items)
    {
        var list = items
            .GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ExportItem(g.First().Id, g.First().Name))
            .ToList();
        var doc = new ExportDoc("winget", list);
        string json = JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json, Encoding.UTF8);
    }

    public static List<ImportedApp> ImportList(string path)
    {
        string text = File.ReadAllText(path, Encoding.UTF8).Trim();
        var result = new List<ImportedApp>();

        if (text.StartsWith('{') || text.StartsWith('['))
        {
            using var jdoc = JsonDocument.Parse(text);
            JsonElement arr = jdoc.RootElement.ValueKind == JsonValueKind.Array
                ? jdoc.RootElement
                : (jdoc.RootElement.TryGetProperty("apps", out var a1) ? a1
                  : jdoc.RootElement.TryGetProperty("Apps", out var a2) ? a2 : default);

            if (arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var el in arr.EnumerateArray())
                {
                    if (el.ValueKind == JsonValueKind.String)
                    {
                        string id = el.GetString()?.Trim() ?? "";
                        if (id.Length > 0) result.Add(new ImportedApp(id, id));
                    }
                    else if (el.ValueKind == JsonValueKind.Object)
                    {
                        string id = (el.TryGetProperty("id", out var p1) ? p1.GetString()
                                  : el.TryGetProperty("Id", out var p2) ? p2.GetString() : "")?.Trim() ?? "";
                        string name = (el.TryGetProperty("name", out var n1) ? n1.GetString()
                                    : el.TryGetProperty("Name", out var n2) ? n2.GetString() : "")?.Trim() ?? "";
                        if (id.Length > 0) result.Add(new ImportedApp(id, name.Length > 0 ? name : id));
                    }
                }
                return result;
            }
        }

        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string id = line.Trim();
            if (id.Length > 0 && !id.StartsWith('#'))
                result.Add(new ImportedApp(id, id));
        }
        return result;
    }

    // ---- Запуск winget с безопасным одновременным чтением stdout и stderr ----

    private static async Task<(int Code, string Stdout, string Stderr)> RunWingetAsync(
        string args, TimeSpan timeout, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo(FindWingetExe(), args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            using var p = Process.Start(psi);
            if (p is null) return (-1, "", "");

            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            try
            {
                await p.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                return (-2, "", "");
            }

            string stdout = await outTask;
            string stderr = await errTask;
            return (p.ExitCode, stdout, stderr);
        }
        catch (Exception ex)
        {
            return (-1, "", ex.Message);
        }
    }

    private static string LastMeaningfulLine(string stderr, string stdout)
    {
        foreach (var src in new[] { stderr, stdout })
        {
            var line = src.Replace('\r', '\n')
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim())
                .LastOrDefault(s => s.Length > 3 && !s.All(c => c is '-' or '\\' or '|' or '/' or '█' or '▒' or ' '));
            if (!string.IsNullOrEmpty(line))
                return line.Length > 140 ? line[..140] + "…" : line;
        }
        return "";
    }
}
