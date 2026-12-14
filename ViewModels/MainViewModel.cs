using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reflection;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using NakClean.Models;
using NakClean.Services;

namespace NakClean.ViewModels;

public sealed partial class MainViewModel : ViewModelBase
{
    private readonly DispatcherTimer _timer;
    private CancellationTokenSource? _cts;

    public ObservableCollection<DiskVm> Disks { get; } = new();
    public ObservableCollection<CleanCategory> Categories { get; } = new();
    public ICollectionView CategoriesView { get; }
    public ObservableCollection<DiskHealthVm> DiskHealth { get; } = new();
    public ObservableCollection<HealthItem> Health { get; } = new();
    // Секции по категориям, разложенные по двум колонкам с балансом высоты.
    public ObservableCollection<HealthSection> HealthColLeft { get; } = new();
    public ObservableCollection<HealthSection> HealthColRight { get; } = new();
    public ObservableCollection<StartupEntryVm> StartupEntries { get; } = new();
    public ColumnSort StartupSort { get; }
    public ColumnSort TasksSort { get; }
    public ColumnSort ServicesSort { get; }
    public ColumnSort ContextSort { get; }
    public ObservableCollection<InstalledAppVm> Apps { get; } = new();
    public ICollectionView AppsView { get; }
    public ObservableCollection<RegScanOption> RegOptions { get; } = new();
    public ObservableCollection<RegistryIssueVm> RegIssues { get; } = new();
    public ICollectionView RegIssuesView { get; }
    public ObservableCollection<TaskEntryVm> Tasks { get; } = new();
    public ObservableCollection<ServiceEntryVm> Services { get; } = new();
    public ICollectionView ServicesView { get; }
    public ObservableCollection<ContextMenuEntryVm> ContextItems { get; } = new();
    public ObservableCollection<OptTweakVm> Tweaks { get; } = new();
    public ICollectionView TweaksView { get; }
    public ObservableCollection<DriveItemVm> Drives { get; } = new();
    public ObservableCollection<TreeRowVm> TreeRows { get; } = new();
    public ObservableCollection<ExtRowVm> Extensions { get; } = new();
    public ObservableCollection<MaintenanceTaskVm> MaintenanceTasks { get; } = new();
    public ObservableCollection<BootSlowVm> BootSlow { get; } = new();
    public ObservableCollection<ChangeEntryVm> ChangeLog { get; } = new();

    public RelayCommand ScanCommand { get; }
    public RelayCommand CleanCommand { get; }
    public RelayCommand ScanDeepCommand { get; }
    public RelayCommand CleanDeepCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand SelectNoneCommand { get; }
    public RelayCommand RunHealthCheckCommand { get; }
    public RelayCommand RefreshStartupCommand { get; }
    public RelayCommand EnableStartupCommand { get; }
    public RelayCommand DisableStartupCommand { get; }
    public RelayCommand DeleteStartupCommand { get; }
    public RelayCommand RefreshAppsCommand { get; }
    public RelayCommand UninstallCommand { get; }
    public RelayCommand RepairCommand { get; }
    public RelayCommand RenameCommand { get; }
    public RelayCommand RemoveEntryCommand { get; }
    public RelayCommand ScanRegistryCommand { get; }
    public RelayCommand FixRegistryCommand { get; }
    public RelayCommand RestoreBackupCommand { get; }
    public RelayCommand DeleteBackupCommand { get; }
    public RelayCommand OpenBackupFolderCommand { get; }
    public RelayCommand RefreshBackupsCommand { get; }
    public RelayCommand RefreshTasksCommand { get; }
    public RelayCommand EnableTaskCommand { get; }
    public RelayCommand DisableTaskCommand { get; }
    public RelayCommand DeleteTaskCommand { get; }
    public RelayCommand RefreshServicesCommand { get; }
    public RelayCommand EnableServiceCommand { get; }
    public RelayCommand DisableServiceCommand { get; }
    public RelayCommand RefreshContextCommand { get; }
    public RelayCommand EnableContextCommand { get; }
    public RelayCommand DisableContextCommand { get; }
    public RelayCommand DeleteContextCommand { get; }
    public RelayCommand ApplyOptCommand { get; }
    public RelayCommand RevertOptCommand { get; }
    public RelayCommand RefreshOptCommand { get; }
    public RelayCommand ApplyProfileCommand { get; }
    public RelayCommand RevertAllCommand { get; }
    public RelayCommand AnalyzeCommand { get; }
    public RelayCommand BrowseFolderCommand { get; }
    public RelayCommand MapUpCommand { get; }
    public RelayCommand ExportReportCommand { get; }
    public RelayCommand CheckUpdatesCommand { get; }
    public RelayCommand OpenReleaseCommand { get; }
    public RelayCommand ShowWhatsNewCommand { get; }
    public RelayCommand UpdateFromNotesCommand { get; }
    public RelayCommand CloseWhatsNewCommand { get; }
    public RelayCommand OpenWhatsNewPageCommand { get; }
    public RelayCommand ScanDeletedCommand { get; }
    public RelayCommand RecoverSelectedCommand { get; }
    public RelayCommand FindCopiesCommand { get; }
    public RelayCommand SelectCategoryCommand { get; }

    public MainViewModel()
    {
        foreach (var c in CleanEngine.BuildCategories())
        {
            c.PropertyChanged += OnCategoryChanged;
            Categories.Add(c);
        }

        CategoriesView = CollectionViewSource.GetDefaultView(Categories);
        CategoriesView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CleanCategory.GroupText)));

        ScanCommand = new RelayCommand(async () => await ScanAsync(), () => !IsBusy);
        CleanCommand = new RelayCommand(async () => await CleanAsync(), () => !IsBusy && SelectedBytes > 0);
        BuildDeepClean();
        ScanDeepCommand = new RelayCommand(async () => await ScanDeepAsync(), () => !DeepBusy);
        CleanDeepCommand = new RelayCommand(async () => await CleanDeepAsync(), () => !DeepBusy && DeepItems.Any(i => i.Selected && i.HasTraces));
        RefreshCommand = new RelayCommand(RefreshDisks, () => !IsBusy);
        SelectAllCommand = new RelayCommand(() => SetAll(true));
        SelectNoneCommand = new RelayCommand(() => SetAll(false));
        RunHealthCheckCommand = new RelayCommand(async () => await RunHealthCheckAsync(TimeSpan.Zero));
        RefreshStartupCommand = new RelayCommand(async () => await LoadStartupAsync());
        EnableStartupCommand = new RelayCommand(() => ToggleStartup(true), () => SelectedStartup != null);
        DisableStartupCommand = new RelayCommand(() => ToggleStartup(false), () => SelectedStartup != null);
        DeleteStartupCommand = new RelayCommand(DeleteStartup, () => SelectedStartup != null);
        RefreshAppsCommand = new RelayCommand(async () => await LoadAppsAsync());
        UninstallCommand = new RelayCommand(Uninstall, () => SelectedApp is { CanUninstall: true });
        RepairCommand = new RelayCommand(Repair, () => SelectedApp is { CanRepair: true });
        RenameCommand = new RelayCommand(RenameApp, () => SelectedApp != null);
        RemoveEntryCommand = new RelayCommand(RemoveAppEntry, () => SelectedApp != null);
        ScanRegistryCommand = new RelayCommand(async () => await ScanRegistryAsync(), () => !RegBusy);
        FixRegistryCommand = new RelayCommand(async () => await FixRegistryAsync(), () => !RegBusy && RegIssues.Count > 0);
        RestoreBackupCommand = new RelayCommand(async () => await RestoreBackupAsync(), () => SelectedBackup != null);
        DeleteBackupCommand = new RelayCommand(DeleteBackup, () => SelectedBackup != null);
        OpenBackupFolderCommand = new RelayCommand(OpenBackupFolder);
        RefreshBackupsCommand = new RelayCommand(RefreshBackups);


        AppsView = CollectionViewSource.GetDefaultView(Apps);
        AppsView.Filter = AppFilter;
        // дата установки и размер - первым кликом сначала новые и большие
        AppsSort = new ColumnSort(AppsView,
                ("name", "uc_program", nameof(InstalledAppVm.Name), false), ("pub", "uc_publisher", nameof(InstalledAppVm.Publisher), false),
                ("date", "uc_installed", nameof(InstalledAppVm.SortDate), true), ("size", "uc_size", nameof(InstalledAppVm.SortSize), true),
                ("ver", "uc_version", nameof(InstalledAppVm.Version), false))
            .Initial("name", false);

        foreach (var c in RegistryScanService.Categories)
            RegOptions.Add(new RegScanOption { Id = c.Id, Name = c.Name });
        RegIssuesView = CollectionViewSource.GetDefaultView(RegIssues);
        RegIssuesView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(RegistryIssueVm.Category)));

        RefreshTasksCommand = new RelayCommand(async () => await LoadTasksAsync());
        EnableTaskCommand = new RelayCommand(() => ToggleTask(true), () => SelectedTask != null);
        DisableTaskCommand = new RelayCommand(() => ToggleTask(false), () => SelectedTask != null);
        DeleteTaskCommand = new RelayCommand(DeleteTask, () => SelectedTask != null);
        RefreshServicesCommand = new RelayCommand(async () => await LoadServicesAsync());
        EnableServiceCommand = new RelayCommand(() => ToggleService(true), () => SelectedService != null);
        DisableServiceCommand = new RelayCommand(() => ToggleService(false), () => SelectedService != null);

        ServicesView = CollectionViewSource.GetDefaultView(Services);

        // сортировка кликом по заголовкам во вкладке «Запуск» («Вкл»: сначала «Да»)
        StartupSort = new ColumnSort(CollectionViewSource.GetDefaultView(StartupEntries),
            ("on", "c_on", nameof(StartupEntryVm.Enabled), true), ("name", "c_program", nameof(StartupEntryVm.Name), false),
            ("pub", "c_publisher", nameof(StartupEntryVm.Publisher), false), ("loc", "c_location", nameof(StartupEntryVm.LocationLabel), false),
            ("cmd", "c_command", nameof(StartupEntryVm.Command), false));
        TasksSort = new ColumnSort(CollectionViewSource.GetDefaultView(Tasks),
            ("on", "c_on", nameof(TaskEntryVm.Enabled), true), ("name", "c_name", nameof(TaskEntryVm.Name), false),
            ("author", "c_author", nameof(TaskEntryVm.Author), false), ("cmd", "c_command", nameof(TaskEntryVm.Command), false));
        ServicesSort = new ColumnSort(ServicesView,
            ("state", "c_state", nameof(ServiceEntryVm.StateText), false), ("name", "c_service", nameof(ServiceEntryVm.DisplayName), false),
            ("iname", "c_iname", nameof(ServiceEntryVm.Name), false), ("start", "c_start", nameof(ServiceEntryVm.StartModeText), false));
        ContextSort = new ColumnSort(CollectionViewSource.GetDefaultView(ContextItems),
            ("on", "c_on", nameof(ContextMenuEntryVm.Enabled), true), ("item", "c_menuitem", nameof(ContextMenuEntryVm.DisplayName), false),
            ("where", "c_where", nameof(ContextMenuEntryVm.Location), false), ("cmd", "c_command", nameof(ContextMenuEntryVm.Command), false));
        ServicesView.Filter = ServiceFilter;

        RefreshContextCommand = new RelayCommand(async () => await LoadContextAsync());
        EnableContextCommand = new RelayCommand(() => ToggleContext(true), () => SelectedContext != null);
        DisableContextCommand = new RelayCommand(() => ToggleContext(false), () => SelectedContext != null);
        DeleteContextCommand = new RelayCommand(DeleteContext, () => SelectedContext != null);

        ApplyOptCommand = new RelayCommand(async () => await ApplyOptAsync(true), () => !OptBusy);
        RevertOptCommand = new RelayCommand(async () => await ApplyOptAsync(false), () => !OptBusy);
        RefreshOptCommand = new RelayCommand(() => { foreach (var t in Tweaks) t.RefreshStatus(); });
        ApplyProfileCommand = new RelayCommand(p => SelectProfile(p as string));
        RevertAllCommand = new RelayCommand(async () => await RevertAllAsync(), () => !OptBusy && ChangeLog.Count > 0);
        ReloadChangeLog();
        InitDiagnostics();
        InitLeftovers();
        ExportReportCommand = new RelayCommand(ExportReport);
        CheckUpdatesCommand = new RelayCommand(async () => await CheckUpdatesAsync(true), () => !UpdateBusy);
        OpenReleaseCommand = new RelayCommand(OpenRelease, () => !UpdateBusy);
        ShowWhatsNewCommand = new RelayCommand(async () => await ShowWhatsNewAsync(true));
        UpdateFromNotesCommand = new RelayCommand(async () => await UpdateFromCardAsync(), () => !UpdateBusy);
        CloseWhatsNewCommand = new RelayCommand(() => ShowWhatsNew = false, () => !UpdateBusy);
        OpenWhatsNewPageCommand = new RelayCommand(OpenWhatsNewPage);
        ScanDeletedCommand = new RelayCommand(async () => await ScanDeletedAsync(), () => !RecoveryBusy);
        RecoverSelectedCommand = new RelayCommand(async () => await RecoverSelectedAsync(), () => !RecoveryBusy);
        FindCopiesCommand = new RelayCommand(async () => await FindCopiesAsync(), () => !RecoveryBusy);
        SelectCategoryCommand = new RelayCommand(p => SelectCategory(p as string ?? "all"));
        // размер и шанс - первым кликом сначала большие, имя - от А; по умолчанию - шанс
        RecColumns = new ColumnSort((key, desc) => { _recSort = key; _recDesc = desc; _ = ApplyRecoveryQueryAsync(0); },
                ("name", "fs_c_name", "", false), ("size", "fs_c_size", "", true), ("chance", "rec_c_chance", "", true))
            .Initial("chance", true);
        RecoveredView = CollectionViewSource.GetDefaultView(Recovered);
        RecoveredView.Filter = RecoveryFilter;
        BuildRecoveryDrives();

        foreach (var t in OptimizationService.BuildTweaks())
            Tweaks.Add(new OptTweakVm(t));
        TweaksView = CollectionViewSource.GetDefaultView(Tweaks);
        TweaksView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(OptTweakVm.Tier)));

        AnalyzeCommand = new RelayCommand(async () => await AnalyzeAsync(), () => !FilesBusy);
        BrowseFolderCommand = new RelayCommand(BrowseFolder, () => !FilesBusy);
        MapUpCommand = new RelayCommand(() => { if (MapRoot?.Parent is { } p) MapRoot = p; },
            () => MapRoot?.Parent != null);
        LoadDrives();
        InitSearch();
        InitInstallCatalog();
        InitFeedback();
        InitPrivacy();
        InitDuplicates();
        InitRestorePoints();
        InitPower();
        InitDebloat();
        InitNetwork();

        BuildMaintenanceTasks();

        // На старте грузим только то, что нужно для стартовой вкладки «Обзор».
        // Остальные вкладки - лениво при первом открытии (см. Ensure*), чтобы старт был быстрым.
        RefreshDisks();
        _ = LoadSystemInfoAsync();
        _ = CheckUpdatesAsync(false);   // тихая проверка обновлений в фоне
        UpdateService.CleanupOld();
        if (Environment.GetCommandLineArgs().Contains(UpdateService.UpdatedArg))
            ToastService.Ok(string.Format(Loc.I["upd_done"], AppVersionShort));
        // Loc шлёт два события на одну смену языка («Item[]» и «Lang») - перестраиваемся один раз
        Loc.I.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Loc.Lang)) OnLanguageChanged(); };
        Native.GetCpuUsage(); // первый замер-«нулёвка» для CPU

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => UpdateLiveStats();
        _timer.Start();
    }

    // ---------- Живой опрос: пауза, когда «Обзор» не виден / окно свёрнуто ----------
    private bool _liveActive = true;
    public bool IsLiveActive { get => _liveActive; private set => Set(ref _liveActive, value); }

    public void SetLiveActive(bool active)
    {
        if (active == _liveActive) return;
        IsLiveActive = active;
        if (active) { UpdateLiveStats(); _timer.Start(); }
        else _timer.Stop();
    }

    // ---------- Ленивая загрузка данных вкладок (один раз при первом открытии) ----------
    private bool _healthLoaded, _startupLoaded, _appsLoaded, _diagLoaded;

    public void EnsureHealthLoaded()
    {
        if (_healthLoaded) return;
        _healthLoaded = true;
        _ = RunHealthCheckAsync(AutoDiskMaxAge);
    }

    public void EnsureStartupLoaded()
    {
        if (_startupLoaded) return;
        _startupLoaded = true;
        _ = LoadStartupAsync();
        _ = LoadTasksAsync();
        _ = LoadServicesAsync();
        _ = LoadContextAsync();
    }

    public void EnsureAppsLoaded()
    {
        if (_appsLoaded) return;
        _appsLoaded = true;
        _ = LoadAppsAsync();
    }

    public void EnsureDiagnosticsLoaded()
    {
        if (_diagLoaded) return;
        _diagLoaded = true;
        _ = RefreshDiagnosticsAsync(AutoDiskMaxAge);
    }

    // ---------- Обслуживание системы ----------
    private void BuildMaintenanceTasks()
    {
        MaintenanceTasks.Add(new MaintenanceTaskVm("🛡", "mnt_sfc", "mnt_sfc_d",
            MaintenanceService.SfcAnalyze, MaintenanceService.SfcRun,
            "mnt_st_sfc_check", "mnt_st_sfc_run", "mnt_done",
            interpret: MaintenanceService.InterpretSfc, unicode: true, servicing: true));
        MaintenanceTasks.Add(new MaintenanceTaskVm("💿", "mnt_dism", "mnt_dism_d",
            MaintenanceService.DismAnalyze, MaintenanceService.DismRun,
            "mnt_st_dism_check", "mnt_st_dism_run", "mnt_done",
            interpret: MaintenanceService.InterpretDism, servicing: true));
        MaintenanceTasks.Add(new MaintenanceTaskVm("📦", "mnt_winsxs", "mnt_winsxs_d",
            MaintenanceService.WinsxsAnalyze, MaintenanceService.WinsxsRun,
            "mnt_st_winsxs_check", "mnt_st_winsxs_run", "mnt_done_freed",
            interpret: MaintenanceService.InterpretWinsxs, servicing: true));
        MaintenanceTasks.Add(new MaintenanceTaskVm("💽", "mnt_defrag", "mnt_defrag_d",
            null, MaintenanceService.DefragRun,
            "mnt_st_defrag_check", "mnt_st_defrag_run", "mnt_done",
            customAnalyze: DefragService.AnalyzeAll));
        _ramTask = new MaintenanceTaskVm("🧠", "mnt_ram", "mnt_ram_d",
            null, MaintenanceService.SfcRun /*не используется*/,
            "", "", "mnt_done", launchOnly: true);
        MaintenanceTasks.Add(_ramTask);
    }

    // ---------- итог последнего теста памяти (из журнала Windows) ----------
    private MaintenanceTaskVm? _ramTask;
    private MemTestResult? _memTest;
    private bool _memTestRead;
    private bool _maintLoaded;

    public void EnsureMaintenanceLoaded()
    {
        if (_maintLoaded) return;
        _maintLoaded = true;
        _ = LoadMemTestAsync();
    }

    private async Task LoadMemTestAsync()
    {
        _memTest = await Task.Run(MaintenanceService.GetLastMemoryTest);
        _memTestRead = true;
        UpdateMemTestInfo();
    }

    private void UpdateMemTestInfo()
    {
        if (!_memTestRead || _ramTask == null) return;
        if (_memTest is not { } r)
        {
            _ramTask.SetInfo(Loc.I["mt_none"], FrozenBrush(0x8C, 0x8C, 0x96));
            return;
        }

        string date = r.When.ToString("d MMMM yyyy",
            System.Globalization.CultureInfo.GetCultureInfo(Loc.I.IsEn ? "en-US" : "ru-RU"));
        var (key, brush) = r.Outcome switch
        {
            MemTestOutcome.NoErrors => ("mt_ok", FrozenBrush(0x3D, 0xD6, 0x8C)),
            MemTestOutcome.Errors => ("mt_err", FrozenBrush(0xE5, 0x48, 0x4D)),
            MemTestOutcome.Interrupted => ("mt_int", FrozenBrush(0xDD, 0xB4, 0x4B)),
            _ => ("mt_fail", FrozenBrush(0xDD, 0xB4, 0x4B)),
        };
        _ramTask.SetInfo(string.Format(Loc.I[key], date), brush);
    }

    // ---------- Профили оптимизации ----------
    private void SelectProfile(string? id)
    {
        if (id == "none")
        {
            foreach (var t in Tweaks) t.Selected = false;
            OptNote = Loc.I["opt_profile_cleared"];
            return;
        }
        if (id is null || !OptimizationService.Profiles.TryGetValue(id, out var ids)) return;
        var set = ids.ToHashSet();
        int n = 0;
        foreach (var t in Tweaks) { t.Selected = set.Contains(t.Tweak.Id); if (t.Selected) n++; }
        OptNote = string.Format(Loc.I["opt_profile_set"], n);
    }

    // ---------- Диагностика: батарея ----------
    private bool _batteryPresent;
    public bool BatteryPresent { get => _batteryPresent; private set => Set(ref _batteryPresent, value); }

    private bool _batteryBusy;
    public bool BatteryBusy { get => _batteryBusy; private set => Set(ref _batteryBusy, value); }

    private string _batteryNote = "";
    public string BatteryNote { get => _batteryNote; private set => Set(ref _batteryNote, value); }

    private string _batWear = "", _batDesign = "", _batFull = "", _batCycles = "";
    public string BatWear { get => _batWear; private set => Set(ref _batWear, value); }
    public string BatDesign { get => _batDesign; private set => Set(ref _batDesign, value); }
    public string BatFull { get => _batFull; private set => Set(ref _batFull, value); }
    public string BatCycles { get => _batCycles; private set => Set(ref _batCycles, value); }

    // текущий заряд + состояние
    private bool _batHasCharge;
    public bool BatHasCharge { get => _batHasCharge; private set => Set(ref _batHasCharge, value); }
    private int _batChargePercent;
    public int BatChargePercent { get => _batChargePercent; private set => Set(ref _batChargePercent, value); }
    private string _batCharge = "", _batState = "";
    public string BatCharge { get => _batCharge; private set => Set(ref _batCharge, value); }
    public string BatState { get => _batState; private set => Set(ref _batState, value); }
    private Brush _batChargeBrush = FrozenBrush(0x3D, 0xD6, 0x8C);
    public Brush BatChargeBrush { get => _batChargeBrush; private set => Set(ref _batChargeBrush, value); }

    // паспорт батареи
    private bool _batHasDevice;
    public bool BatHasDevice { get => _batHasDevice; private set => Set(ref _batHasDevice, value); }
    private string _batDevice = "", _batSerial = "";
    public string BatDevice { get => _batDevice; private set => Set(ref _batDevice, value); }
    public string BatSerial { get => _batSerial; private set => Set(ref _batSerial, value); }

    // вердикт по износу + цвет
    private string _batVerdict = "";
    public string BatVerdict { get => _batVerdict; private set => Set(ref _batVerdict, value); }
    private Brush _batWearBrush = FrozenBrush(0xDD, 0xB4, 0x4B);
    public Brush BatWearBrush { get => _batWearBrush; private set => Set(ref _batWearBrush, value); }

    private static string Wh(long mwh) => $"{mwh / 1000.0:0.0} {Loc.I["u_wh"]}";

    private static Brush FrozenBrush(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    private async Task LoadBatteryAsync()
    {
        BatteryBusy = true;
        BatteryNote = Loc.I["bat_reading"];
        try
        {
            var b = await BatteryService.Get();
            BatteryPresent = b.Present;
            if (!b.Present) { BatteryNote = Loc.I["bat_none"]; return; }

            BatWear = $"{b.WearPercent}%";
            BatDesign = Wh(b.DesignMwh);
            BatFull = Wh(b.FullMwh);
            BatCycles = b.CycleCount > 0 ? b.CycleCount.ToString() : Loc.I["bat_cyc_na"];

            // паспорт батареи: производитель · модель · химия (+ серийный номер отдельно)
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(b.Manufacturer)) parts.Add(b.Manufacturer);
            if (!string.IsNullOrWhiteSpace(b.Name)) parts.Add(b.Name);
            if (!string.IsNullOrWhiteSpace(b.Chemistry)) parts.Add(b.Chemistry);
            BatDevice = string.Join("   ·   ", parts);
            BatSerial = string.IsNullOrWhiteSpace(b.Serial) ? "" : string.Format(Loc.I["bat_serial"], b.Serial);
            BatHasDevice = parts.Count > 0 || BatSerial.Length > 0;

            // вердикт по износу: <=15 отлично (зел), <=30 норма (зол), иначе износ (красн)
            int w = b.WearPercent;
            if (w <= 15) { BatVerdict = Loc.I["bat_health_great"]; BatWearBrush = FrozenBrush(0x3D, 0xD6, 0x8C); }
            else if (w <= 30) { BatVerdict = Loc.I["bat_health_ok"]; BatWearBrush = FrozenBrush(0xDD, 0xB4, 0x4B); }
            else { BatVerdict = Loc.I["bat_health_bad"]; BatWearBrush = FrozenBrush(0xE5, 0x48, 0x4D); }
            BatteryNote = "";

            // текущий заряд + состояние питания
            var ps = Native.GetPowerStatus();
            if (ps.ok && ps.percent >= 0)
            {
                BatChargePercent = ps.percent;
                BatCharge = $"{ps.percent}%";
                BatState = ps.charging ? Loc.I["bat_st_charging"]
                    : ps.onAc ? Loc.I["bat_st_ac"] : Loc.I["bat_st_batt"];
                BatChargeBrush = ps.percent <= 15 ? FrozenBrush(0xE5, 0x48, 0x4D)
                    : ps.percent <= 40 ? FrozenBrush(0xDD, 0xB4, 0x4B) : FrozenBrush(0x3D, 0xD6, 0x8C);
                BatHasCharge = true;
            }
            else BatHasCharge = false;
        }
        catch { BatteryNote = Loc.I["bat_none"]; BatteryPresent = false; }
        finally { BatteryBusy = false; RebuildDiagTiles(); }
    }

    // ---------- Диагностика: время загрузки ----------
    private BootInfo? _boot;
    private bool _bootReading;

    public ObservableCollection<BootPhaseVm> BootPhases { get; } = new();

    private bool _bootHasSlow;
    public bool BootHasSlow { get => _bootHasSlow; private set => Set(ref _bootHasSlow, value); }

    private bool _bootHasData;
    public bool BootHasData { get => _bootHasData; private set => Set(ref _bootHasData, value); }

    private string _bootNote = "";
    public string BootNote { get => _bootNote; private set => Set(ref _bootNote, value); }

    private string _bootWhen = "", _bootBios = "", _bootWindows = "", _bootTotal = "", _bootPhasesHead = "",
        _bootPost = "", _bootHidden = "", _bootSlowEmpty = "";
    public string BootWhen { get => _bootWhen; private set => Set(ref _bootWhen, value); }
    public string BootBiosText { get => _bootBios; private set => Set(ref _bootBios, value); }
    public string BootWindowsText { get => _bootWindows; private set => Set(ref _bootWindows, value); }
    public string BootTotalText { get => _bootTotal; private set => Set(ref _bootTotal, value); }
    public string BootPhasesHead { get => _bootPhasesHead; private set => Set(ref _bootPhasesHead, value); }
    public string BootPostText { get => _bootPost; private set => Set(ref _bootPost, value); }
    public string BootHiddenText { get => _bootHidden; private set => Set(ref _bootHidden, value); }
    public string BootSlowEmpty { get => _bootSlowEmpty; private set => Set(ref _bootSlowEmpty, value); }

    private async Task LoadBootAsync()
    {
        _bootReading = true;
        BuildBootView();
        try { _boot = await BootService.Analyze(); }
        catch { _boot = null; }
        finally
        {
            _bootReading = false;
            BuildBootView();
            RebuildDiagTiles();
        }
    }

    private static string Sec(int ms) => $"{ms / 1000.0:0.#} {Loc.I["u_sec"]}";

    /// <summary>Раздел «Загрузка» из прочитанных данных (и при смене языка - без повторного чтения журнала).</summary>
    private void BuildBootView()
    {
        BootSlow.Clear();
        BootPhases.Clear();
        var b = _boot;
        _bootSeconds = b is { Available: true } ? (int)Math.Round(b.WindowsMs / 1000.0) : -1;
        BootHasData = b is { Available: true };
        BootHasSlow = false;
        if (b is not { Available: true })
        {
            BootNote = Loc.I[_bootReading ? "boot_reading" : "boot_none"];
            return;
        }
        BootNote = "";

        var culture = System.Globalization.CultureInfo.GetCultureInfo(Loc.I.IsEn ? "en-US" : "ru-RU");
        BootWhen = b.When is { } w ? string.Format(Loc.I["boot_last"], w.ToString("d MMMM, HH:mm", culture)) : "";
        BootBiosText = b.BiosMs > 0 ? Sec(b.BiosMs) : Loc.I["hw_na"];
        BootWindowsText = Sec(b.WindowsMs);
        BootTotalText = b.BiosMs > 0 ? Sec(b.BiosMs + b.WindowsMs) : Sec(b.WindowsMs);

        BootPhasesHead = string.Format(Loc.I["boot_phases_head"], Sec(b.WindowsMs));
        int max = b.Phases.Count > 0 ? b.Phases.Max(p => p.Ms) : 1;
        foreach (var p in b.Phases)
            BootPhases.Add(new BootPhaseVm(Loc.I[p.Key], Sec(p.Ms), p.Ms * 100.0 / Math.Max(1, max)));

        BootPostText = b.PostBootMs >= 5000 ? string.Format(Loc.I["boot_post"], Sec(b.PostBootMs)) : "";

        foreach (var s in b.Slow)
        {
            string key = "bn_" + s.Name.ToLowerInvariant();
            string friendly = Loc.I[key];
            BootSlow.Add(new BootSlowVm
            {
                Name = friendly == key ? s.Name : $"{s.Name}  ({friendly})",
                Info = $"{s.Seconds:0.#} {Loc.I["u_sec"]} · {Loc.I["boot_kind_" + s.Kind]}",
            });
        }
        BootHasSlow = BootSlow.Count > 0;
        BootSlowEmpty = BootHasSlow ? "" : Loc.I["boot_noslow"];
        BootHiddenText = b.HiddenSmall > 0 ? string.Format(Loc.I["boot_hidden"], b.HiddenSmall) : "";
    }

    // ---------- Паспорт ПК (HTML-отчёт) ----------
    private void ExportReport()
    {
        try
        {
            // выбор места сохранения
            string dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NakClean");
            try { System.IO.Directory.CreateDirectory(dir); } catch { }
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = Loc.I["rep_title"],
                FileName = $"NakClean-report-{DateTime.Now:yyyyMMdd-HHmm}.html",
                DefaultExt = ".html",
                Filter = "HTML (*.html)|*.html",
                InitialDirectory = dir,
            };
            if (dlg.ShowDialog() != true) return;

            static string E(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");
            var sb = new System.Text.StringBuilder();
            sb.Append("<!doctype html><html><head><meta charset='utf-8'><title>NakClean</title><style>");
            sb.Append("body{background:#141418;color:#ededed;font-family:'Segoe UI',Arial,sans-serif;margin:0;padding:34px}");
            sb.Append("h1{color:#ddb44b;margin:0 0 4px}h2{color:#ddb44b;border-bottom:1px solid #2a2a32;padding-bottom:6px;margin:30px 0 10px;font-size:18px}");
            sb.Append("table{border-collapse:collapse;width:100%;max-width:920px}td{padding:7px 10px;border-bottom:1px solid #24242c;vertical-align:top}");
            sb.Append("td.k{color:#9a9aa0;width:260px}.muted{color:#8a8a94;font-size:13px}.b{color:#ddb44b;font-weight:600}</style></head><body>");
            sb.Append($"<h1>NakClean - {E(Loc.I["rep_title"])}</h1>");
            sb.Append($"<div class='muted'>{E(Loc.I["rep_generated"])}: {DateTime.Now:yyyy-MM-dd HH:mm}</div>");

            if (HwCards.Count > 0)
            {
                // подробные сведения из «Железа»: Windows, плата, процессор, память по слотам, видео...
                foreach (var card in HwCards)
                {
                    sb.Append($"<h2>{E(card.Title)}</h2><table>");
                    foreach (var r in card.Rows)
                        Row(sb, r.Label.Length > 0 ? r.Label : r.Value,
                            r.Label.Length > 0 ? (r.Sub.Length > 0 ? $"{r.Value} ({r.Sub})" : r.Value) : r.Sub);
                    sb.Append("</table>");
                }
            }
            else
            {
                sb.Append($"<h2>{E(Loc.I["rep_os"])}</h2><table>");
                Row(sb, Loc.I["ho_t"], System.Runtime.InteropServices.RuntimeInformation.OSDescription);
                sb.Append("</table>");

                sb.Append($"<h2>{E(Loc.I["tile_cpu"])}</h2><table>");
                Row(sb, CpuName, CpuSpec);
                sb.Append("</table>");

                sb.Append($"<h2>{E(Loc.I["tile_ram"])}</h2><table>");
                Row(sb, RamSpec, RamDetail);
                sb.Append("</table>");

                if (Gpus.Count > 0)
                {
                    sb.Append($"<h2>{E(Loc.I["tile_gpu"])}</h2><table>");
                    foreach (var g in Gpus) Row(sb, g.Name, $"{g.Detail}  ·  {g.TempText}");
                    sb.Append("</table>");
                }
            }

            if (DiskHealth.Count > 0)
            {
                sb.Append($"<h2>{E(Loc.I["nav_health"])}</h2><table>");
                foreach (var d in DiskHealth)
                    Row(sb, $"{d.Name} ({d.TypeBadge})",
                        $"{d.StateText} · {d.SizeText} · {Loc.I["dh_temp"]}: {d.TempText} · {Loc.I["dh_hours"]}: {d.PowerOnText} · {Loc.I["dh_wear"]}: {d.WearText}");
                sb.Append("</table>");
            }

            if (BatteryPresent)
            {
                sb.Append($"<h2>{E(Loc.I["bat_title"])}</h2><table>");
                Row(sb, Loc.I["bat_wear"], BatWear);
                Row(sb, Loc.I["bat_cycles"], BatCycles);
                Row(sb, Loc.I["bat_design"], BatDesign);
                Row(sb, Loc.I["bat_full"], BatFull);
                sb.Append("</table>");
            }

            sb.Append($"<p class='muted' style='margin-top:34px'>© 2026 nak (github.com/nakv1) · NakClean</p></body></html>");

            string file = dlg.FileName;
            System.IO.File.WriteAllText(file, sb.ToString(), System.Text.Encoding.UTF8);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true });
            ToastService.Ok(string.Format(Loc.I["rep_saved"], file));
        }
        catch (Exception ex)
        {
            ToastService.Error(string.Format(Loc.I["err"], ex.Message));
        }

        static void Row(System.Text.StringBuilder sb, string? k, string? v)
            => sb.Append($"<tr><td class='k'>{System.Net.WebUtility.HtmlEncode(k ?? "")}</td><td class='b'>{System.Net.WebUtility.HtmlEncode(v ?? "")}</td></tr>");
    }

    // ---------- О программе ----------
    public string AppName => "NakClean";
    public string AppTagline => Loc.I["about_tagline"];
    public string AppVersionText => string.Format(Loc.I["about_version_fmt"], Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");
    public string AppVersionShort => "v" + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");
    public string AppAuthor => Loc.I["about_author"];

    // ---------- Проверка обновлений ----------
    private string _updateNote = "";
    public string UpdateNote { get => _updateNote; private set => Set(ref _updateNote, value); }

    private bool _hasUpdate;
    public bool HasUpdate { get => _hasUpdate; private set => Set(ref _hasUpdate, value); }

    // процент скачивания обновления для полоски в карточке (-1 = неизвестно, анимация)
    private int _updatePercent = -1;
    public int UpdatePercent
    {
        get => _updatePercent;
        private set { if (Set(ref _updatePercent, value)) OnPropertyChanged(nameof(UpdatePercentUnknown)); }
    }
    public bool UpdatePercentUnknown => _updatePercent < 0;

    private string _releaseUrl = "";
    private bool _updChecking;
    private UpdateInfo _updInfo;

    private bool _updBusy;
    public bool UpdateBusy
    {
        get => _updBusy;
        private set
        {
            if (!Set(ref _updBusy, value)) return;
            OpenReleaseCommand.RaiseCanExecuteChanged();
            CheckUpdatesCommand.RaiseCanExecuteChanged();
            UpdateFromNotesCommand.RaiseCanExecuteChanged();
            CloseWhatsNewCommand.RaiseCanExecuteChanged();
        }
    }

    private bool CanInstallUpdate =>
        UpdateService.CanSelfUpdate && _updInfo.ExeUrl.Length > 0 && _updInfo.ShaUrl.Length > 0;

    /// <summary>Портабл обновляется сам ("Обновить сейчас"), обычная сборка открывает страницу релиза.</summary>
    public string UpdateButtonText => Loc.I[CanInstallUpdate ? "upd_install" : "upd_download"];

    private async Task CheckUpdatesAsync(bool manual)
    {
        if (_updChecking) return;
        _updChecking = true;
        if (manual) UpdateNote = Loc.I["upd_checking"];
        try
        {
            var info = await UpdateService.CheckAsync();
            if (!info.Checked) { if (manual) UpdateNote = Loc.I["upd_fail"]; return; }

            if (info.Available)
            {
                _releaseUrl = info.Url;
                _updInfo = info;
                OnPropertyChanged(nameof(UpdateButtonText));
                UpdateNote = string.Format(Loc.I["upd_available"], info.LatestVersion);
                HasUpdate = true;
                // главная карточка по центру со списком изменений новой версии
                _ = ShowWhatsNewAsync(false, info.LatestVersion);
            }
            else
            {
                HasUpdate = false;
                if (manual) UpdateNote = Loc.I["upd_latest"];
            }
        }
        finally { _updChecking = false; }
    }

    private async void OpenRelease()
    {
        if (CanInstallUpdate) { await InstallUpdateAsync(); return; }
        if (string.IsNullOrEmpty(_releaseUrl)) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_releaseUrl) { UseShellExecute = true }); } catch { }
    }

    // ---------- «Что нового» ----------
    public ObservableCollection<string> WhatsNewItems { get; } = new();

    private bool _showWhatsNew;
    public bool ShowWhatsNew { get => _showWhatsNew; private set => Set(ref _showWhatsNew, value); }

    private string _whatsNewTitle = "";
    public string WhatsNewTitle { get => _whatsNewTitle; private set => Set(ref _whatsNewTitle, value); }

    private string _whatsNewSub = "";
    public string WhatsNewSub { get => _whatsNewSub; private set => Set(ref _whatsNewSub, value); }

    public bool HasWhatsNewItems => WhatsNewItems.Count > 0;

    private string _whatsNewUrl = "";

    // карточка про ещё не установленную версию: кнопки «Обновить сейчас» / «Позже»
    private bool _whatsNewIsUpcoming;
    public bool WhatsNewIsUpcoming
    {
        get => _whatsNewIsUpcoming;
        private set { if (Set(ref _whatsNewIsUpcoming, value)) OnPropertyChanged(nameof(WhatsNewIsCurrent)); }
    }
    public bool WhatsNewIsCurrent => !_whatsNewIsUpcoming;

    /// <summary>
    /// Главная карточка по центру (программа за ней размывается).
    /// version = null - «что нового» в установленной версии; иначе - «доступна новая версия» со списком её изменений.
    /// </summary>
    /// <param name="manual">по кнопке - при ошибке сказать об этом; автоматически - молча</param>
    public async Task ShowWhatsNewAsync(bool manual, string? version = null)
    {
        string current = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
        string ver = version ?? current;
        bool upcoming = version != null;

        var notes = await UpdateService.GetNotesAsync(ver);
        // список изменений установленной версии без интернета не показать; о новой версии - сообщаем и без списка
        if (notes is null && !upcoming)
        {
            if (manual) ToastService.Warn(Loc.I["wn_fail"]);
            return;
        }

        WhatsNewItems.Clear();
        if (notes != null) foreach (var i in notes.Items) WhatsNewItems.Add(i);
        OnPropertyChanged(nameof(HasWhatsNewItems));

        WhatsNewIsUpcoming = upcoming;
        WhatsNewTitle = string.Format(Loc.I[upcoming ? "wn_up_title" : "wn_title"], ver);
        WhatsNewSub = upcoming ? string.Format(Loc.I["wn_up_sub"], current) : Loc.I["wn_sub"];
        _whatsNewUrl = notes?.Url ?? _releaseUrl;
        ShowWhatsNew = true;
    }

    // «Обновить сейчас» в карточке: портабл - качаем прямо здесь (прогресс в карточке); иначе - страница релиза
    private async Task UpdateFromCardAsync()
    {
        if (CanInstallUpdate) { await InstallUpdateAsync(confirm: false); return; }
        ShowWhatsNew = false;
        OpenRelease();
    }

    private void OpenWhatsNewPage()
    {
        if (string.IsNullOrEmpty(_whatsNewUrl)) return;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_whatsNewUrl) { UseShellExecute = true }); } catch { }
    }

    private async Task InstallUpdateAsync(bool confirm = true)
    {
        if (confirm)
        {
            var ok = System.Windows.MessageBox.Show(string.Format(Loc.I["upd_confirm"], _updInfo.LatestVersion), "NakClean",
                                     System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
            if (ok != System.Windows.MessageBoxResult.Yes) return;
        }

        UpdateBusy = true;
        UpdatePercent = -1;
        try
        {
            var progress = new Progress<int>(p =>
            {
                UpdatePercent = p;
                UpdateNote = p >= 0 ? string.Format(Loc.I["upd_downloading"], p) : Loc.I["upd_downloading_nopct"];
            });
            await UpdateService.InstallAsync(_updInfo, progress);

            UpdateNote = Loc.I["upd_restarting"];
            UpdateService.Restart();
            System.Windows.Application.Current.Shutdown();
        }
        catch (System.IO.InvalidDataException)
        {
            UpdateNote = Loc.I["upd_badfile"];
            ToastService.Error(Loc.I["upd_badfile"]);
        }
        catch (Exception ex)
        {
            UpdateNote = string.Format(Loc.I["upd_error"], ex.Message);
            ToastService.Error(UpdateNote);
        }
        finally { UpdateBusy = false; }
    }

    // ---------- Восстановление удалённых файлов ----------
    public ObservableCollection<RecoveryFileVm> Recovered { get; } = new();
    public ICollectionView RecoveredView { get; }
    public ObservableCollection<string> RecoveryDrives { get; } = new();
    public ObservableCollection<RecoveryCategoryVm> RecoveryCategories { get; } = new();

    private string _categoryFilter = "all";
    private bool RecoveryFilter(object o) =>
        _categoryFilter == "all" || ((RecoveryFileVm)o).Category == _categoryFilter;

    private void SelectCategory(string key)
    {
        _categoryFilter = key;
        foreach (var c in RecoveryCategories) c.IsSelected = c.Key == key;
        RecoveredView.Refresh();
    }

    private void RebuildCategories()
    {
        RecoveryCategories.Clear();
        // выбранный раздел сохраняем, если он есть в новых результатах (поиск не сбрасывает «Изображения»)
        if (_categoryFilter != "all" && !Recovered.Any(r => r.Category == _categoryFilter)) _categoryFilter = "all";
        RecoveryCategories.Add(new RecoveryCategoryVm { Key = "all", Name = Loc.I["rec_all"], Count = Recovered.Count, IsSelected = _categoryFilter == "all" });
        foreach (var g in Recovered.GroupBy(r => r.Category).OrderByDescending(g => g.Count()))
            RecoveryCategories.Add(new RecoveryCategoryVm { Key = g.Key, Name = g.Key, Count = g.Count(), IsSelected = g.Key == _categoryFilter });
        RecoveredView.Refresh();
    }

    // ---------- поиск и сортировка по ВСЕМ найденным (на экране - первые RecoveryTake) ----------
    private const int RecoveryTake = 5000;
    private List<DeletedFile> _allDeleted = new();
    // карточки кэшируем по файлу: отмеченное галочкой не теряется, когда меняешь запрос или сортировку
    private readonly Dictionary<DeletedFile, RecoveryFileVm> _recVms = new(ReferenceEqualityComparer.Instance);
    private CancellationTokenSource? _recSearchCts;
    private bool _recScanned;   // до первого сканирования поиск ничего не пишет (иначе «не найдено» - неправда)

    private string _recoverySearch = "";
    public string RecoverySearch
    {
        get => _recoverySearch;
        set
        {
            if (!Set(ref _recoverySearch, value)) return;
            OnPropertyChanged(nameof(RecoverySearchEmpty));
            _ = ApplyRecoveryQueryAsync(200);   // небольшая пауза: не пересчитываем на каждую букву
        }
    }
    public bool RecoverySearchEmpty => _recoverySearch.Length == 0;

    private string _recSort = "chance";   // chance / name / size
    private bool _recDesc = true;
    /// <summary>Заголовки «Восстановления» (общий вид сортировки); сортирует ВСЕ найденные, а не только показанные.</summary>
    public ColumnSort RecColumns { get; }

    private async Task ApplyRecoveryQueryAsync(int delayMs)
    {
        if (!_recScanned) return;
        _recSearchCts?.Cancel();
        var cts = new CancellationTokenSource();
        _recSearchCts = cts;
        try
        {
            if (delayMs > 0) await Task.Delay(delayMs, cts.Token);
            var all = _allDeleted;
            var q = SearchQuery.Parse(_recoverySearch, "all");
            string sort = _recSort; bool desc = _recDesc;

            var (rows, matched) = await Task.Run(() =>
            {
                var hits = q.IsEmpty ? all : all.Where(f => q.IsMatch(f.Name, false)).ToList();
                IEnumerable<DeletedFile> ordered = sort switch
                {
                    "name" => desc ? hits.OrderByDescending(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
                                   : hits.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase),
                    "size" => desc ? hits.OrderByDescending(f => f.Size) : hits.OrderBy(f => f.Size),
                    _ => desc ? hits.OrderByDescending(f => f.Chance).ThenByDescending(f => f.Size)
                              : hits.OrderBy(f => f.Chance).ThenByDescending(f => f.Size),
                };
                return (ordered.Take(RecoveryTake).ToList(), hits.Count);
            }, cts.Token);
            if (cts.IsCancellationRequested) return;

            Recovered.Clear();
            var shown = new HashSet<DeletedFile>(ReferenceEqualityComparer.Instance);
            foreach (var f in rows)
            {
                if (!_recVms.TryGetValue(f, out var vm)) _recVms[f] = vm = new RecoveryFileVm(f);
                Recovered.Add(vm);
                shown.Add(f);
            }
            // карточки не копим: держим только показанные и отмеченные (галочка не должна потеряться)
            foreach (var key in _recVms.Where(kv => !kv.Value.Selected && !shown.Contains(kv.Key)).Select(kv => kv.Key).ToList())
                _recVms.Remove(key);
            RebuildCategories();

            if (all.Count == 0) { RecoveryNote = Loc.I["rec_empty"]; return; }
            string note = q.IsEmpty
                ? string.Format(Loc.I["rec_found"], all.Count.ToString("N0"))
                : string.Format(Loc.I["rec_found_q"], matched.ToString("N0"), all.Count.ToString("N0"));
            if (matched > RecoveryTake) note += string.Format(Loc.I[q.IsEmpty ? "rec_top" : "rec_top_q"], RecoveryTake.ToString("N0"));
            RecoveryNote = note;
        }
        catch (OperationCanceledException) { }
    }

    private string? _selectedRecoveryDrive;
    public string? SelectedRecoveryDrive { get => _selectedRecoveryDrive; set => Set(ref _selectedRecoveryDrive, value); }

    private bool _recoveryBusy;
    public bool RecoveryBusy
    {
        get => _recoveryBusy;
        private set
        {
            if (!Set(ref _recoveryBusy, value)) return;
            OnPropertyChanged(nameof(RecoveryIdle));
            ScanDeletedCommand.RaiseCanExecuteChanged();
            RecoverSelectedCommand.RaiseCanExecuteChanged();
            FindCopiesCommand.RaiseCanExecuteChanged();
        }
    }
    public bool RecoveryIdle => !RecoveryBusy;

    private string _recoveryNote = Loc.I["rec_note"];
    public string RecoveryNote { get => _recoveryNote; private set => Set(ref _recoveryNote, value); }

    private void BuildRecoveryDrives()
    {
        RecoveryDrives.Clear();
        foreach (var d in System.IO.DriveInfo.GetDrives())
        {
            try
            {
                if (d.IsReady && d.DriveType == System.IO.DriveType.Fixed &&
                    d.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase))
                    RecoveryDrives.Add(d.Name.TrimEnd('\\'));   // "C:"
            }
            catch { }
        }
        SelectedRecoveryDrive = RecoveryDrives.FirstOrDefault();
    }

    private async Task ScanDeletedAsync()
    {
        var drv = SelectedRecoveryDrive;
        if (string.IsNullOrEmpty(drv)) return;
        char letter = drv[0];

        RecoveryBusy = true;
        RecoveryNote = Loc.I["rec_scanning"];
        Recovered.Clear();
        RecoveryCategories.Clear();
        _recSearchCts?.Cancel();
        _allDeleted = new();
        _recVms.Clear();
        try
        {
            _allDeleted = await Task.Run(() => NtfsMftReader.EnumerateDeleted(letter, CancellationToken.None));
            _recScanned = true;
            await ApplyRecoveryQueryAsync(0);   // с учётом уже введённого запроса и сортировки
        }
        catch (Exception ex) { RecoveryNote = string.Format(Loc.I["err"], ex.Message); }
        finally
        {
            RecoveryBusy = false;
            ReleaseMemory();   // мусор от чтения MFT; сам список найденного держим - по нему ищем
        }
    }

    private async Task RecoverSelectedAsync()
    {
        // все отмеченные, включая скрытые поиском или разделом (галочка запоминается)
        var sel = _recVms.Values.Where(r => r.Selected).ToList();
        if (sel.Count == 0) { RecoveryNote = Loc.I["rec_nosel"]; return; }

        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.I["rec_pickdest"] };
        if (dlg.ShowDialog() != true) return;
        string dest = dlg.FolderName;

        // нельзя восстанавливать на тот же диск - можно затереть данные
        char src = sel[0].File.Drive;
        string? destRoot = System.IO.Path.GetPathRoot(dest)?.TrimEnd('\\');
        bool sameDrive = destRoot != null && destRoot.StartsWith(src.ToString(), StringComparison.OrdinalIgnoreCase);
        if (sameDrive)
        {
            // объясняем, куда можно; «всё равно сюда» - только на крайний случай, по умолчанию «Нет»
            RecoveryNote = Loc.I["rec_samedrive"];
            if (System.Windows.MessageBox.Show(
                    string.Format(Loc.I["rec_samedrive_long"], src + ":") + "\n\n" + Loc.I["rec_samedrive_q"], "NakClean",
                    System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning,
                    System.Windows.MessageBoxResult.No) != System.Windows.MessageBoxResult.Yes)
                return;

            // всё отмеченное должно поместиться в память: файл до 2 ГБ, вместе - не больше половины свободной ОЗУ
            // (если памяти не хватит, Windows начнёт писать в файл подкачки - а он на этом же диске)
            var (memTotal, memUsed, _) = Native.GetMemory();
            long budget = (long)(memTotal - memUsed) / 2;
            long need = sel.Sum(r => r.File.Size);
            if (sel.Any(r => r.File.Size > int.MaxValue) || need > budget)
            {
                RecoveryNote = string.Format(Loc.I["rec_samedrive_big"], Format.Bytes(need), Format.Bytes(budget));
                System.Windows.MessageBox.Show(RecoveryNote, "NakClean",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                return;
            }
        }

        RecoveryBusy = true;
        RecoveryNote = Loc.I["rec_recovering"];
        int ok = 0, fail = 0, broken = 0;
        // записали - сразу смотрим, похоже ли на свой формат: «готово» не должно означать «всё целое»
        void Written(string target, string name) { ok++; if (FileSignatures.LooksBroken(target, name)) broken++; }
        await Task.Run(() =>
        {
            if (!sameDrive)
            {
                foreach (var r in sel)
                {
                    string target = UniquePath(dest, r.File.Name);
                    if (NtfsMftReader.Recover(r.File, target)) Written(target, r.File.Name); else fail++;
                }
                return;
            }

            // тот же диск: сначала ВСЁ прочитать, и только потом писать - иначе запись ляжет поверх ещё не прочитанного
            var data = sel.Select(r => (r, bytes: NtfsMftReader.ReadContent(r.File))).ToList();
            foreach (var (r, bytes) in data)
            {
                if (bytes is null) { fail++; continue; }
                string target = UniquePath(dest, r.File.Name);
                try { System.IO.File.WriteAllBytes(target, bytes); Written(target, r.File.Name); }
                catch { fail++; }
            }
        });
        RecoveryBusy = false;
        if (sameDrive) ReleaseMemory();   // прочитанное в память больше не нужно
        RecoveryNote = string.Format(Loc.I["rec_done"], ok, fail)
                       + (broken > 0 ? string.Format(Loc.I["rec_done_broken"], broken) : "");
        if (broken > 0) ToastService.Warn(RecoveryNote);
        else ToastService.Ok(RecoveryNote);
    }

    /// <summary>
    /// «Найти копии»: когда сам файл стёрт (SSD) или перезаписан, ищем его копии - в снимках Windows,
    /// автосохранениях Office и файлы с тем же именем на всех дисках (общий индекс «Поиска файлов»).
    /// </summary>
    private async Task FindCopiesAsync()
    {
        var sel = _recVms.Values.Where(r => r.Selected).Take(20).ToList();
        if (sel.Count == 0) { RecoveryNote = Loc.I["cp_nosel"]; return; }

        RecoveryBusy = true;
        RecoveryNote = Loc.I["cp_searching"];
        List<(RecoveryFileVm file, List<FoundCopy> copies, int shadows)> results;
        try
        {
            // индекс всех дисков: если «Поиск файлов» ещё не открывали - читаем сейчас (те же секунды)
            if (!_index.IsReady && !IndexBusy) await BuildIndexAsync();
            while (IndexBusy) await Task.Delay(200);

            results = await Task.Run(() =>
            {
                var list = new List<(RecoveryFileVm, List<FoundCopy>, int)>();
                foreach (var r in sel)
                {
                    var (copies, shadows) = CopyFinder.FromShadowCopies(r.File.Path);
                    copies.AddRange(CopyFinder.FromOfficeAutosave(r.File.Name));
                    if (_index.IsReady)
                    {
                        var res = _index.Search(SearchQuery.Parse(r.File.Name, "all"), null, SearchSort.Date, true, 200, CancellationToken.None);
                        foreach (var row in res.Rows.Where(x => !x.IsDir && x.Name.Equals(r.File.Name, StringComparison.OrdinalIgnoreCase)))
                            copies.Add(new FoundCopy(row.Path, "cp_src_disk",
                                row.Modified > 0 ? DateTime.FromFileTimeUtc(row.Modified).ToLocalTime() : null, row.Size));
                    }
                    list.Add((r, copies.DistinctBy(c => c.Path, StringComparer.OrdinalIgnoreCase).ToList(), shadows));
                }
                return list;
            });
        }
        catch (Exception ex)
        {
            RecoveryBusy = false;
            RecoveryNote = string.Format(Loc.I["err"], ex.Message);
            return;
        }
        RecoveryBusy = false;

        var ru = System.Globalization.CultureInfo.GetCultureInfo(Loc.I.IsEn ? "en-US" : "ru-RU");
        int total = results.Sum(x => x.copies.Count);
        if (total == 0)
        {
            RecoveryNote = Loc.I["cp_none_note"];
            string msg = Loc.I["cp_none"];
            if (results.All(x => x.shadows == 0)) msg += "\n\n" + Loc.I["cp_no_shadows"];
            System.Windows.MessageBox.Show(msg + "\n\n" + Loc.I["cp_manual"], "NakClean",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            return;
        }

        RecoveryNote = string.Format(Loc.I["cp_found_note"], total);
        var sb = new System.Text.StringBuilder(Loc.I["cp_found"]).Append('\n');
        foreach (var (file, copies, _) in results.Where(x => x.copies.Count > 0))
        {
            sb.Append('\n').Append(file.Name).Append(":\n");
            foreach (var c in copies.Take(8))
            {
                string src = c.SourceKey switch
                {
                    "cp_src_shadow" => string.Format(Loc.I["cp_src_shadow"], c.When?.ToString("g", ru) ?? "?"),
                    "cp_src_office" => string.Format(Loc.I["cp_src_office"], System.IO.Path.GetFileName(c.Path)),
                    _ => string.Format(Loc.I["cp_src_disk"], c.Path),
                };
                sb.Append("   •  ").Append(src).Append("  (").Append(Format.Bytes(c.Size)).Append(")\n");
            }
            if (copies.Count > 8) sb.Append("   …\n");
        }
        sb.Append('\n').Append(Loc.I["cp_save_q"]);
        if (System.Windows.MessageBox.Show(sb.ToString(), "NakClean", System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes)
            return;

        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.I["cp_pickdest"] };
        if (dlg.ShowDialog() != true) return;
        string dest = dlg.FolderName;

        RecoveryBusy = true;
        int ok = 0, fail = 0;
        await Task.Run(() =>
        {
            foreach (var (file, copies, _) in results)
                foreach (var c in copies)
                {
                    // копия Office-автосохранения сохраняет своё имя (.asd и т.п.), остальные - имя документа
                    string name = c.SourceKey == "cp_src_office" ? System.IO.Path.GetFileName(c.Path) : file.Name;
                    try { System.IO.File.Copy(c.Path, UniquePath(dest, name)); ok++; }
                    catch { fail++; }
                }
        });
        RecoveryBusy = false;
        RecoveryNote = string.Format(Loc.I["cp_done"], ok, fail);
        ToastService.Ok(RecoveryNote);
    }

    private static string UniquePath(string dir, string name)
    {
        foreach (var c in System.IO.Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        if (string.IsNullOrWhiteSpace(name)) name = "recovered";
        string stem = System.IO.Path.GetFileNameWithoutExtension(name);
        string ext = System.IO.Path.GetExtension(name);
        string path = System.IO.Path.Combine(dir, name);
        int i = 1;
        while (System.IO.File.Exists(path))
            path = System.IO.Path.Combine(dir, $"{stem} ({i++}){ext}");
        return path;
    }

    // ---------- Живая статистика ----------
    private double _cpuPercent;
    public double CpuPercent { get => _cpuPercent; private set => Set(ref _cpuPercent, value); }

    private double _ramPercent;
    public double RamPercent { get => _ramPercent; private set => Set(ref _ramPercent, value); }

    private string _ramDetail = "";
    public string RamDetail { get => _ramDetail; private set => Set(ref _ramDetail, value); }

    private string _cpuName = Loc.I["tile_cpu"];
    public string CpuName { get => _cpuName; private set => Set(ref _cpuName, value); }

    private string _cpuSpec = "";
    public string CpuSpec { get => _cpuSpec; private set => Set(ref _cpuSpec, value); }

    private string _ramSpec = "";
    public string RamSpec { get => _ramSpec; private set => Set(ref _ramSpec, value); }

    private CpuInfo? _cpuInfo;
    private RamInfo? _ramInfo;

    private async Task LoadSystemInfoAsync()
    {
        _cpuInfo = await Task.Run(SystemInfoService.GetCpu);
        _ramInfo = await Task.Run(SystemInfoService.GetRam);
        FormatSystemSpecs();
    }

    private void FormatSystemSpecs()
    {
        if (_cpuInfo is { } c)
        {
            CpuName = c.Name;
            string cores = $"{c.Cores} {Loc.I.Plural(c.Cores, "w_cores")}";
            string threads = $"{c.Threads} {Loc.I.Plural(c.Threads, "w_threads")}";
            CpuSpec = c.BaseGhz > 0 ? $"{cores} · {threads} · {c.BaseGhz:0.0} {Loc.I["u_ghz"]}" : $"{cores} · {threads}";
        }
        if (_ramInfo is { Count: > 0 } r)
        {
            string gb = Loc.I["u_gb"];
            string cap = r.Same
                ? $"{r.Count}×{r.EachGib} {gb}"
                : $"{r.TotalGib} {gb} ({r.Count} {Loc.I.Plural(r.Count, "w_modules")})";
            var parts = new List<string>();
            if (r.Type.Length > 0) parts.Add(r.Type);
            parts.Add(cap);
            if (r.Speed > 0) parts.Add($"{r.Speed} {Loc.I["u_mhz"]}");
            RamSpec = string.Join(" · ", parts);
        }
    }

    private void OnLanguageChanged()
    {
        FormatSystemSpecs();
        UpdateTileValues();
        RebuildDiskHealthVms();

        // оптимизация: перечитать строки без обращения к WMI/реестру (мгновенно)
        foreach (var t in Tweaks) t.RaiseLocalized();
        TweaksView.Refresh();           // перегруппировать по новым названиям уровней
        OptNote = Loc.I["opt_note"];

        // очистка: перечитать названия/описания категорий
        foreach (var c in Categories) c.RaiseLocalized();
        foreach (var d in DeepItems) d.RaiseLocalized();
        DeepNote = Loc.I["deep_note"];
        CategoriesView.Refresh();       // перегруппировать (Система/Браузеры)

        // реестр: галочки категорий
        foreach (var r in RegOptions) r.RaiseLocalized();
        foreach (var b in RegBackups) b.RaiseLocalized();
        BackupNote = Loc.I["rb_note"];

        // обслуживание: названия/описания карточек и точки восстановления
        foreach (var m in MaintenanceTasks) m.RaiseLocalized();
        UpdateMemTestInfo();
        RefreshRestorePointsVisuals();
        RefreshPowerVisuals();
        RefreshDebloatVisuals();
        RefreshNetworkVisuals();

        // запуск: колонка «Вкл» (Да/Нет), задачи, службы, контекстное меню
        foreach (var s in StartupEntries) s.RaiseLocalized();
        foreach (var t in Tasks) t.RaiseLocalized();
        foreach (var s in Services) s.Refresh();
        foreach (var c in ContextItems) c.RaiseLocalized();
        StartupSort.RaiseLocalized(); TasksSort.RaiseLocalized(); ServicesSort.RaiseLocalized(); ContextSort.RaiseLocalized();
        OnPropertyChanged(nameof(SessionFreedLine));
        ReloadChangeLog();   // журнал — перечитать локализованные имена

        // проверка ПК: вердикт + перезапуск проверки на новом языке (фон) - только если её уже открывали;
        // диски не опрашиваем заново, берём прочитанные
        OnPropertyChanged(nameof(ScoreVerdict));
        if (_healthLoaded) _ = RunHealthCheckAsync(TimeSpan.MaxValue);

        // о программе
        OnPropertyChanged(nameof(AppTagline));
        OnPropertyChanged(nameof(AppVersionText));
        OnPropertyChanged(nameof(AppAuthor));
        OnPropertyChanged(nameof(UpdateButtonText));

        // подписи-подсказки по умолчанию
        Status = Loc.I["note_status"];
        RegNote = Loc.I["note_reg"];
        ScanStatus = Loc.I["note_scan"];
        StartupNote = Loc.I["su_default"];
        AppsNote = Loc.I["ap_default"];
        TasksNote = Loc.I["tk_default"];
        ServicesNote = Loc.I["sv_default"];
        ContextNote = Loc.I["cx_default"];
        OnPropertyChanged(nameof(TargetDisplay));
        OnPropertyChanged(nameof(MapTitle));
        UpdateScanStats();              // шапка анализа: «из N · %» на новом языке
        LoadDrives();                   // пересобрать подписи дисков на новом языке
        OnSearchLanguageChanged();
        RefreshInstallLocalization();
        RefreshFeedbackLocalization();
        RefreshPrivacyLocalization();
        RefreshDuplicatesLocalization();
        RecColumns.RaiseLocalized();
        AppsSort.RaiseLocalized();
        BuildHardwareCards();           // «Железо» + плитки сводки - из уже прочитанных данных, без повторного опроса
        BuildBootView();
        BuildCrashView();
        RebuildDiagTiles();
    }

    public ObservableCollection<GpuVm> Gpus { get; } = new();
    public ObservableCollection<TileVm> Tiles { get; } = new();
    private bool _gpuBusy;
    private int _gpuTick;

    private OsInfo? _os;
    private string _overviewSummary = "";
    public string OverviewSummary { get => _overviewSummary; private set => Set(ref _overviewSummary, value); }

    private void UpdateOverviewSummary()
    {
        _os ??= SystemInfoService.GetOs();
        var up = DateTime.Now - _os.BootTime;
        string uptime = up.TotalDays >= 1
            ? string.Format(Loc.I["hu_vd"], (int)up.TotalDays, up.Hours)
            : string.Format(Loc.I["hu_vh"], up.Hours, up.Minutes);
        string osLine = _os.Build.Length > 0 ? string.Format(Loc.I["ov_os"], _os.Caption, _os.Build) : _os.Caption;
        OverviewSummary = $"{osLine}     ·     {Environment.MachineName}     ·     {string.Format(Loc.I["ov_uptime"], uptime)}";
    }

    // ---------- приветствие + подсказка «Обзора» ----------
    public string UserName { get; } = Environment.UserName;

    private string _greeting = "";
    public string Greeting { get => _greeting; private set => Set(ref _greeting, value); }

    private void UpdateGreeting()
    {
        int h = DateTime.Now.Hour;
        Greeting = Loc.I[h is >= 5 and < 12 ? "greet_morning" : h is >= 12 and < 18 ? "greet_day"
                       : h is >= 18 and < 23 ? "greet_evening" : "greet_night"];
    }

    private bool _hasHint;
    public bool HasHint { get => _hasHint; private set => Set(ref _hasHint, value); }
    private string _hintText = "";
    public string HintText { get => _hintText; private set => Set(ref _hintText, value); }
    private string _hintButton = "";
    public string HintButton { get => _hintButton; private set => Set(ref _hintButton, value); }

    /// <summary>Куда ведёт кнопка подсказки: "clean" (системный диск) или "files" (остальные).</summary>
    public string HintTarget { get; private set; } = "";
    private string _hintDrive = "";

    // подсказка появляется только когда есть реальный повод: диск заполнен на 90% и больше
    private void UpdateHint()
    {
        var full = Disks.Where(d => d.Percent >= 90).ToList();
        if (full.Count == 0) { HasHint = false; return; }

        string sys = (System.IO.Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").TrimEnd('\\');
        var sysDisk = full.FirstOrDefault(d => d.Name.TrimEnd('\\').Equals(sys, StringComparison.OrdinalIgnoreCase));

        if (sysDisk != null)
        {
            HintTarget = "clean";
            HintText = string.Format(Loc.I["hint_sys"], sysDisk.Name.TrimEnd('\\'), (int)sysDisk.Percent);
            HintButton = Loc.I["hint_go_clean"];
        }
        else
        {
            HintTarget = "files";
            _hintDrive = full[0].Name.TrimEnd('\\');
            HintText = full.Count == 1
                ? string.Format(Loc.I["hint_disk"], _hintDrive, (int)full[0].Percent)
                : string.Format(Loc.I["hint_disks"], string.Join(", ", full.Select(d => d.Name.TrimEnd('\\'))));
            HintButton = Loc.I["hint_go_files"];
        }
        HasHint = true;
    }

    /// <summary>Выбрать в «Поиске файлов» диск из подсказки.</summary>
    public void SelectHintDrive() => SelectDriveByRoot(_hintDrive);

    /// <summary>Выбрать в «Поиске файлов» конкретный диск по букве/корню (например «C:\»).</summary>
    public void SelectDriveByRoot(string root)
    {
        if (string.IsNullOrWhiteSpace(root)) return;
        var d = Drives.FirstOrDefault(x => x.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase));
        if (d != null) SelectedDrive = d;
    }

    private void UpdateLiveStats()
    {
        var (total, used, ramPct) = Native.GetMemory();
        CpuPercent = Native.GetCpuUsage();
        RamPercent = ramPct;
        RamDetail = $"{Format.Bytes((long)used)} / {Format.Bytes((long)total)}";
        UpdateOverviewSummary();
        UpdateTileValues(pushCpuRam: true, pushGpu: false);

        // GPU тяжелее (WMI + nvidia-smi) - обновляем реже и в фоне
        if (_gpuTick++ % 3 == 0) _ = RefreshGpuAsync();
    }

    private async Task RefreshGpuAsync()
    {
        if (_gpuBusy) return;
        _gpuBusy = true;
        try
        {
            var stats = await Task.Run(GpuService.Read);
            if (stats.Count != Gpus.Count)
            {
                Gpus.Clear();
                foreach (var s in stats) Gpus.Add(new GpuVm(s));
                RebuildTiles();              // изменилось число плиток
            }
            else
            {
                for (int i = 0; i < stats.Count; i++) Gpus[i].Update(stats[i]);
                UpdateTileValues(pushCpuRam: false, pushGpu: true);
            }
        }
        catch { /* GPU-данные не критичны */ }
        finally { _gpuBusy = false; }
    }

    // ---------- единая сетка плиток «Обзора» ----------
    private void RebuildTiles()
    {
        Tiles.Clear();

        Tiles.Add(new TileVm("", "")
        {
            Glyph = "⚙",
            HasWave = true,
            WavePeriodSec = 1.0,
            ClickAction = "diag_hw",
            Refresh = t =>
            {
                t.Title = Loc.I["tile_cpu"];
                t.Caption = Loc.I["cap_load"];
                t.Tooltip = Loc.I["tile_tip_hw"];
                t.Percent = CpuPercent;
                t.Line1 = CpuName;
                t.Line2 = CpuSpec;
            }
        });

        Tiles.Add(new TileVm("", "")
        {
            Glyph = "🧠",
            HasWave = true,
            WavePeriodSec = 1.0,
            ClickAction = "diag_hw",
            Refresh = t =>
            {
                t.Title = Loc.I["tile_ram"];
                t.Caption = Loc.I["cap_used"];
                t.Tooltip = Loc.I["tile_tip_hw"];
                t.Percent = RamPercent;
                t.Line1 = RamDetail;
                t.Line2 = RamSpec;
            }
        });

        foreach (var g in Gpus)
        {
            var gpu = g;
            Tiles.Add(new TileVm("", "")
            {
                Glyph = "🎮",
                HasWave = true,
                WavePeriodSec = 3.0,
                ClickAction = "diag_hw",
                Refresh = t =>
                {
                    t.Title = Loc.I["tile_gpu"];
                    t.Caption = Loc.I["cap_load"];
                    t.Tooltip = Loc.I["tile_tip_hw"];
                    t.Line1 = gpu.Name;
                    t.Percent = gpu.UsagePercent;
                    t.Line2 = gpu.Detail.Length > 0 ? $"🌡 {gpu.TempText}  ·  {gpu.Detail}" : $"🌡 {gpu.TempText}";
                }
            });
        }

        foreach (var d in Disks)
        {
            var disk = d;
            Tiles.Add(new TileVm("", "")
            {
                Glyph = "💽",
                ClickAction = "files_disk",
                ClickTag = disk.Name,
                Refresh = t =>
                {
                    t.Title = $"{Loc.I["tile_disk"]} {disk.Name}";
                    t.Caption = Loc.I["cap_used"];
                    t.Tooltip = Loc.I["tile_tip_disk"];
                    t.Percent = disk.Percent;
                    t.Line1 = disk.Detail;
                    t.Line2 = string.Format(Loc.I["tile_free"], Format.Bytes(disk.FreeBytes));
                }
            });
        }

        // батарея - только если она есть (ноутбук)
        var pwr = Native.GetPowerStatus();
        if (pwr.ok && pwr.percent >= 0)
        {
            Tiles.Add(new TileVm("", "")
            {
                Glyph = "🔋",
                ClickAction = "diag_bat",
                Refresh = t =>
                {
                    var ps = Native.GetPowerStatus();
                    int pct = ps.percent < 0 ? 0 : ps.percent;
                    t.Title = Loc.I["tile_battery"];
                    t.Caption = Loc.I["bat_charge"];
                    t.Tooltip = Loc.I["tile_tip_bat"];
                    t.Percent = pct;
                    t.Line1 = ps.charging ? Loc.I["bat_st_charging"] : ps.onAc ? Loc.I["bat_st_ac"] : Loc.I["bat_st_batt"];
                    t.Line2 = BatteryPresent ? $"{Loc.I["bat_wear"]} {BatWear}" : Loc.I["tile_more"];
                    // мало заряда = плохо (обратная логика)
                    t.AccentOverride = pct <= 15 ? FrozenBrush(0xE5, 0x48, 0x4D)
                        : pct <= 40 ? FrozenBrush(0xDD, 0xB4, 0x4B) : FrozenBrush(0x3D, 0xD6, 0x8C);
                }
            });
        }

        UpdateTileValues(pushCpuRam: false, pushGpu: false);
    }

    private void UpdateTileValues(bool pushCpuRam = false, bool pushGpu = false)
    {
        foreach (var t in Tiles)
        {
            t.Refresh?.Invoke(t);
            if (pushCpuRam && t.HasWave && t.WavePeriodSec <= 1.5) t.PushTick();
            if (pushGpu && t.HasWave && t.WavePeriodSec > 1.5) t.PushTick();
        }
        UpdateGreeting();
        UpdateHint();
    }

    private void RefreshDisks()
    {
        var stats = SystemStatsService.GetDisks();
        Disks.Clear();
        foreach (var s in stats)
            Disks.Add(new DiskVm(s));
        RebuildTiles();
        UpdateLiveStats();
    }

    // ---------- Здоровье дисков (S.M.A.R.T.) ----------
    private string _healthNote = "…";
    public string HealthNote { get => _healthNote; private set => Set(ref _healthNote, value); }

    private List<Models.DiskHealth> _diskModels = new();

    /// <summary>
    /// При первом открытии вкладки диски, прочитанные другой вкладкой за последние 2 минуты, не опрашиваем заново.
    /// Кнопки «Обновить» / «Проверить заново» всегда читают свежие (TimeSpan.Zero).
    /// </summary>
    private static readonly TimeSpan AutoDiskMaxAge = TimeSpan.FromMinutes(2);

    private async Task LoadDiskHealthAsync(TimeSpan maxAge)
    {
        try
        {
            _diskModels = await Task.Run(() => DiskHealthService.GetDisks(maxAge));
        }
        catch
        {
            _diskModels = new();
        }
        RebuildDiskHealthVms();
    }

    private void RebuildDiskHealthVms()
    {
        DiskHealth.Clear();
        foreach (var d in _diskModels)
            DiskHealth.Add(new DiskHealthVm(d));

        HealthNote = _diskModels.Count == 0
            ? Loc.I["dh_note_empty"]
            : string.Format(Loc.I["dh_note"], _diskModels.Count);
        RebuildDiagTiles();
    }

    // ---------- Проверка состояния ПК ----------
    private int _score;
    public int Score { get => _score; private set { if (Set(ref _score, value)) { OnPropertyChanged(nameof(ScoreText)); OnPropertyChanged(nameof(ScoreVerdict)); OnPropertyChanged(nameof(ScoreBrush)); } } }
    public string ScoreText => $"{Score}";
    public string ScoreVerdict => Score >= 85 ? Loc.I["verdict_great"]
        : Score >= 65 ? Loc.I["verdict_good"]
        : Score >= 40 ? Loc.I["verdict_attention"] : Loc.I["verdict_bad"];
    public Brush ScoreBrush => Score >= 85
        ? new SolidColorBrush(Color.FromRgb(0x3D, 0xD6, 0x8C))
        : Score >= 50
            ? new SolidColorBrush(Color.FromRgb(0xDD, 0xB4, 0x4B))
            : new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));

    private bool _healthChecking;
    public bool HealthChecking { get => _healthChecking; private set => Set(ref _healthChecking, value); }

    // Сводка по уровням (под кругом-баллом)
    private int _healthBad, _healthWarn, _healthOk;
    public int HealthBad { get => _healthBad; private set => Set(ref _healthBad, value); }
    public int HealthWarn { get => _healthWarn; private set => Set(ref _healthWarn, value); }
    public int HealthOk { get => _healthOk; private set => Set(ref _healthOk, value); }

    private string _healthCheckNote = Loc.I["note_healthcheck"];
    public string HealthCheckNote { get => _healthCheckNote; private set => Set(ref _healthCheckNote, value); }

    private async Task RunHealthCheckAsync(TimeSpan diskMaxAge)
    {
        HealthChecking = true;
        HealthCheckNote = Loc.I["note_healthcheck"];
        try
        {
            var (score, items) = await Task.Run(() => HealthCheckService.Run(diskMaxAge));
            Score = score;
            HealthBad = items.Count(i => i.Level == CheckLevel.Bad);
            HealthWarn = items.Count(i => i.Level == CheckLevel.Warning);
            HealthOk = items.Count(i => i.Level is CheckLevel.Good or CheckLevel.Info);

            static int Rank(CheckLevel l) => l switch
            {
                CheckLevel.Bad => 0, CheckLevel.Warning => 1, CheckLevel.Good => 2, _ => 3,
            };
            string Glyph(string cat) =>
                cat == Loc.I["hc_mem"] ? "🧠"
                : cat == Loc.I["hc_disks"] ? "💽"
                : cat == Loc.I["hc_sec"] ? "🛡"
                : cat == Loc.I["hc_hw"] ? "🔧"
                : cat == Loc.I["hc_sys"] ? "💻" : "•";

            // секции по категориям: категории с проблемами выше, внутри секции - проблемы выше
            var sections = items
                .GroupBy(i => i.Category)
                .Select(g =>
                {
                    var sec = new HealthSection { Title = g.Key, Glyph = Glyph(g.Key) };
                    foreach (var it in g.OrderBy(i => Rank(i.Level))) sec.Items.Add(it);
                    return (sec, worst: g.Min(i => Rank(i.Level)), count: g.Count());
                })
                .OrderBy(t => t.worst).ThenByDescending(t => t.count)
                .Select(t => t.sec)
                .ToList();

            // раскладка по двум колонкам: каждую секцию - в колонку с меньшим числом пунктов
            Health.Clear(); HealthColLeft.Clear(); HealthColRight.Clear();
            int leftCount = 0, rightCount = 0;
            foreach (var sec in sections)
            {
                foreach (var it in sec.Items) Health.Add(it);
                if (leftCount <= rightCount) { HealthColLeft.Add(sec); leftCount += sec.Items.Count; }
                else { HealthColRight.Add(sec); rightCount += sec.Items.Count; }
            }
            int problems = HealthBad + HealthWarn;
            HealthCheckNote = problems == 0
                ? Loc.I["hc_ok"]
                : string.Format(Loc.I["hc_found"], problems);
        }
        catch (Exception ex)
        {
            HealthCheckNote = string.Format(Loc.I["hc_err"], ex.Message);
        }
        finally { HealthChecking = false; }
    }

    // ---------- Автозагрузка ----------
    private StartupEntryVm? _selectedStartup;
    public StartupEntryVm? SelectedStartup
    {
        get => _selectedStartup;
        set
        {
            if (!Set(ref _selectedStartup, value)) return;
            EnableStartupCommand.RaiseCanExecuteChanged();
            DisableStartupCommand.RaiseCanExecuteChanged();
            DeleteStartupCommand.RaiseCanExecuteChanged();
        }
    }

    private string _startupNote = Loc.I["su_default"];
    public string StartupNote { get => _startupNote; private set => Set(ref _startupNote, value); }

    private async Task LoadStartupAsync()
    {
        List<Models.StartupEntry> entries;
        try { entries = await Task.Run(StartupService.GetEntries); }
        catch (Exception ex) { StartupNote = string.Format(Loc.I["err"], ex.Message); return; }

        StartupEntries.Clear();
        foreach (var e in entries) StartupEntries.Add(new StartupEntryVm(e));
        SelectedStartup = null;
        int on = StartupEntries.Count(x => x.Enabled);
        StartupNote = string.Format(Loc.I["su_count"], StartupEntries.Count, on);
    }

    private void ToggleStartup(bool enable)
    {
        var sel = SelectedStartup;
        if (sel is null) return;
        bool ok = StartupService.SetEnabled(sel.Entry, enable);
        if (ok)
        {
            sel.Enabled = enable;
            StartupNote = string.Format(Loc.I[enable ? "su_on" : "su_off"], sel.Name);
        }
        else
        {
            StartupNote = string.Format(Loc.I[sel.NeedsAdmin ? "su_fail_admin" : "su_fail"], sel.Name);
        }
    }

    private void DeleteStartup()
    {
        var sel = SelectedStartup;
        if (sel is null) return;
        if (System.Windows.MessageBox.Show(
                string.Format(Loc.I["su_del_q"], sel.Name),
                "NakClean", System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes)
            return;

        bool ok = StartupService.Delete(sel.Entry);
        if (ok) { StartupEntries.Remove(sel); StartupNote = string.Format(Loc.I["su_deleted"], sel.Name); }
        else StartupNote = string.Format(Loc.I[sel.NeedsAdmin ? "su_del_fail_admin" : "su_del_fail"], sel.Name);
    }

    // ---------- Удаление программ ----------
    private InstalledAppVm? _selectedApp;
    public InstalledAppVm? SelectedApp
    {
        get => _selectedApp;
        set
        {
            if (!Set(ref _selectedApp, value)) return;
            UninstallCommand.RaiseCanExecuteChanged();
            RepairCommand.RaiseCanExecuteChanged();
            RenameCommand.RaiseCanExecuteChanged();
            RemoveEntryCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>Заголовки «Удаления программ» (общий вид сортировки); по умолчанию - по имени.</summary>
    public ColumnSort AppsSort { get; }

    private void Repair()
    {
        var sel = SelectedApp;
        if (sel is null || !sel.CanRepair) return;
        AppsNote = string.Format(Loc.I[InstalledAppsService.Repair(sel.App) ? "ap_repair_ok" : "ap_repair_no"], sel.Name);
    }

    private void RenameApp()
    {
        var sel = SelectedApp;
        if (sel is null) return;
        string newName = Microsoft.VisualBasic.Interaction.InputBox(
            Loc.I["ap_rename_prompt"], Loc.I["un_rename"], sel.Name);
        if (string.IsNullOrWhiteSpace(newName) || newName == sel.Name) return;

        if (InstalledAppsService.Rename(sel.App, newName.Trim()))
        {
            sel.RefreshName();
            AppsView.Refresh();
            AppsNote = Loc.I["ap_renamed"];
        }
        else AppsNote = Loc.I["ap_rename_fail"];
    }

    private void RemoveAppEntry()
    {
        var sel = SelectedApp;
        if (sel is null) return;
        if (System.Windows.MessageBox.Show(
                string.Format(Loc.I["ap_remove_q"], sel.Name),
                "NakClean", System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes)
            return;

        if (InstalledAppsService.RemoveEntry(sel.App))
        {
            Apps.Remove(sel);
            AppsView.Refresh();
            AppsNote = Loc.I["ap_removed"];
        }
        else AppsNote = Loc.I["ap_remove_fail"];
    }

    private string _appSearch = "";
    public string AppSearch
    {
        get => _appSearch;
        set { if (Set(ref _appSearch, value)) AppsView.Refresh(); }
    }

    private string _appsNote = Loc.I["ap_default"];
    public string AppsNote { get => _appsNote; private set => Set(ref _appsNote, value); }

    private bool AppFilter(object o)
    {
        if (string.IsNullOrWhiteSpace(AppSearch)) return true;
        var a = (InstalledAppVm)o;
        return a.Name.Contains(AppSearch, StringComparison.OrdinalIgnoreCase)
            || a.Publisher.Contains(AppSearch, StringComparison.OrdinalIgnoreCase);
    }

    private async Task LoadAppsAsync()
    {
        List<Models.InstalledApp> apps;
        try { apps = await Task.Run(InstalledAppsService.GetApps); }
        catch (Exception ex) { AppsNote = string.Format(Loc.I["err"], ex.Message); return; }

        Apps.Clear();
        foreach (var a in apps) Apps.Add(new InstalledAppVm(a));
        AppsView.Refresh();
        AppsNote = string.Format(Loc.I["ap_count"], Apps.Count);
    }

    private void Uninstall()
    {
        var sel = SelectedApp;
        if (sel is null || !sel.CanUninstall) return;
        if (System.Windows.MessageBox.Show(
                string.Format(Loc.I["ap_uninst_q"], sel.Name),
                "NakClean", System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes)
            return;

        // снимок ДО удаления: после деинсталлятора записи программы в реестре уже не будет
        var print = sel.App.IsUwp ? null : LeftoverService.Print(sel.App);
        bool ok = InstalledAppsService.LaunchUninstall(sel.App);
        AppsNote = string.Format(Loc.I[!ok ? "ap_uninst_fail" : print != null ? "ap_uninst_ok" : "ap_uninst_ok_uwp"], sel.Name);
        if (ok && print != null) _ = WatchUninstallAsync(sel.App, print);
    }

    // ---------- Реестр ----------
    private bool _regBusy;
    public bool RegBusy
    {
        get => _regBusy;
        private set
        {
            if (!Set(ref _regBusy, value)) return;
            ScanRegistryCommand.RaiseCanExecuteChanged();
            FixRegistryCommand.RaiseCanExecuteChanged();
        }
    }

    private string _regNote = Loc.I["note_reg"];
    public string RegNote { get => _regNote; private set => Set(ref _regNote, value); }

    private async Task ScanRegistryAsync()
    {
        var ids = RegOptions.Where(o => o.Selected).Select(o => o.Id).ToHashSet();
        if (ids.Count == 0) { RegNote = Loc.I["reg_nocat"]; return; }

        RegBusy = true;
        RegNote = Loc.I["reg_scanning"];
        try
        {
            var found = await Task.Run(() => RegistryScanService.Scan(ids));
            RegIssues.Clear();
            foreach (var i in found) RegIssues.Add(new RegistryIssueVm(i));
            RegNote = found.Count == 0
                ? Loc.I["reg_clean"]
                : string.Format(Loc.I["reg_found"], found.Count);
        }
        catch (Exception ex) { RegNote = string.Format(Loc.I["reg_scan_err"], ex.Message); }
        finally
        {
            RegBusy = false;
            FixRegistryCommand.RaiseCanExecuteChanged();
        }
    }

    private async Task FixRegistryAsync()
    {
        var selected = RegIssues.Where(i => i.Selected).ToList();
        if (selected.Count == 0) { RegNote = Loc.I["reg_nofix"]; return; }

        if (System.Windows.MessageBox.Show(
                string.Format(Loc.I["reg_fix_q"], selected.Count),
                Loc.I["reg_fix_title"],
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning) != System.Windows.MessageBoxResult.Yes)
            return;

        RegBusy = true;
        RegNote = Loc.I["reg_fixing"];
        var issues = selected.Select(s => s.Issue).ToList();
        try
        {
            // удаляем только то, чья копия реально сохранилась; остальное остаётся в списке
            var (backup, saved, del, fail) = await Task.Run(() =>
            {
                var (b, s) = RegistryFixService.Backup(issues);
                var (d, f) = RegistryFixService.Delete(s);
                return (b, s, d, f + issues.Count - s.Count);
            });

            var savedSet = saved.ToHashSet();
            foreach (var vm in selected.Where(v => savedSet.Contains(v.Issue))) RegIssues.Remove(vm);
            RefreshBackups();
            RegNote = string.Format(Loc.I["reg_removed"], del)
                      + (fail > 0 ? string.Format(Loc.I["reg_failed"], fail) : "")
                      + Loc.I["reg_backup_saved"];

            System.Windows.MessageBox.Show(
                string.Format(Loc.I["reg_done_box"], del, fail, backup),
                "NakClean", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
        }
        catch (RegistryFixService.BackupFailedException)
        {
            RegNote = Loc.I["reg_nobackup"];
            ToastService.Warn(RegNote);
        }
        catch (Exception ex) { RegNote = string.Format(Loc.I["reg_fix_err"], ex.Message); }
        finally
        {
            RegBusy = false;
            FixRegistryCommand.RaiseCanExecuteChanged();
        }
    }

    // ---------- Резервные копии реестра ----------
    public ObservableCollection<RegBackupVm> RegBackups { get; } = new();

    private RegBackupVm? _selectedBackup;
    public RegBackupVm? SelectedBackup
    {
        get => _selectedBackup;
        set { if (Set(ref _selectedBackup, value)) { RestoreBackupCommand.RaiseCanExecuteChanged(); DeleteBackupCommand.RaiseCanExecuteChanged(); } }
    }

    public bool HasBackups => RegBackups.Count > 0;
    public bool NoBackups => RegBackups.Count == 0;

    private string _backupNote = Loc.I["rb_note"];
    public string BackupNote { get => _backupNote; private set => Set(ref _backupNote, value); }

    public void RefreshBackups()
    {
        RegBackups.Clear();
        foreach (var b in RegistryFixService.ListBackups()) RegBackups.Add(new RegBackupVm(b));
        SelectedBackup = null;
        OnPropertyChanged(nameof(HasBackups));
        OnPropertyChanged(nameof(NoBackups));
    }

    private async Task RestoreBackupAsync()
    {
        var sel = SelectedBackup;
        if (sel is null) return;
        if (System.Windows.MessageBox.Show(
                string.Format(Loc.I["rb_restore_q"], sel.WhenText),
                "NakClean", System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes)
            return;

        bool ok = await Task.Run(() => RegistryFixService.Restore(sel.Backup.Path));
        BackupNote = string.Format(Loc.I[ok ? "rb_restored" : "rb_restore_fail"], sel.WhenText);
        if (ok) ToastService.Ok(BackupNote); else ToastService.Error(BackupNote);
    }

    private void DeleteBackup()
    {
        var sel = SelectedBackup;
        if (sel is null) return;
        if (System.Windows.MessageBox.Show(
                string.Format(Loc.I["rb_del_q"], sel.WhenText),
                "NakClean", System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes)
            return;

        if (FileEnumerator.DeleteToRecycle(sel.Backup.Path))
        {
            RegBackups.Remove(sel);
            OnPropertyChanged(nameof(HasBackups));
            OnPropertyChanged(nameof(NoBackups));
            BackupNote = string.Format(Loc.I["rb_deleted"], sel.WhenText);
        }
    }

    private void OpenBackupFolder()
    {
        try
        {
            System.IO.Directory.CreateDirectory(RegistryFixService.BackupDir);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(RegistryFixService.BackupDir) { UseShellExecute = true });
        }
        catch { }
    }

    // ---------- Запланированные задачи ----------
    private TaskEntryVm? _selectedTask;
    public TaskEntryVm? SelectedTask { get => _selectedTask; set => Set(ref _selectedTask, value); }

    private string _tasksNote = Loc.I["tk_default"];
    public string TasksNote { get => _tasksNote; private set => Set(ref _tasksNote, value); }

    private async Task LoadTasksAsync()
    {
        List<Services.ScheduledTaskEntry> tasks;
        try { tasks = await Task.Run(ScheduledTaskService.GetTasks); }
        catch (Exception ex) { TasksNote = string.Format(Loc.I["err"], ex.Message); return; }
        Tasks.Clear();
        foreach (var t in tasks) Tasks.Add(new TaskEntryVm(t));
        SelectedTask = null;
        TasksNote = string.Format(Loc.I["tk_count"], Tasks.Count, Tasks.Count(x => x.Enabled));
    }

    private void ToggleTask(bool enable)
    {
        var sel = SelectedTask;
        if (sel is null) return;
        if (ScheduledTaskService.SetEnabled(sel.Path, enable))
        {
            sel.Enabled = enable;
            TasksNote = string.Format(Loc.I[enable ? "tk_on" : "tk_off"], sel.Name);
        }
        else TasksNote = string.Format(Loc.I["tk_fail"], sel.Name);
    }

    private void DeleteTask()
    {
        var sel = SelectedTask;
        if (sel is null) return;
        if (System.Windows.MessageBox.Show(
                string.Format(Loc.I["tk_del_q"], sel.Name), "NakClean",
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question)
            != System.Windows.MessageBoxResult.Yes) return;
        if (ScheduledTaskService.Delete(sel.Path)) { Tasks.Remove(sel); TasksNote = Loc.I["tk_deleted"]; }
        else TasksNote = Loc.I["tk_del_fail"];
    }

    // ---------- Службы Windows ----------
    private ServiceEntryVm? _selectedService;
    public ServiceEntryVm? SelectedService { get => _selectedService; set => Set(ref _selectedService, value); }

    private string _servicesSearch = "";
    public string ServicesSearch
    {
        get => _servicesSearch;
        set { if (Set(ref _servicesSearch, value)) ServicesView.Refresh(); }
    }

    private string _servicesNote = Loc.I["sv_default"];
    public string ServicesNote { get => _servicesNote; private set => Set(ref _servicesNote, value); }

    private bool ServiceFilter(object o)
    {
        if (string.IsNullOrWhiteSpace(ServicesSearch)) return true;
        var s = (ServiceEntryVm)o;
        return s.DisplayName.Contains(ServicesSearch, StringComparison.OrdinalIgnoreCase)
            || s.Name.Contains(ServicesSearch, StringComparison.OrdinalIgnoreCase);
    }

    private async Task LoadServicesAsync()
    {
        List<Services.ServiceEntry> svcs;
        try { svcs = await Task.Run(ServicesService.GetServices); }
        catch (Exception ex) { ServicesNote = string.Format(Loc.I["err"], ex.Message); return; }
        Services.Clear();
        foreach (var s in svcs) Services.Add(new ServiceEntryVm(s));
        ServicesView.Refresh();
        ServicesNote = string.Format(Loc.I["sv_count"], Services.Count);
    }

    private async void ToggleService(bool enable)
    {
        var sel = SelectedService;
        if (sel is null) return;
        if (System.Windows.MessageBox.Show(
                string.Format(Loc.I[enable ? "sv_enable_q" : "sv_disable_q"], sel.DisplayName),
                Loc.I["sv_title"], System.Windows.MessageBoxButton.YesNo,
                enable ? System.Windows.MessageBoxImage.Question : System.Windows.MessageBoxImage.Warning)
            != System.Windows.MessageBoxResult.Yes) return;

        ServicesNote = Loc.I["sv_applying"];
        bool ok = await Task.Run(() => enable ? ServicesService.Enable(sel.Entry) : ServicesService.Disable(sel.Entry));

        // перечитываем НАСТОЯЩЕЕ состояние из системы - без догадок
        var fresh = await Task.Run(() => ServicesService.QueryState(sel.Name));
        if (fresh is { } f)
        {
            sel.Entry.State = f.state;
            sel.Entry.StartMode = f.startMode;
            sel.Refresh();
        }

        if (!ok)
        {
            ServicesNote = string.Format(Loc.I["sv_fail"], sel.DisplayName);
            return;
        }

        bool running = sel.Entry.State.Equals("Running", StringComparison.OrdinalIgnoreCase);
        ServicesNote = string.Format(Loc.I[enable
            ? (running ? "sv_on_run" : "sv_on_notrun")
            : (running ? "sv_off_run" : "sv_off_stop")], sel.DisplayName);
    }

    // ---------- Контекстное меню ----------
    private ContextMenuEntryVm? _selectedContext;
    public ContextMenuEntryVm? SelectedContext { get => _selectedContext; set => Set(ref _selectedContext, value); }

    private string _contextNote = Loc.I["cx_default"];
    public string ContextNote { get => _contextNote; private set => Set(ref _contextNote, value); }

    private async Task LoadContextAsync()
    {
        List<Services.ContextMenuEntry> items;
        try { items = await Task.Run(ContextMenuService.GetEntries); }
        catch (Exception ex) { ContextNote = string.Format(Loc.I["err"], ex.Message); return; }
        ContextItems.Clear();
        foreach (var i in items) ContextItems.Add(new ContextMenuEntryVm(i));
        SelectedContext = null;
        ContextNote = string.Format(Loc.I["cx_count"], ContextItems.Count, ContextItems.Count(x => x.Enabled));
    }

    private void ToggleContext(bool enable)
    {
        var sel = SelectedContext;
        if (sel is null) return;
        if (ContextMenuService.SetEnabled(sel.Entry, enable))
        {
            sel.Enabled = enable;
            ContextNote = string.Format(Loc.I[enable ? "cx_on" : "cx_off"], sel.DisplayName);
        }
        else ContextNote = string.Format(Loc.I["cx_fail"], sel.DisplayName);
    }

    private void DeleteContext()
    {
        var sel = SelectedContext;
        if (sel is null) return;
        if (System.Windows.MessageBox.Show(
                string.Format(Loc.I["cx_del_q"], sel.DisplayName),
                "NakClean", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question)
            != System.Windows.MessageBoxResult.Yes) return;
        if (ContextMenuService.Delete(sel.Entry)) { ContextItems.Remove(sel); ContextNote = Loc.I["cx_deleted"]; }
        else ContextNote = Loc.I["cx_del_fail"];
    }

    // ---------- Оптимизация ----------
    private bool _optBusy;
    public bool OptBusy
    {
        get => _optBusy;
        private set
        {
            if (Set(ref _optBusy, value))
            {
                ApplyOptCommand.RaiseCanExecuteChanged();
                RevertOptCommand.RaiseCanExecuteChanged();
                RevertAllCommand.RaiseCanExecuteChanged();
                ApplyPrivacyCommand?.RaiseCanExecuteChanged();
                RevertPrivacyCommand?.RaiseCanExecuteChanged();
                RefreshPrivacyCommand?.RaiseCanExecuteChanged();
                RevertAllPrivacyCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    private bool _createRestore = true;
    public bool CreateRestore { get => _createRestore; set => Set(ref _createRestore, value); }

    private string _optNote = Loc.I["opt_note"];
    public string OptNote { get => _optNote; private set => Set(ref _optNote, value); }

    private async Task ApplyOptAsync(bool apply)
    {
        var sel = Tweaks.Where(t => t.Selected).ToList();
        if (sel.Count == 0) { OptNote = Loc.I["opt_none"]; return; }

        if (apply && sel.Any(t => t.Tweak.TierKey == OptimizationService.Max))
        {
            if (System.Windows.MessageBox.Show(
                    Loc.I["opt_max_q"],
                    Loc.I["opt_title"], System.Windows.MessageBoxButton.YesNo,
                    System.Windows.MessageBoxImage.Warning) != System.Windows.MessageBoxResult.Yes)
                return;
        }

        OptBusy = true;
        try
        {
            string restoreNote = "";
            if (apply && CreateRestore)
            {
                OptNote = Loc.I["opt_rp_creating"];
                var (rp, last) = await Task.Run(() => OptimizationService.CreateRestorePoint(Loc.I["opt_rp_name"]));
                string when = last?.ToString("g", System.Globalization.CultureInfo.GetCultureInfo(Loc.I.IsEn ? "en-US" : "ru-RU")) ?? "";
                restoreNote = rp switch
                {
                    RestorePointResult.Created => Loc.I["opt_rp_ok"],
                    RestorePointResult.RecentExists => string.Format(Loc.I["opt_rp_recent"], when),
                    _ => Loc.I["opt_rp_fail"],
                };

                // человек просил подстраховку, а её нет - без его согласия ничего не меняем
                if (rp == RestorePointResult.Failed &&
                    System.Windows.MessageBox.Show(Loc.I["opt_rp_fail_q"], Loc.I["opt_title"],
                        System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning,
                        System.Windows.MessageBoxResult.No) != System.Windows.MessageBoxResult.Yes)
                {
                    OptNote = Loc.I["opt_rp_fail_cancel"];
                    return;
                }
            }

            OptNote = Loc.I[apply ? "opt_applying" : "opt_reverting"];
            int done = 0, skipped = 0;
            foreach (var t in sel)
            {
                var tw = t.Tweak;
                if (apply)
                {
                    // снимок «как было» - только при первом применении (повторный был бы уже «после»)
                    bool ok = await Task.Run(() =>
                    {
                        string? snap = ChangeLogService.Get(tw.Id) is null ? tw.Snapshot() : null;
                        if (!tw.Apply()) return false;
                        ChangeLogService.Add(tw.Id, tw.NameKey, snap);
                        return true;
                    });
                    if (ok) done++;
                }
                else
                {
                    var r = await Task.Run(() => OptimizationService.RevertOne(tw));
                    if (r == RevertResult.Reverted) done++;
                    else if (r == RevertResult.NotApplied) skipped++;
                }
                t.RefreshStatus();
            }
            ReloadChangeLog();

            OptNote = (apply
                          ? string.Format(Loc.I["opt_applied_n"], done, sel.Count)
                          : string.Format(Loc.I["opt_reverted_n"], done, sel.Count - skipped)
                            + (skipped > 0 ? string.Format(Loc.I["opt_skipped"], skipped) : ""))
                      + restoreNote + Loc.I["opt_after"];
        }
        catch (Exception ex) { OptNote = string.Format(Loc.I["err"], ex.Message); }
        finally { OptBusy = false; }
    }

    // ---------- Журнал изменений + откат всего ----------
    public bool HasChanges => ChangeLog.Count > 0;

    private string _changesNote = "";
    public string ChangesNote { get => _changesNote; private set => Set(ref _changesNote, value); }

    private void ReloadChangeLog()
    {
        ChangeLog.Clear();
        PrivacyChangeLog.Clear();
        foreach (var e in ChangeLogService.Load())
        {
            var vm = new ChangeEntryVm(e);
            if (IsPrivacyTweakId(e.Id)) PrivacyChangeLog.Add(vm);
            else ChangeLog.Add(vm);
        }
        OnPropertyChanged(nameof(HasChanges));
        ChangesNote = string.Format(Loc.I["chg_count"], ChangeLog.Count);
        RevertAllCommand.RaiseCanExecuteChanged();

        OnPropertyChanged(nameof(HasPrivacyChanges));
        PrivacyChangesNote = string.Format(Loc.I["chg_count"], PrivacyChangeLog.Count);
        RevertAllPrivacyCommand?.RaiseCanExecuteChanged();
    }

    private Task RevertAllAsync() => RevertScopeAsync(privacyOnly: false);

    private async Task RevertScopeAsync(bool privacyOnly)
    {
        var entries = ChangeLogService.Load()
            .Where(e => IsPrivacyTweakId(e.Id) == privacyOnly)
            .ToList();
        if (entries.Count == 0) return;
        if (System.Windows.MessageBox.Show(
                string.Format(Loc.I["chg_confirm"], entries.Count), Loc.I["opt_title"],
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning)
            != System.Windows.MessageBoxResult.Yes) return;

        OptBusy = true;
        try
        {
            var byId = OptimizationService.BuildAllTweaks().ToDictionary(t => t.Id);
            int done = 0, failed = 0;
            await Task.Run(() =>
            {
                foreach (var e in entries)
                {
                    if (!byId.TryGetValue(e.Id, out var t)) { failed++; continue; }
                    if (OptimizationService.RevertOne(t) == RevertResult.Failed) failed++; else done++;
                }
            });
            ReloadChangeLog();
            foreach (var t in Tweaks) t.RefreshStatus();
            if (_privacyLoaded)
            {
                foreach (var t in PrivacyTweaks) t.RefreshStatus();
                RaisePrivacyStats();
                PrivacyView.Refresh();
            }
            string msg = string.Format(Loc.I["chg_reverted"], done)
                         + (failed > 0 ? string.Format(Loc.I["chg_failed"], failed) : "")
                         + Loc.I["opt_after"];
            if (privacyOnly) PrivacyNote = msg; else OptNote = msg;
        }
        catch (Exception ex)
        {
            string err = string.Format(Loc.I["err"], ex.Message);
            if (privacyOnly) PrivacyNote = err; else OptNote = err;
        }
        finally { OptBusy = false; }
    }

    // ---------- Поиск файлов (анализ диска в стиле WizTree) ----------
    private string _scanPath = "";
    public string ScanPath { get => _scanPath; set { if (Set(ref _scanPath, value)) OnPropertyChanged(nameof(TargetDisplay)); } }

    public string TargetDisplay => string.IsNullOrWhiteSpace(ScanPath) ? Loc.I["fs_notarget"] : ScanPath;

    private DriveItemVm? _selectedDrive;
    public DriveItemVm? SelectedDrive
    {
        get => _selectedDrive;
        set { if (Set(ref _selectedDrive, value) && value != null) ScanPath = value.Path; }
    }

    private bool _filesBusy;
    public bool FilesBusy
    {
        get => _filesBusy;
        private set
        {
            if (!Set(ref _filesBusy, value)) return;
            OnPropertyChanged(nameof(FilesIdle));
            AnalyzeCommand.RaiseCanExecuteChanged();
            BrowseFolderCommand.RaiseCanExecuteChanged();
        }
    }
    public bool FilesIdle => !FilesBusy;

    private string _scanStatus = Loc.I["note_scan"];
    public string ScanStatus { get => _scanStatus; private set => Set(ref _scanStatus, value); }

    // ---------- шапка анализа: подпись сверху, светлое число снизу ----------
    private long _scanDriveTotal, _scanDriveFree, _scanReserved = -1;
    public string StFiles { get; private set; } = "";
    public string StSize { get; private set; } = "";
    public string StAlloc { get; private set; } = "";
    public string StUsed { get; private set; } = "";
    public string StUsedSub { get; private set; } = "";
    public string StFree { get; private set; } = "";
    public string StReserved { get; private set; } = "";
    public bool HasScanStats { get; private set; }
    public bool HasScanDrive => HasScanStats && _scanDriveTotal > 0;
    public bool HasScanReserved => HasScanDrive && _scanReserved >= 0;

    private void UpdateScanStats()
    {
        HasScanStats = _scanRoot != null;
        if (_scanRoot != null)
        {
            StFiles = _scanFileCount.ToString("N0");
            StSize = Format.Bytes(_scanRoot.Size);
            StAlloc = Format.Bytes(_scanTotalAlloc);
        }
        if (_scanDriveTotal > 0)
        {
            long used = _scanDriveTotal - _scanDriveFree;
            StUsed = Format.Bytes(used);
            StUsedSub = string.Format(Loc.I["st_used_sub"], Format.Bytes(_scanDriveTotal), (used * 100.0 / _scanDriveTotal).ToString("0"));
            StFree = Format.Bytes(_scanDriveFree);
            StReserved = _scanReserved >= 0 ? Format.Bytes(_scanReserved) : "";
        }
        foreach (var p in new[] { nameof(StFiles), nameof(StSize), nameof(StAlloc), nameof(StUsed), nameof(StUsedSub),
                                  nameof(StFree), nameof(StReserved), nameof(HasScanStats), nameof(HasScanDrive), nameof(HasScanReserved) })
            OnPropertyChanged(p);
    }

    private long _scanTotalSize;

    private IReadOnlyList<FileRowVm> _filesList = Array.Empty<FileRowVm>();
    public IReadOnlyList<FileRowVm> FilesList { get => _filesList; private set => Set(ref _filesList, value); }

    private FileRowVm? _selectedFile;
    public FileRowVm? SelectedFile { get => _selectedFile; set => Set(ref _selectedFile, value); }

    private void LoadDrives()
    {
        Drives.Clear();
        DriveItemVm? system = null;
        string sysRoot = System.IO.Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        foreach (var d in System.IO.DriveInfo.GetDrives())
        {
            if (!d.IsReady) continue;
            if (d.DriveType is not (System.IO.DriveType.Fixed or System.IO.DriveType.Removable)) continue;
            string used = d.TotalSize > 0 ? $"{Format.Bytes(d.TotalSize - d.TotalFreeSpace)} / {Format.Bytes(d.TotalSize)}" : "";
            string label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? Loc.I["fs_localdisk"] : d.VolumeLabel;
            var vm = new DriveItemVm { Path = d.RootDirectory.FullName, Display = $"{d.Name.TrimEnd('\\')} - {label} ({used})" };
            Drives.Add(vm);
            if (string.Equals(d.RootDirectory.FullName, sysRoot, StringComparison.OrdinalIgnoreCase)) system = vm;
        }
        SelectedDrive = system ?? (Drives.Count > 0 ? Drives[0] : null);
    }

    private void BrowseFolder()
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = Loc.I["fs_pickfolder"] };
        if (dlg.ShowDialog() == true)
        {
            _selectedDrive = null;
            OnPropertyChanged(nameof(SelectedDrive));
            ScanPath = dlg.FolderName;
        }
    }

    private async Task AnalyzeAsync()
    {
        string target = ScanPath;
        if (string.IsNullOrWhiteSpace(target) || !System.IO.Directory.Exists(target))
        { ScanStatus = Loc.I["fs_badpath"]; return; }

        FilesBusy = true;
        ScanStatus = Loc.I["fs_analyzing"];
        TreeRows.Clear();
        Extensions.Clear();
        FilesList = Array.Empty<FileRowVm>();
        MapRoot = null;
        try
        {
            var (res, files) = await Task.Run(() =>
            {
                var r = FileScanService.Scan(target, CancellationToken.None);
                var list = r.Files.Select(f => new FileRowVm(f)).ToList();
                return (r, list);
            });

            _scanTotalSize = res.TotalSize <= 0 ? 1 : res.TotalSize;
            _scanRoot = res.Root;
            _scanExts = res.Extensions;
            _scanTotalAlloc = res.TotalAlloc;
            _scanFileCount = res.FileCount;

            var rootRow = new TreeRowVm(new Child(res.Root), 0, _scanTotalSize, ToggleRow);
            TreeRows.Add(rootRow);
            ToggleRow(rootRow);              // авто-разворот первого уровня

            int i = 0;
            foreach (var e in res.Extensions) Extensions.Add(new ExtRowVm(e, _scanTotalSize, i++));

            FilesList = files;
            MapRoot = res.Root;

            _scanDriveTotal = res.DriveTotal;
            _scanDriveFree = res.DriveFree;
            // весь диск: занято на томе минус файлы на диске = резерв Windows под обновления + служебное NTFS
            _scanReserved = res.WholeDrive ? Math.Max(0, res.DriveUsed - res.TotalAlloc) : -1;
            UpdateScanStats();
            ScanStatus = string.Format(Loc.I["fs_done"], res.Elapsed.TotalSeconds.ToString("0.0"));
        }
        catch (Exception ex) { ScanStatus = string.Format(Loc.I["err"], ex.Message); }
        finally
        {
            FilesBusy = false;
            ReleaseMemory();
        }
    }

    /// <summary>
    /// Вернуть ОС память, которую .NET держит про запас после тяжёлых операций (буферы MFT, списки путей).
    /// Живые данные не трогаются - освобождается только уже ненужное.
    /// </summary>
    public static void ReleaseMemory()
    {
        // «Агрессивная» уборка: .NET отдаёт Windows ВСЮ свободную память, а не держит её про запас.
        // Замер 2026-10-21: обычная уборка оставляла процессу в 1,5-2 раза больше, чем весят данные
        // (оглавление 148 МБ данных → 300 МБ у процесса), агрессивная - почти ровно столько, сколько данные.
        // Зовём только после тяжёлых операций, поэтому её небольшая цена не важна.
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode =
            System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    // разворот/сворачивание строки в плоском дереве (как в WizTree)
    private void ToggleRow(TreeRowVm row)
    {
        int idx = TreeRows.IndexOf(row);
        if (idx < 0 || !row.HasChildren) return;

        if (row.IsExpanded)
        {
            // убрать все следующие строки глубже текущей
            int j = idx + 1;
            while (j < TreeRows.Count && TreeRows[j].Depth > row.Depth) TreeRows.RemoveAt(j);
            row.IsExpanded = false;
        }
        else
        {
            var children = row.Folder!.SortedChildren();
            int insert = idx + 1;
            foreach (var child in children)
                TreeRows.Insert(insert++, new TreeRowVm(child, row.Depth + 1, _scanTotalSize, ToggleRow));
            row.IsExpanded = true;
        }
    }

    // ---------- удаление в корзину из «Поиска файлов» ----------
    private TreeNode? _scanRoot;
    private List<ExtStat> _scanExts = new();
    private long _scanTotalAlloc;
    private int _scanFileCount;

    public void DeleteToRecycle(string path, IntPtr owner)
    {
        string name = System.IO.Path.GetFileName(path.TrimEnd('\\'));
        if (RecycleBin.IsProtected(path))
        {
            System.Windows.MessageBox.Show(string.Format(Loc.I["fs_del_protected"], name), "NakClean",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            return;
        }

        // что удаляем - для честного вопроса (размер, сколько файлов внутри)
        var (owner0, node) = LocateInScan(path);
        bool isFolder = System.IO.Directory.Exists(path);
        string question;
        if (isFolder)
        {
            question = node != null
                ? string.Format(Loc.I["fs_del_q_folder"], name, node.FileCount.ToString("N0"), Format.Bytes(node.Size))
                : string.Format(Loc.I["fs_del_q_folder_simple"], name);
        }
        else
        {
            long size = 0;
            try { size = new System.IO.FileInfo(path).Length; } catch { }
            question = string.Format(Loc.I["fs_del_q_file"], name, Format.Bytes(size));
        }

        if (System.Windows.MessageBox.Show(question, "NakClean", System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question) != System.Windows.MessageBoxResult.Yes)
            return;

        switch (RecycleBin.Move(path, owner))
        {
            case RecycleBin.Result.Cancelled:
                return;
            case RecycleBin.Result.Failed:
                ScanStatus = string.Format(Loc.I["fs_del_fail"], name);
                ToastService.Error(ScanStatus);
                return;
        }

        RemoveFromScan(path, owner0);
        RemovePathFromDuplicates(path);
        RefreshSearch();
        ScanStatus = string.Format(Loc.I["fs_del_done"], name);
        ToastService.Ok(string.Format(Loc.I["fs_del_toast"], name));
    }

    public async Task ShredFileAsync(string path)
    {
        string name = System.IO.Path.GetFileName(path.TrimEnd('\\'));
        if (RecycleBin.IsProtected(path))
        {
            System.Windows.MessageBox.Show(string.Format(Loc.I["fs_del_protected"], name), "NakClean",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            return;
        }
        if (System.IO.Directory.Exists(path) || !System.IO.File.Exists(path))
        {
            ToastService.Warn(Loc.I["fs_shred_only_file"]);
            return;
        }

        long size = 0;
        try { size = new System.IO.FileInfo(path).Length; } catch { }
        bool onSsd = FileShredderService.IsOnSsd(path);

        string ssdNote = onSsd ? ("\n\n" + Loc.I["fs_shred_ssd_note"]) : "";
        string question = string.Format(Loc.I["fs_shred_q"], name, Format.Bytes(size), ssdNote);

        if (System.Windows.MessageBox.Show(question, "NakClean",
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning,
                System.Windows.MessageBoxResult.No) != System.Windows.MessageBoxResult.Yes)
            return;

        var (owner0, _) = LocateInScan(path);
        ScanStatus = string.Format(Loc.I["fs_shred_working"], name);

        var res = await Task.Run(() => FileShredderService.ShredFile(path));
        switch (res)
        {
            case ShredResult.Success:
                RemoveFromScan(path, owner0);
                RemovePathFromDuplicates(path);
                RefreshSearch();
                ScanStatus = string.Format(Loc.I["fs_shred_done"], name);
                ToastService.Ok(string.Format(Loc.I["fs_shred_toast"], name));
                break;
            case ShredResult.Protected:
                System.Windows.MessageBox.Show(string.Format(Loc.I["fs_del_protected"], name), "NakClean",
                    System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                break;
            case ShredResult.NotRegularFile:
                ScanStatus = Loc.I["fs_shred_only_file"];
                ToastService.Warn(ScanStatus);
                break;
            case ShredResult.InUseOrDenied:
                ScanStatus = string.Format(Loc.I["fs_del_fail"], name);
                ToastService.Error(ScanStatus);
                break;
            default:
                ScanStatus = string.Format(Loc.I["fs_shred_fail"], name);
                ToastService.Error(ScanStatus);
                break;
        }
    }

    /// <summary>Найти в результате анализа папку-владельца и (если это папка) сам узел.</summary>
    private (TreeNode? Owner, TreeNode? Node) LocateInScan(string path)
    {
        if (_scanRoot is null) return (null, null);
        string rootPath = _scanRoot.FullPath.TrimEnd('\\');
        string full = path.TrimEnd('\\');
        if (!full.StartsWith(rootPath + "\\", StringComparison.OrdinalIgnoreCase)) return (null, null);

        var segs = full[(rootPath.Length + 1)..].Split('\\');
        var n = _scanRoot;
        for (int i = 0; i < segs.Length - 1; i++)
        {
            n = n.FindSub(segs[i]);
            if (n is null) return (null, null);
        }
        return (n, n.FindSub(segs[^1]));
    }

    /// <summary>Убрать удалённое из дерева, типов файлов, списка файлов и карты - без повторного анализа.</summary>
    private void RemoveFromScan(string path, TreeNode? owner)
    {
        string full = path.TrimEnd('\\');
        string name = System.IO.Path.GetFileName(full);
        var folder = owner?.FindSub(name);

        // типы файлов: вычесть всё, что было внутри
        if (folder != null) SubtractExts(folder);
        else
        {
            var fe = owner?.Files?.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            if (fe is { Name: not null } f) SubtractExt(f.Name, f.Size, f.Alloc);
        }

        var removed = owner?.RemoveChild(name);
        if (removed is { } r)
        {
            _scanTotalSize = Math.Max(1, _scanTotalSize - r.Size);
            _scanTotalAlloc -= r.Alloc;
            _scanFileCount -= r.Files;
        }

        // строки дерева: сама строка + всё раскрытое под ней
        for (int i = 0; i < TreeRows.Count; i++)
        {
            if (!string.Equals(TreeRows[i].FullPath.TrimEnd('\\'), full, StringComparison.OrdinalIgnoreCase)) continue;
            int depth = TreeRows[i].Depth;
            TreeRows.RemoveAt(i);
            while (i < TreeRows.Count && TreeRows[i].Depth > depth) TreeRows.RemoveAt(i);
            break;
        }
        foreach (var row in TreeRows) row.Refresh(_scanTotalSize);

        // плоский список файлов
        string prefix = full + "\\";
        FilesList = FilesList.Where(f => !string.Equals(f.Path, full, StringComparison.OrdinalIgnoreCase)
                                          && !f.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
        SelectedFile = null;

        // типы файлов - пересобрать панель
        _scanExts = _scanExts.Where(e => e.Files > 0).OrderByDescending(e => e.Size).ToList();
        Extensions.Clear();
        int k = 0;
        foreach (var e in _scanExts) Extensions.Add(new ExtRowVm(e, _scanTotalSize, k++));

        if (_scanRoot != null)
            UpdateScanStats();

        // карта: если открыта удалённая папка (или внутри неё) - подняться к родителю; перерисовать
        var map = MapRoot;
        if (map != null && folder != null)
            for (var n = map; n != null; n = n.Parent)
                if (ReferenceEquals(n, folder)) { map = folder.Parent; break; }
        MapRoot = null;
        MapRoot = map;
    }

    private void SubtractExts(TreeNode folder)
    {
        if (folder.Files != null) foreach (var f in folder.Files) SubtractExt(f.Name, f.Size, f.Alloc);
        if (folder.Sub != null) foreach (var s in folder.Sub.Values) SubtractExts(s);
    }

    private void SubtractExt(string fileName, long size, long alloc)
    {
        // так же, как при анализе (FileScanService): расширение в нижнем регистре или «без расширения»
        string ext = System.IO.Path.GetExtension(fileName);
        ext = string.IsNullOrEmpty(ext) ? Loc.I["fs_noext"] : ext.ToLowerInvariant();
        var es = _scanExts.FirstOrDefault(e => string.Equals(e.Ext, ext, StringComparison.OrdinalIgnoreCase));
        if (es is null) return;
        es.Size -= size;
        es.Alloc -= alloc;
        es.Files--;
    }

    /// <summary>Разворачивает дерево до узла по полному пути и возвращает его строку (для выделения).</summary>
    public TreeRowVm? RevealInTree(string fullPath)
    {
        if (TreeRows.Count == 0 || string.IsNullOrEmpty(fullPath)) return null;

        var row = TreeRows[0];                   // корень дерева
        string rootPath = row.FullPath;
        if (!fullPath.StartsWith(rootPath, StringComparison.OrdinalIgnoreCase)) return null;

        string rest = fullPath.Substring(rootPath.Length).TrimStart('\\');
        if (rest.Length == 0) return row;

        foreach (var seg in rest.Split('\\'))
        {
            if (row.HasChildren && !row.IsExpanded) ToggleRow(row);
            row = FindChildRow(row, seg);
            if (row is null) return null;
        }
        return row;
    }

    private TreeRowVm? FindChildRow(TreeRowVm parent, string childName)
    {
        int idx = TreeRows.IndexOf(parent);
        if (idx < 0) return null;
        for (int j = idx + 1; j < TreeRows.Count && TreeRows[j].Depth > parent.Depth; j++)
            if (TreeRows[j].Depth == parent.Depth + 1 &&
                string.Equals(TreeRows[j].Name, childName, StringComparison.OrdinalIgnoreCase))
                return TreeRows[j];
        return null;
    }

    // карта диска (treemap) - питается от того же результата анализа
    private TreeNode? _mapRoot;
    public TreeNode? MapRoot
    {
        get => _mapRoot;
        set { if (Set(ref _mapRoot, value)) { OnPropertyChanged(nameof(MapTitle)); MapUpCommand.RaiseCanExecuteChanged(); } }
    }

    public string MapTitle => MapRoot is null ? Loc.I["map_title"] : $"{MapRoot.FullPath} - {Format.Bytes(MapRoot.Size)}";

    // ---------- Состояние / итоги ----------
    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;
            ScanCommand.RaiseCanExecuteChanged();
            CleanCommand.RaiseCanExecuteChanged();
            RefreshCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(IsIdle));
        }
    }
    public bool IsIdle => !IsBusy;

    private string _status = Loc.I["note_status"];
    public string Status { get => _status; private set => Set(ref _status, value); }

    public long SelectedBytes => Categories.Where(c => c.Selected).Sum(c => c.SizeBytes);
    public string SelectedText => Format.Bytes(SelectedBytes);

    public long TotalScannedBytes => Categories.Sum(c => c.SizeBytes);
    public string TotalScannedText => Format.Bytes(TotalScannedBytes);

    private void OnCategoryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CleanCategory.Selected)
            or nameof(CleanCategory.SizeBytes))
        {
            OnPropertyChanged(nameof(SelectedBytes));
            OnPropertyChanged(nameof(SelectedText));
            OnPropertyChanged(nameof(TotalScannedBytes));
            OnPropertyChanged(nameof(TotalScannedText));
            CleanCommand.RaiseCanExecuteChanged();
        }
    }

    private void SetAll(bool value)
    {
        foreach (var c in Categories) c.Selected = value;
    }

    // ---------- Операции ----------
    private async Task ScanAsync()
    {
        IsBusy = true;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Status = Loc.I["cl_scanning"];
        try
        {
            foreach (var c in Categories)
            {
                c.IsBusy = true;
                // считаем в фоне, результат пишем уже в UI-потоке
                var (bytes, files) = await Task.Run(() => c.ScanCore(ct), ct);
                c.SizeBytes = bytes;
                c.FileCount = files;
                c.IsScanned = true;
                c.IsBusy = false;
            }
            Status = string.Format(Loc.I["cl_found"], TotalScannedText);
        }
        catch (OperationCanceledException)
        {
            Status = Loc.I["cl_cancelled"];
        }
        catch (Exception ex)
        {
            Status = string.Format(Loc.I["cl_scan_err"], ex.Message);
        }
        finally
        {
            foreach (var c in Categories) c.IsBusy = false;
            IsBusy = false;
        }
    }

    private async Task CleanAsync()
    {
        var selected = Categories.Where(c => c.Selected && c.SizeBytes > 0).ToList();
        if (selected.Count == 0) return;

        IsBusy = true;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        long freedTotal = 0;
        Status = Loc.I["cl_cleaning"];
        try
        {
            foreach (var c in selected)
            {
                c.IsBusy = true;
                freedTotal += await Task.Run(() => c.CleanCore(ct), ct);
                // пересчёт остатка - тоже в фоне, запись в UI-потоке
                var (bytes, files) = await Task.Run(() => c.ScanCore(ct), ct);
                c.SizeBytes = bytes;
                c.FileCount = files;
                c.IsBusy = false;
            }
            Status = string.Format(Loc.I["cl_done"], Format.Bytes(freedTotal));

            // кэш программ, которые были открыты (Telegram), не трогали - честно говорим, что делать
            var blocked = selected.Select(c => c.BlockedBy).OfType<string>().Distinct().ToList();
            if (blocked.Count > 0)
            {
                string note = string.Format(Loc.I["cl_blocked"], string.Join(", ", blocked));
                Status += note;
                ToastService.Warn(note.Trim());
            }
        }
        catch (OperationCanceledException)
        {
            Status = string.Format(Loc.I["cl_interrupted"], Format.Bytes(freedTotal));
        }
        catch (Exception ex)
        {
            Status = string.Format(Loc.I["cl_clean_err"], ex.Message);
            ToastService.Error(string.Format(Loc.I["cl_clean_err"], ex.Message));
        }
        finally
        {
            foreach (var c in selected) c.IsBusy = false;
            IsBusy = false;
            RefreshDisks();
            if (freedTotal > 0)
            {
                _sessionFreed += freedTotal;
                OnPropertyChanged(nameof(HasSessionFreed));
                OnPropertyChanged(nameof(SessionFreedLine));
                ToastService.Ok(string.Format(Loc.I["cl_done"], Format.Bytes(freedTotal)));
            }
        }
    }

    // ---------- Освобождено за сессию (до/после) ----------
    private long _sessionFreed;
    public bool HasSessionFreed => _sessionFreed > 0;
    public string SessionFreedLine => string.Format(Loc.I["sess_freed"], Format.Bytes(_sessionFreed));

    // ---------- Глубокая очистка (приватность) ----------
    public ObservableCollection<DeepCleanItemVm> DeepItems { get; } = new();

    private bool _deepBusy;
    public bool DeepBusy
    {
        get => _deepBusy;
        private set { if (Set(ref _deepBusy, value)) { ScanDeepCommand.RaiseCanExecuteChanged(); CleanDeepCommand.RaiseCanExecuteChanged(); } }
    }

    private string _deepNote = Loc.I["deep_note"];
    public string DeepNote { get => _deepNote; private set => Set(ref _deepNote, value); }

    private int _deepCleaned;
    public bool HasDeepCleaned => _deepCleaned > 0;
    public string DeepCleanedLine => string.Format(Loc.I["deep_cleaned"], _deepCleaned);

    private void BuildDeepClean()
    {
        foreach (var t in DeepCleanService.RegistryTraces())
        {
            var vm = new DeepCleanItemVm(t);
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(DeepCleanItemVm.Selected) or nameof(DeepCleanItemVm.Count))
                    CleanDeepCommand.RaiseCanExecuteChanged();
            };
            DeepItems.Add(vm);
        }
    }

    private async Task ScanDeepAsync()
    {
        DeepBusy = true;
        DeepNote = Loc.I["deep_scanning"];
        try
        {
            var items = DeepItems.ToList();
            var counts = await Task.Run(() => items.Select(i => i.CountOnly()).ToArray());
            int total = 0;
            for (int i = 0; i < items.Count; i++) { items[i].Count = counts[i]; total += counts[i]; }
            DeepNote = total == 0 ? Loc.I["deep_clean_ok"] : string.Format(Loc.I["deep_found"], total);
        }
        catch (Exception ex) { DeepNote = string.Format(Loc.I["err"], ex.Message); }
        finally { DeepBusy = false; CleanDeepCommand.RaiseCanExecuteChanged(); }
    }

    private async Task CleanDeepAsync()
    {
        var selected = DeepItems.Where(i => i.Selected && i.HasTraces).ToList();
        if (selected.Count == 0) return;

        if (System.Windows.MessageBox.Show(Loc.I["deep_confirm"], "NakClean",
                System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning)
            != System.Windows.MessageBoxResult.Yes)
            return;

        DeepBusy = true;
        DeepNote = Loc.I["deep_cleaning"];
        int cleaned = selected.Sum(i => i.Count);
        try
        {
            await Task.Run(() => { foreach (var i in selected) i.ClearRegistry(); });
            foreach (var i in selected) i.Count = 0;
            DeepNote = string.Format(Loc.I["deep_done"], cleaned);
            ToastService.Ok(string.Format(Loc.I["deep_done"], cleaned));
        }
        catch (Exception ex)
        {
            DeepNote = string.Format(Loc.I["err"], ex.Message);
            ToastService.Error(DeepNote);
        }
        finally
        {
            DeepBusy = false;
            CleanDeepCommand.RaiseCanExecuteChanged();
            if (cleaned > 0)
            {
                _deepCleaned += cleaned;
                OnPropertyChanged(nameof(HasDeepCleaned));
                OnPropertyChanged(nameof(DeepCleanedLine));
            }
        }
    }
}
