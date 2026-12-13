using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using NakClean.Services;

namespace NakClean.ViewModels;

public partial class MainViewModel
{
    private static readonly Brush WingetOkBrush = FreezeBrush(0x3D, 0xD6, 0x8C);
    private static readonly Brush WingetWarnBrush = FreezeBrush(0xF5, 0x9E, 0x0B);
    private static readonly Brush WingetMutedBrush = FreezeBrush(0x8A, 0x8A, 0x94);

    private static Brush FreezeBrush(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    private IReadOnlyList<CatalogApp> _catalogRaw = Array.Empty<CatalogApp>();
    private readonly List<CatalogAppVm> _allCatalogApps = new();
    private readonly List<CatalogAppVm> _importedExtraApps = new();
    private readonly List<CatalogAppVm> _wingetSearchApps = new();
    private readonly List<PcAppVm> _allPcApps = new();
    private List<PcWingetApp> _rawPcApps = new();

    private CancellationTokenSource? _installCts;
    private CancellationTokenSource? _wingetSearchCts;
    private AppSettings? _installSettings;
    private bool _installLoaded;
    private bool _pcTabOpened;
    private string _selectedCatalogCat = "ic_all";
    private string _lastOnlineQuery = "";

    public ObservableCollection<CatalogChipVm> CatalogChips { get; } = new();

    // Отдаём готовыми списками (один OnPropertyChanged вместо десятков Add - без пролагов)
    private IReadOnlyList<CatalogGroupVm> _catalogGroups = Array.Empty<CatalogGroupVm>();
    public IReadOnlyList<CatalogGroupVm> CatalogGroups
    {
        get => _catalogGroups;
        private set
        {
            if (Set(ref _catalogGroups, value))
                OnPropertyChanged(nameof(HasCatalogMatches));
        }
    }

    private IReadOnlyList<PcAppVm> _pcAppsView = Array.Empty<PcAppVm>();
    public IReadOnlyList<PcAppVm> PcAppsView
    {
        get => _pcAppsView;
        private set
        {
            if (Set(ref _pcAppsView, value))
            {
                OnPropertyChanged(nameof(HasPcMatches));
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public RelayCommand InstallSelectedCommand { get; private set; } = null!;
    public RelayCommand UninstallSelectedCommand { get; private set; } = null!;
    public RelayCommand CancelInstallCommand { get; private set; } = null!;
    public RelayCommand ExportInstallListCommand { get; private set; } = null!;
    public RelayCommand ImportInstallListCommand { get; private set; } = null!;
    public RelayCommand RefreshCatalogCommand { get; private set; } = null!;
    public RelayCommand ClearCatalogSelectionCommand { get; private set; } = null!;
    public RelayCommand ClearInstallSearchCommand { get; private set; } = null!;
    public RelayCommand ClearPcSearchCommand { get; private set; } = null!;
    public RelayCommand SelectCatalogCategoryCommand { get; private set; } = null!;
    public RelayCommand SearchWingetOnlineCommand { get; private set; } = null!;
    public RelayCommand CloseInstallIntroCommand { get; private set; } = null!;
    public RelayCommand ShowInstallIntroCommand { get; private set; } = null!;
    public RelayCommand ShowTransferHelpCommand { get; private set; } = null!;
    public RelayCommand CloseTransferHelpCommand { get; private set; } = null!;
    public RelayCommand OpenWingetPageCommand { get; private set; } = null!;

    // Подвкладка «С этого ПК»
    public RelayCommand PcSelectAllCommand { get; private set; } = null!;
    public RelayCommand PcSelectNoneCommand { get; private set; } = null!;
    public RelayCommand ExportPcListCommand { get; private set; } = null!;

    private int _catalogColumns = 2;
    public int CatalogColumns
    {
        get => _catalogColumns;
        set => Set(ref _catalogColumns, value);
    }

    private string _installSearch = "";
    public string InstallSearch
    {
        get => _installSearch;
        set
        {
            if (Set(ref _installSearch, value))
            {
                OnPropertyChanged(nameof(InstallSearchEmpty));
                OnPropertyChanged(nameof(CanSearchWingetOnline));
                OnPropertyChanged(nameof(WingetSearchBtnText));
                if (string.IsNullOrWhiteSpace(_installSearch))
                {
                    // оставляем только отмеченные онлайн-результаты, неотмеченные убираем
                    _wingetSearchApps.RemoveAll(a => !a.Selected);
                    _lastOnlineQuery = "";
                    WingetSearchNote = "";
                }
                RebuildCatalogGroups();
            }
        }
    }
    public bool InstallSearchEmpty => string.IsNullOrEmpty(_installSearch);
    public string InstallSearchHint => string.Format(Loc.I["ins_search"], _allCatalogApps.Count > 0 ? _allCatalogApps.Count : 78);

    public bool CanSearchWingetOnline => _installSearch.Trim().Length >= 2 && WingetAvailable && !InstallBusy
        && !string.Equals(_installSearch.Trim(), _lastOnlineQuery, StringComparison.OrdinalIgnoreCase);
    public string WingetSearchBtnText => WingetSearching
        ? string.Format(Loc.I["ins_wg_searching"], _installSearch.Trim())
        : string.Format(Loc.I["ins_wg_search_btn"], _installSearch.Trim());

    private bool _wingetSearching;
    public bool WingetSearching
    {
        get => _wingetSearching;
        private set
        {
            if (Set(ref _wingetSearching, value))
            {
                OnPropertyChanged(nameof(WingetSearchBtnText));
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    private string _wingetSearchNote = "";
    public string WingetSearchNote
    {
        get => _wingetSearchNote;
        private set
        {
            if (Set(ref _wingetSearchNote, value))
                OnPropertyChanged(nameof(HasWingetSearchNote));
        }
    }
    public bool HasWingetSearchNote => !string.IsNullOrEmpty(_wingetSearchNote);

    private string _pcSearch = "";
    public string PcSearch
    {
        get => _pcSearch;
        set
        {
            if (Set(ref _pcSearch, value))
            {
                OnPropertyChanged(nameof(PcSearchEmpty));
                RebuildPcAppsView();
            }
        }
    }
    public bool PcSearchEmpty => string.IsNullOrEmpty(_pcSearch);

    private bool _installSilent = true;
    public bool InstallSilent
    {
        get => _installSilent;
        set => Set(ref _installSilent, value);
    }

    private bool _wingetChecked;
    public bool WingetChecked
    {
        get => _wingetChecked;
        private set
        {
            if (Set(ref _wingetChecked, value))
            {
                OnPropertyChanged(nameof(WingetStatusText));
                OnPropertyChanged(nameof(WingetStatusBrush));
                OnPropertyChanged(nameof(WingetIntroBadge));
                OnPropertyChanged(nameof(WingetMissing));
            }
        }
    }

    private bool _wingetAvailable;
    public bool WingetAvailable
    {
        get => _wingetAvailable;
        private set
        {
            if (Set(ref _wingetAvailable, value))
            {
                OnPropertyChanged(nameof(WingetStatusText));
                OnPropertyChanged(nameof(WingetStatusBrush));
                OnPropertyChanged(nameof(WingetIntroBadge));
                OnPropertyChanged(nameof(WingetMissing));
                OnPropertyChanged(nameof(CanSearchWingetOnline));
            }
        }
    }

    private string _wingetVersion = "";
    public string WingetVersion
    {
        get => _wingetVersion;
        private set
        {
            if (Set(ref _wingetVersion, value))
                OnPropertyChanged(nameof(WingetIntroBadge));
        }
    }

    public bool WingetMissing => WingetChecked && !WingetAvailable;

    public string WingetStatusText => !WingetChecked
        ? Loc.I["ins_wg_checking"]
        : WingetAvailable ? Loc.I["ins_wg_ready"] : Loc.I["ins_wg_missing"];

    public Brush WingetStatusBrush => !WingetChecked
        ? WingetMutedBrush
        : WingetAvailable ? WingetOkBrush : WingetWarnBrush;

    public string WingetIntroBadge => !WingetChecked
        ? Loc.I["ins_wg_checking"]
        : WingetAvailable
            ? (string.IsNullOrEmpty(WingetVersion) ? Loc.I["ins_intro_installed"] : $"{Loc.I["ins_intro_installed"]} ({WingetVersion})")
            : Loc.I["ins_intro_not_installed"];

    private bool _showInstallIntro;
    public bool ShowInstallIntro
    {
        get => _showInstallIntro;
        set => Set(ref _showInstallIntro, value);
    }

    private bool _showTransferHelp;
    public bool ShowTransferHelp
    {
        get => _showTransferHelp;
        set => Set(ref _showTransferHelp, value);
    }

    private bool _installBusy;
    public bool InstallBusy
    {
        get => _installBusy;
        private set
        {
            if (Set(ref _installBusy, value))
            {
                OnPropertyChanged(nameof(InstallNotBusy));
                OnPropertyChanged(nameof(CanSearchWingetOnline));
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }
        }
    }
    public bool InstallNotBusy => !InstallBusy;

    private bool _catalogScanning;
    public bool CatalogScanning
    {
        get => _catalogScanning;
        private set
        {
            if (Set(ref _catalogScanning, value))
                OnPropertyChanged(nameof(PcAppsNote));
        }
    }

    private int _installProgress;
    public int InstallProgress
    {
        get => _installProgress;
        private set => Set(ref _installProgress, value);
    }

    private string _installProgressTitle = "";
    public string InstallProgressTitle
    {
        get => _installProgressTitle;
        private set => Set(ref _installProgressTitle, value);
    }

    private string _installProgressSub = "";
    public string InstallProgressSub
    {
        get => _installProgressSub;
        private set => Set(ref _installProgressSub, value);
    }

    private int _installSelectedCount;
    public int InstallSelectedCount
    {
        get => _installSelectedCount;
        private set
        {
            if (Set(ref _installSelectedCount, value))
            {
                OnPropertyChanged(nameof(HasInstallSelection));
                OnPropertyChanged(nameof(InstallBtnText));
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    private int _pcSelectedCount;
    public int PcSelectedCount
    {
        get => _pcSelectedCount;
        private set
        {
            if (Set(ref _pcSelectedCount, value))
            {
                OnPropertyChanged(nameof(PcExportBtnText));
                System.Windows.Input.CommandManager.InvalidateRequerySuggested();
            }
        }
    }

    public bool HasInstallSelection => InstallSelectedCount > 0;
    public bool HasCatalogMatches => CatalogGroups.Count > 0;
    public bool HasPcMatches => PcAppsView.Count > 0;

    public string InstallBtnText => InstallSelectedCount > 0
        ? $"{Loc.I["ins_btn_install"]} ({InstallSelectedCount})"
        : Loc.I["ins_btn_install"];

    public string PcExportBtnText => PcSelectedCount > 0
        ? $"{Loc.I["ins_pc_export"]} ({PcSelectedCount})"
        : Loc.I["ins_pc_export"];

    public string PcAppsNote => CatalogScanning
        ? Loc.I["ins_pc_scanning"]
        : string.Format(Loc.I["ins_pc_note"], _rawPcApps.Count);

    private IEnumerable<CatalogAppVm> AllInstallTargets
        => _importedExtraApps.Concat(_wingetSearchApps).Concat(_allCatalogApps);

    private void InitInstallCatalog()
    {
        InstallSelectedCommand = new RelayCommand(
            async () => await RunCatalogBatchAsync(install: true),
            () => !InstallBusy && InstallSelectedCount > 0);
        UninstallSelectedCommand = new RelayCommand(
            async () => await RunCatalogBatchAsync(install: false),
            () => !InstallBusy && InstallSelectedCount > 0);
        CancelInstallCommand = new RelayCommand(CancelInstallBatch, () => InstallBusy);
        ExportInstallListCommand = new RelayCommand(ExportInstallList, () => !InstallBusy && InstallSelectedCount > 0);
        ImportInstallListCommand = new RelayCommand(ImportInstallList, () => !InstallBusy);
        RefreshCatalogCommand = new RelayCommand(async () => await RefreshCatalogStatusAsync(), () => !InstallBusy && !CatalogScanning);
        ClearCatalogSelectionCommand = new RelayCommand(ClearCatalogSelection, () => !InstallBusy && InstallSelectedCount > 0);
        ClearInstallSearchCommand = new RelayCommand(() => InstallSearch = "", () => !InstallSearchEmpty);
        ClearPcSearchCommand = new RelayCommand(() => PcSearch = "", () => !PcSearchEmpty);
        SelectCatalogCategoryCommand = new RelayCommand(p => SelectCatalogCategory(p as string ?? "ic_all"));
        SearchWingetOnlineCommand = new RelayCommand(async () => await SearchWingetOnlineAsync(), () => CanSearchWingetOnline && !WingetSearching);
        CloseInstallIntroCommand = new RelayCommand(CloseInstallIntro);
        ShowInstallIntroCommand = new RelayCommand(() => ShowInstallIntro = true);
        ShowTransferHelpCommand = new RelayCommand(() => ShowTransferHelp = true);
        CloseTransferHelpCommand = new RelayCommand(() => ShowTransferHelp = false);
        OpenWingetPageCommand = new RelayCommand(OpenWingetPage);

        PcSelectAllCommand = new RelayCommand(() => SetPcSelection(true), () => PcAppsView.Count > 0);
        PcSelectNoneCommand = new RelayCommand(() => SetPcSelection(false), () => PcSelectedCount > 0);
        ExportPcListCommand = new RelayCommand(ExportPcList, () => PcSelectedCount > 0);

        CatalogChips.Add(new CatalogChipVm("ic_all", active: true));
        foreach (string cat in AppCatalogService.CategoryOrder)
            CatalogChips.Add(new CatalogChipVm(cat));
    }

    /// <summary>Ленивая загрузка каталога и иконок: не тормозит старт NakClean.</summary>
    public void EnsureInstallLoaded(AppSettings settings)
    {
        _installSettings = settings;
        if (_installLoaded) return;
        _installLoaded = true;

        _catalogRaw = AppCatalogService.BuildCatalog();
        foreach (var app in _catalogRaw)
            _allCatalogApps.Add(new CatalogAppVm(app, UpdateInstallSelectionCount, () => InstallBusy));

        OnPropertyChanged(nameof(InstallSearchHint));
        RebuildCatalogGroups();

        if (!settings.InstallIntroSeen)
            ShowInstallIntro = true;

        _ = RefreshCatalogStatusAsync();
    }

    /// <summary>Ленивое построение карточек «С этого ПК» - только при открытии самой подвкладки.</summary>
    public void EnsurePcAppsShown()
    {
        if (_pcTabOpened) return;
        _pcTabOpened = true;
        MaterializePcApps();
    }

    private void MaterializePcApps()
    {
        var prevSel = new HashSet<string>(_allPcApps.Where(p => p.Selected).Select(p => p.Id), StringComparer.OrdinalIgnoreCase);
        _allPcApps.Clear();
        foreach (var p in _rawPcApps)
            _allPcApps.Add(new PcAppVm(p, UpdatePcSelectionCount) { Selected = prevSel.Contains(p.Id) });
        RebuildPcAppsView();
        UpdatePcSelectionCount();
    }

    private void CloseInstallIntro()
    {
        ShowInstallIntro = false;
        if (_installSettings is not null && !_installSettings.InstallIntroSeen)
        {
            _installSettings.InstallIntroSeen = true;
            _installSettings.Save();
        }
    }

    private static void OpenWingetPage()
    {
        try { Process.Start(new ProcessStartInfo(AppCatalogService.WingetDownloadUrl) { UseShellExecute = true }); } catch { }
    }

    private void SelectCatalogCategory(string key)
    {
        _selectedCatalogCat = key;
        foreach (var ch in CatalogChips) ch.Active = ch.Key == key;
        RebuildCatalogGroups();
    }

    private void UpdateInstallSelectionCount()
        => InstallSelectedCount = AllInstallTargets.Count(a => a.Selected);

    private void UpdatePcSelectionCount()
        => PcSelectedCount = _allPcApps.Count(a => a.Selected);

    private void SetPcSelection(bool val)
    {
        foreach (var a in PcAppsView) a.Selected = val;
        UpdatePcSelectionCount();
    }

    private void ClearCatalogSelection()
    {
        foreach (var a in AllInstallTargets)
        {
            if (a.Selected) a.Selected = false;
            if (a.OpState != CatalogOpState.None) a.OpState = CatalogOpState.None;
        }
        bool changed = false;
        if (_importedExtraApps.Count > 0) { _importedExtraApps.Clear(); changed = true; }
        if (_wingetSearchApps.Count > 0 && string.IsNullOrWhiteSpace(_installSearch)) { _wingetSearchApps.Clear(); changed = true; }
        if (changed) RebuildCatalogGroups();
        UpdateInstallSelectionCount();
    }

    private void RebuildCatalogGroups()
    {
        var list = new List<CatalogGroupVm>();
        string q = _installSearch.Trim();

        // 1. Дополнительные программы из импортированного файла
        if (_importedExtraApps.Count > 0 && (_selectedCatalogCat == "ic_all" || !string.IsNullOrEmpty(q)))
        {
            var imp = new CatalogGroupVm("ic_imported");
            foreach (var app in _importedExtraApps)
                if (app.Matches(q)) imp.Items.Add(app);
            if (imp.Items.Count > 0) list.Add(imp);
        }

        // 2. Результаты онлайн-поиска по всей базе Winget
        if (_wingetSearchApps.Count > 0)
        {
            var wg = new CatalogGroupVm("ic_winget_found");
            foreach (var app in _wingetSearchApps)
                if (app.Selected || string.Equals(q, _lastOnlineQuery, StringComparison.OrdinalIgnoreCase) || app.Matches(q))
                    wg.Items.Add(app);
            if (wg.Items.Count > 0) list.Add(wg);
        }

        // 3. Основной каталог по категориям
        foreach (string cat in AppCatalogService.CategoryOrder)
        {
            if (_selectedCatalogCat != "ic_all" && _selectedCatalogCat != cat) continue;
            var g = new CatalogGroupVm(cat);
            foreach (var app in _allCatalogApps)
            {
                if (app.CategoryKey == cat && app.Matches(q))
                    g.Items.Add(app);
            }
            if (g.Items.Count > 0) list.Add(g);
        }

        CatalogGroups = list;
    }

    private void RebuildPcAppsView()
    {
        string q = _pcSearch.Trim();
        PcAppsView = string.IsNullOrEmpty(q)
            ? _allPcApps.ToList()
            : _allPcApps.Where(a => a.Matches(q)).ToList();
    }

    private async Task SearchWingetOnlineAsync()
    {
        string q = _installSearch.Trim();
        if (q.Length < 2 || !WingetAvailable) return;

        _wingetSearchCts?.Cancel();
        _wingetSearchCts = new CancellationTokenSource();
        var ct = _wingetSearchCts.Token;

        WingetSearching = true;
        WingetSearchNote = "";
        try
        {
            var hits = await AppCatalogService.SearchWingetAsync(q, ct);
            if (ct.IsCancellationRequested) return;

            var existingIds = new HashSet<string>(
                _allCatalogApps.Select(a => a.Id)
                    .Concat(_importedExtraApps.Select(a => a.Id))
                    .Concat(_wingetSearchApps.Where(a => a.Selected).Select(a => a.Id)),
                StringComparer.OrdinalIgnoreCase);

            _wingetSearchApps.RemoveAll(a => !a.Selected);
            int added = 0;
            foreach (var h in hits)
            {
                if (!existingIds.Add(h.Id)) continue;
                string verRu = string.IsNullOrEmpty(h.Version) ? "Из общей базы Winget" : $"Версия {h.Version} · из базы Winget";
                string verEn = string.IsNullOrEmpty(h.Version) ? "From Winget repository" : $"Version {h.Version} · Winget repository";
                var model = new CatalogApp(h.Id, h.Name, "ic_winget_found", "", verRu, verEn, "", Array.Empty<string>());
                var vm = new CatalogAppVm(model, UpdateInstallSelectionCount, () => InstallBusy)
                {
                    IsInstalled = _rawPcApps.Any(p => p.Id.Equals(h.Id, StringComparison.OrdinalIgnoreCase)),
                };
                _wingetSearchApps.Add(vm);
                added++;
            }

            _lastOnlineQuery = q;
            OnPropertyChanged(nameof(CanSearchWingetOnline));
            WingetSearchNote = added == 0 && hits.Count == 0 ? Loc.I["ins_wg_not_found"] : "";
            RebuildCatalogGroups();
        }
        finally
        {
            WingetSearching = false;
        }
    }

    private async Task RefreshCatalogStatusAsync()
    {
        if (CatalogScanning) return;
        CatalogScanning = true;
        try
        {
            var regFast = await Task.Run(() => AppCatalogService.MatchCatalogByRegistry(_catalogRaw));
            foreach (var app in _allCatalogApps)
                if (regFast.ContainsKey(app.Id)) app.IsInstalled = true;

            var (avail, ver) = await AppCatalogService.CheckWingetAsync();
            WingetAvailable = avail;
            WingetVersion = ver ?? "";
            WingetChecked = true;

            var (installedIds, pcApps) = await AppCatalogService.ScanInstalledAsync(_catalogRaw);
            foreach (var app in _allCatalogApps)
                app.IsInstalled = installedIds.Contains(app.Id);
            foreach (var app in _importedExtraApps.Concat(_wingetSearchApps))
                app.IsInstalled = pcApps.Any(p => p.Id.Equals(app.Id, StringComparison.OrdinalIgnoreCase));

            _rawPcApps = pcApps;
            if (_pcTabOpened) MaterializePcApps();
            OnPropertyChanged(nameof(PcAppsNote));
        }
        finally
        {
            CatalogScanning = false;
        }
    }

    private async Task RunCatalogBatchAsync(bool install)
    {
        if (!WingetAvailable)
        {
            ShowInstallIntro = true;
            return;
        }

        var targets = AllInstallTargets.Where(a => a.Selected).ToList();
        if (targets.Count == 0) return;

        if (!install)
        {
            var res = MessageBox.Show(
                string.Format(Loc.I["ins_uninst_confirm"], targets.Count),
                "NakClean", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (res != MessageBoxResult.Yes) return;
        }

        foreach (var a in AllInstallTargets)
        {
            a.OpState = CatalogOpState.None;
            a.OpDetail = "";
        }
        foreach (var t in targets) t.OpState = CatalogOpState.Queued;

        _installCts = new CancellationTokenSource();
        var ct = _installCts.Token;
        InstallBusy = true;
        InstallProgress = 0;

        int ok = 0, already = 0, failed = 0, done = 0;
        bool silent = InstallSilent;

        try
        {
            for (int i = 0; i < targets.Count; i++)
            {
                if (ct.IsCancellationRequested) break;
                var app = targets[i];
                app.OpState = CatalogOpState.Running;

                InstallProgressTitle = string.Format(
                    Loc.I[install ? "ins_prog_install" : "ins_prog_uninstall"],
                    i + 1, targets.Count, app.Name);
                InstallProgressSub = Loc.I[silent ? "ins_prog_sub_silent" : "ins_prog_sub_gui"];
                InstallProgress = (int)Math.Round(i * 100.0 / targets.Count);

                var op = install
                    ? await AppCatalogService.InstallAsync(app.Id, silent, ct)
                    : await AppCatalogService.UninstallAsync(app.Id, silent, ct);

                done++;
                if (op.Status == WingetOpStatus.Cancelled || ct.IsCancellationRequested)
                {
                    app.OpState = CatalogOpState.None;
                    break;
                }

                switch (op.Status)
                {
                    case WingetOpStatus.Ok:
                        app.OpState = CatalogOpState.Done;
                        app.IsInstalled = install;
                        app.Selected = false;
                        ok++;
                        break;
                    case WingetOpStatus.AlreadyInstalled:
                        app.OpState = CatalogOpState.Already;
                        app.IsInstalled = true;
                        app.Selected = false;
                        already++;
                        break;
                    case WingetOpStatus.NotInstalled:
                        app.OpState = CatalogOpState.Done;
                        app.IsInstalled = false;
                        app.Selected = false;
                        already++;
                        break;
                    default:
                        app.OpState = CatalogOpState.Failed;
                        app.OpDetail = op.Detail;
                        failed++;
                        break;
                }

                InstallProgress = (int)Math.Round(done * 100.0 / targets.Count);
            }

            foreach (var t in targets)
                if (t.OpState == CatalogOpState.Queued) t.OpState = CatalogOpState.None;
        }
        finally
        {
            InstallBusy = false;
            _installCts?.Dispose();
            _installCts = null;
            UpdateInstallSelectionCount();
        }

        if (ct.IsCancellationRequested)
        {
            ToastService.Warn(Loc.I["ins_toast_cancelled"]);
            return;
        }

        int totalOk = ok + already;
        if (failed == 0)
            ToastService.Ok(string.Format(Loc.I[install ? "ins_toast_ok" : "ins_toast_uninst_ok"], totalOk));
        else
            ToastService.Warn(string.Format(Loc.I[install ? "ins_toast_partial" : "ins_toast_uninst_partial"], totalOk, failed));
    }

    private void CancelInstallBatch()
    {
        try { _installCts?.Cancel(); } catch { }
    }

    private void ExportInstallList()
        => ExportAppsDialog(AllInstallTargets.Where(a => a.Selected).Select(a => (a.Id, a.Name)).ToList(), "nakclean-apps.json");

    private void ExportPcList()
        => ExportAppsDialog(_allPcApps.Where(a => a.Selected).Select(a => (a.Id, a.Name)).ToList(), "nakclean-my-pc.json");

    private static void ExportAppsDialog(List<(string Id, string Name)> items, string defaultName)
    {
        if (items.Count == 0) return;

        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NakClean");
        try { Directory.CreateDirectory(dir); } catch { }

        var dlg = new SaveFileDialog
        {
            Title = Loc.I["ins_export_title"],
            Filter = "JSON (*.json)|*.json",
            FileName = defaultName,
            InitialDirectory = Directory.Exists(dir) ? dir : "",
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            AppCatalogService.ExportList(dlg.FileName, items);
            ToastService.Ok(string.Format(Loc.I["ins_export_ok"], items.Count));
        }
        catch (Exception ex)
        {
            ToastService.Error(ex.Message);
        }
    }

    private void ImportInstallList()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "NakClean");
        var dlg = new OpenFileDialog
        {
            Title = Loc.I["ins_import_title"],
            Filter = "JSON / Text (*.json;*.txt)|*.json;*.txt|All (*.*)|*.*",
            InitialDirectory = Directory.Exists(dir) ? dir : "",
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var imported = AppCatalogService.ImportList(dlg.FileName);
            if (imported.Count == 0)
            {
                ToastService.Warn(Loc.I["ins_import_none"]);
                return;
            }

            var catalogById = _allCatalogApps.ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);
            foreach (var app in _allCatalogApps) app.Selected = false;
            _importedExtraApps.Clear();

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int matchedCatalog = 0, addedExtra = 0;

            foreach (var item in imported)
            {
                if (!seen.Add(item.Id)) continue;
                if (catalogById.TryGetValue(item.Id, out var catVm))
                {
                    catVm.Selected = true;
                    matchedCatalog++;
                }
                else
                {
                    var extraModel = new CatalogApp(
                        item.Id, item.Name, "ic_imported", "",
                        Loc.I["ins_extra_desc_ru"], Loc.I["ins_extra_desc_en"], "", Array.Empty<string>());
                    var vm = new CatalogAppVm(extraModel, UpdateInstallSelectionCount, () => InstallBusy)
                    {
                        Selected = true,
                        IsInstalled = _rawPcApps.Any(p => p.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase)),
                    };
                    _importedExtraApps.Add(vm);
                    addedExtra++;
                }
            }

            SelectCatalogCategory("ic_all");
            UpdateInstallSelectionCount();

            int total = matchedCatalog + addedExtra;
            if (addedExtra > 0)
                ToastService.Ok(string.Format(Loc.I["ins_import_ok_extra"], total, addedExtra));
            else
                ToastService.Ok(string.Format(Loc.I["ins_import_ok"], total));
        }
        catch (Exception ex)
        {
            ToastService.Error(ex.Message);
        }
    }

    private void RefreshInstallLocalization()
    {
        foreach (var ch in CatalogChips) ch.RaiseLocalized();
        foreach (var a in AllInstallTargets) a.RaiseLocalized();
        foreach (var g in CatalogGroups) g.RaiseLocalized();
        OnPropertyChanged(nameof(InstallSearchHint));
        OnPropertyChanged(nameof(WingetSearchBtnText));
        OnPropertyChanged(nameof(InstallBtnText));
        OnPropertyChanged(nameof(PcExportBtnText));
        OnPropertyChanged(nameof(PcAppsNote));
        OnPropertyChanged(nameof(WingetStatusText));
        OnPropertyChanged(nameof(WingetIntroBadge));
    }
}
