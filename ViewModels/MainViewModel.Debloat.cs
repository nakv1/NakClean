using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using NakClean.Services;

namespace NakClean.ViewModels;

public sealed class DebloatAppVm : ViewModelBase
{
    private readonly Action _onSelectionChanged;
    private readonly Action<DebloatAppVm> _onSingleAction;

    public DebloatAppVm(
        DebloatAppSpec spec,
        string? packageFullName,
        bool isInstalled,
        Action onSelectionChanged,
        Action<DebloatAppVm> onSingleAction)
    {
        Spec = spec;
        PackageFullName = packageFullName;
        _isInstalled = isInstalled;
        _onSelectionChanged = onSelectionChanged;
        _onSingleAction = onSingleAction;
        SingleActionCommand = new RelayCommand(() => _onSingleAction(this), () => !IsBusy);
    }

    public DebloatAppSpec Spec { get; }
    public string PackageName => Spec.PackageName;
    public string? PackageFullName { get; private set; }
    public bool IsSafe => Spec.IsSafe;

    private bool _isInstalled;
    public bool IsInstalled
    {
        get => _isInstalled;
        private set
        {
            if (Set(ref _isInstalled, value))
            {
                if (!value) Selected = false;
                RefreshVisuals();
            }
        }
    }

    private bool _selected;
    public bool Selected
    {
        get => _selected;
        set
        {
            bool next = IsInstalled && value;
            if (Set(ref _selected, next))
                _onSelectionChanged();
        }
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (Set(ref _isBusy, value))
                SingleActionCommand.RaiseCanExecuteChanged();
        }
    }

    public string Title => Loc.I[Spec.LocKey];
    public string Description => IsInstalled ? Loc.I[Spec.LocKey + "_d"] : Loc.I["deb_removed_desc"];
    public double RowOpacity => IsInstalled ? 1.0 : 0.72;
    public double CheckOpacity => IsInstalled ? 1.0 : 0.35;

    public string BadgeText => !IsInstalled
        ? Loc.I["deb_badge_removed"]
        : Spec.BadgeKind switch
        {
            DebloatBadgeKind.Safe => Loc.I["deb_badge_safe"],
            DebloatBadgeKind.Games => Loc.I["deb_badge_games"],
            DebloatBadgeKind.Connect => Loc.I["deb_badge_connect"],
            DebloatBadgeKind.Media => Loc.I["deb_badge_media"],
            DebloatBadgeKind.Camera => Loc.I["deb_badge_camera"],
            _ => Loc.I["deb_badge_utility"],
        };

    public Brush BadgeBg => MakeBadgeBrush(isBg: true);
    public Brush BadgeFg => MakeBadgeBrush(isBg: false);

    public string ActionBtnText => IsInstalled ? Loc.I["deb_btn_remove"] : Loc.I["deb_btn_restore"];

    public RelayCommand SingleActionCommand { get; }

    public void MarkRemoved()
    {
        PackageFullName = null;
        IsInstalled = false;
    }

    public void RefreshVisuals()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(RowOpacity));
        OnPropertyChanged(nameof(CheckOpacity));
        OnPropertyChanged(nameof(BadgeText));
        OnPropertyChanged(nameof(BadgeBg));
        OnPropertyChanged(nameof(BadgeFg));
        OnPropertyChanged(nameof(ActionBtnText));
    }

    private SolidColorBrush MakeBadgeBrush(bool isBg)
    {
        bool light = IsLightTheme();
        string kind = !IsInstalled ? "muted" : (Spec.IsSafe ? "green" : "gold");
        Color c = (kind, isBg, light) switch
        {
            ("green", true, true) => Color.FromArgb(30, 16, 150, 85),
            ("green", false, true) => Color.FromRgb(16, 125, 70),
            ("green", true, false) => Color.FromArgb(42, 70, 210, 130),
            ("green", false, false) => Color.FromRgb(105, 225, 155),

            ("gold", true, true) => Color.FromArgb(36, 180, 125, 10),
            ("gold", false, true) => Color.FromRgb(145, 95, 5),
            ("gold", true, false) => Color.FromArgb(46, 240, 190, 70),
            ("gold", false, false) => Color.FromRgb(245, 205, 105),

            (_, true, true) => Color.FromArgb(24, 90, 95, 105),
            (_, false, true) => Color.FromRgb(85, 90, 100),
            (_, true, false) => Color.FromArgb(36, 160, 165, 175),
            (_, false, false) => Color.FromRgb(185, 190, 200),
        };
        var br = new SolidColorBrush(c);
        br.Freeze();
        return br;
    }

    private static bool IsLightTheme()
    {
        try
        {
            if (Application.Current?.Resources["TextBrush"] is SolidColorBrush b)
                return b.Color.R < 100;
        }
        catch { }
        return false;
    }
}

public sealed partial class MainViewModel
{
    public ObservableCollection<DebloatAppVm> DebloatApps { get; } = new();

    private bool _debloatLoaded;
    private bool _debloatAccessDenied;
    private string? _debloatError;

    private bool _debloatBusy;
    public bool DebloatBusy
    {
        get => _debloatBusy;
        private set
        {
            if (Set(ref _debloatBusy, value))
            {
                OnPropertyChanged(nameof(DebloatEmptyVisible));
                RaiseDebloatCommands();
            }
        }
    }

    private string _debloatBusyText = "";
    public string DebloatBusyText { get => _debloatBusyText; private set => Set(ref _debloatBusyText, value); }

    public int DebloatInstalledCount => DebloatApps.Count(a => a.IsInstalled);
    public int DebloatSafeCount => DebloatApps.Count(a => a.IsInstalled && a.IsSafe);
    public int DebloatSelectedCount => DebloatApps.Count(a => a.IsInstalled && a.Selected);
    public bool HasDebloatSelected => DebloatSelectedCount > 0;

    public string DebloatSummary
    {
        get
        {
            if (_debloatAccessDenied) return Loc.I["deb_access_denied_short"];
            return string.Format(Loc.I["deb_summary"], DebloatInstalledCount, DebloatSafeCount);
        }
    }

    public string DebloatDeleteText => DebloatSelectedCount > 0
        ? string.Format(Loc.I["deb_btn_remove_n"], DebloatSelectedCount)
        : Loc.I["deb_btn_remove"];

    public bool DebloatEmptyVisible => !DebloatBusy && DebloatApps.Count == 0;

    public string DebloatEmptyText
    {
        get
        {
            if (_debloatAccessDenied) return Loc.I["deb_access_denied"];
            if (!string.IsNullOrWhiteSpace(_debloatError)) return string.Format(Loc.I["deb_scan_err"], _debloatError);
            return Loc.I["deb_empty"];
        }
    }

    public RelayCommand RefreshDebloatCommand { get; private set; } = null!;
    public RelayCommand SelectSafeDebloatCommand { get; private set; } = null!;
    public RelayCommand RemoveSelectedDebloatCommand { get; private set; } = null!;

    private void InitDebloat()
    {
        RefreshDebloatCommand = new RelayCommand(() => _ = LoadDebloatAsync(), () => !DebloatBusy);
        SelectSafeDebloatCommand = new RelayCommand(ToggleSelectSafeDebloat, () => !DebloatBusy && DebloatSafeCount > 0);
        RemoveSelectedDebloatCommand = new RelayCommand(() => _ = RemoveSelectedDebloatAsync(), () => !DebloatBusy && HasDebloatSelected);
    }

    public void EnsureDebloatLoaded()
    {
        if (_debloatLoaded) return;
        _debloatLoaded = true;
        _ = LoadDebloatAsync();
    }

    private async Task LoadDebloatAsync()
    {
        if (DebloatBusy) return;
        DebloatBusy = true;
        DebloatBusyText = Loc.I["deb_scanning"];
        try
        {
            var res = await Task.Run(DebloatService.Scan);
            _debloatAccessDenied = res.AccessDenied;
            _debloatError = res.ErrorMessage;

            var installedMap = res.Installed.ToDictionary(x => x.PackageName, x => x.PackageFullName, StringComparer.OrdinalIgnoreCase);

            var settings = AppSettings.Load();
            var rememberedRemoved = new HashSet<string>(settings.RemovedBuiltinApps ?? [], StringComparer.OrdinalIgnoreCase);

            // Если пользователь вернул приложение через Store - убираем из списка удалённых
            int removedCleaned = rememberedRemoved.RemoveWhere(pkg => installedMap.ContainsKey(pkg));
            if (removedCleaned > 0)
            {
                settings.RemovedBuiltinApps = rememberedRemoved.ToList();
                settings.Save();
            }

            DebloatApps.Clear();

            // 1. Установленные безопасные
            foreach (var spec in DebloatService.Catalog.Where(s => s.IsSafe && installedMap.ContainsKey(s.PackageName)))
                DebloatApps.Add(new DebloatAppVm(spec, installedMap[spec.PackageName], true, OnDebloatSelectionChanged, OnDebloatSingleAction));

            // 2. Установленные с золотым бейджем (игры/связь/медиа/утилиты)
            foreach (var spec in DebloatService.Catalog.Where(s => !s.IsSafe && installedMap.ContainsKey(s.PackageName)))
                DebloatApps.Add(new DebloatAppVm(spec, installedMap[spec.PackageName], true, OnDebloatSelectionChanged, OnDebloatSingleAction));

            // 3. Ранее удалённые через NakClean (внизу со статусом «Удалено» и кнопкой «Вернуть из Store»)
            foreach (var spec in DebloatService.Catalog.Where(s => !installedMap.ContainsKey(s.PackageName) && rememberedRemoved.Contains(s.PackageName)))
                DebloatApps.Add(new DebloatAppVm(spec, null, false, OnDebloatSelectionChanged, OnDebloatSingleAction));

            RaiseDebloatSummary();
        }
        finally
        {
            DebloatBusy = false;
        }
    }

    private void ToggleSelectSafeDebloat()
    {
        var safeInstalled = DebloatApps.Where(a => a.IsInstalled && a.IsSafe).ToList();
        if (safeInstalled.Count == 0) return;

        bool allAlreadySelected = safeInstalled.All(a => a.Selected);
        foreach (var app in DebloatApps)
        {
            if (!app.IsInstalled) continue;
            app.Selected = app.IsSafe && !allAlreadySelected;
        }
        RaiseDebloatSummary();
    }

    private void OnDebloatSelectionChanged()
    {
        RaiseDebloatSummary();
    }

    private void OnDebloatSingleAction(DebloatAppVm app)
    {
        if (!app.IsInstalled)
        {
            if (!DebloatService.OpenInStore(app.Spec))
                ToastService.Warn(Loc.I["deb_store_fail"]);
            return;
        }

        _ = RemoveDebloatItemsAsync([app]);
    }

    private Task RemoveSelectedDebloatAsync()
    {
        var targets = DebloatApps.Where(a => a.IsInstalled && a.Selected).ToList();
        if (targets.Count == 0) return Task.CompletedTask;
        return RemoveDebloatItemsAsync(targets);
    }

    private async Task RemoveDebloatItemsAsync(List<DebloatAppVm> targets)
    {
        if (DebloatBusy || targets.Count == 0) return;

        string prompt = targets.Count == 1
            ? string.Format(Loc.I["deb_confirm_one"], targets[0].Title)
            : string.Format(Loc.I["deb_confirm_many"], targets.Count);

        if (MessageBox.Show(prompt, Loc.I["deb_confirm_title"], MessageBoxButton.YesNo, MessageBoxImage.Question)
            != MessageBoxResult.Yes)
            return;

        DebloatBusy = true;
        int okCount = 0;
        int failCount = 0;
        string? lastErr = null;
        var newlyRemoved = new List<string>();

        try
        {
            for (int i = 0; i < targets.Count; i++)
            {
                var app = targets[i];
                if (string.IsNullOrWhiteSpace(app.PackageFullName)) continue;

                DebloatBusyText = targets.Count == 1
                    ? string.Format(Loc.I["deb_removing_one"], app.Title)
                    : string.Format(Loc.I["deb_removing_many"], i + 1, targets.Count, app.Title);

                app.IsBusy = true;
                var res = await Task.Run(() => DebloatService.Remove(app.PackageName, app.PackageFullName!));
                app.IsBusy = false;

                if (res.Success)
                {
                    okCount++;
                    newlyRemoved.Add(app.PackageName);
                    app.MarkRemoved();
                }
                else
                {
                    failCount++;
                    lastErr = res.ErrorMessage;
                }
            }

            if (newlyRemoved.Count > 0)
            {
                var settings = AppSettings.Load();
                var set = new HashSet<string>(settings.RemovedBuiltinApps ?? [], StringComparer.OrdinalIgnoreCase);
                foreach (var pkg in newlyRemoved) set.Add(pkg);
                settings.RemovedBuiltinApps = set.ToList();
                settings.Save();

                // Переносим удалённые в конец списка, как в макете
                var ordered = DebloatApps
                    .OrderBy(a => a.IsInstalled ? (a.IsSafe ? 0 : 1) : 2)
                    .ToList();
                DebloatApps.Clear();
                foreach (var item in ordered) DebloatApps.Add(item);
            }

            RaiseDebloatSummary();

            if (okCount > 0 && failCount == 0)
            {
                string msg = okCount == 1
                    ? string.Format(Loc.I["deb_done_one"], targets[0].Title)
                    : string.Format(Loc.I["deb_done_many"], okCount);
                ToastService.Ok(msg);
            }
            else if (okCount > 0 && failCount > 0)
            {
                ToastService.Warn(string.Format(Loc.I["deb_done_partial"], okCount, failCount));
            }
            else if (failCount > 0)
            {
                ToastService.Warn(string.IsNullOrWhiteSpace(lastErr)
                    ? Loc.I["deb_fail"]
                    : string.Format(Loc.I["deb_fail_detail"], lastErr));
            }
        }
        finally
        {
            DebloatBusy = false;
        }
    }

    public void RefreshDebloatVisuals()
    {
        foreach (var app in DebloatApps)
            app.RefreshVisuals();
        RaiseDebloatSummary();
    }

    private void RaiseDebloatSummary()
    {
        OnPropertyChanged(nameof(DebloatInstalledCount));
        OnPropertyChanged(nameof(DebloatSafeCount));
        OnPropertyChanged(nameof(DebloatSelectedCount));
        OnPropertyChanged(nameof(HasDebloatSelected));
        OnPropertyChanged(nameof(DebloatSummary));
        OnPropertyChanged(nameof(DebloatDeleteText));
        OnPropertyChanged(nameof(DebloatEmptyVisible));
        OnPropertyChanged(nameof(DebloatEmptyText));
        RaiseDebloatCommands();
    }

    private void RaiseDebloatCommands()
    {
        RefreshDebloatCommand?.RaiseCanExecuteChanged();
        SelectSafeDebloatCommand?.RaiseCanExecuteChanged();
        RemoveSelectedDebloatCommand?.RaiseCanExecuteChanged();
    }
}
