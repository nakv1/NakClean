using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using NakClean.Services;

namespace NakClean.ViewModels;

public sealed class RestorePointVm : ViewModelBase
{
    private readonly Action _onSelectionChanged;
    private readonly Action<RestorePointVm> _onDeleteSingle;

    public RestorePointVm(
        RestorePointEntry entry,
        bool isLatest,
        Action onSelectionChanged,
        Action<RestorePointVm> onDeleteSingle)
    {
        Entry = entry;
        IsLatest = isLatest;
        _onSelectionChanged = onSelectionChanged;
        _onDeleteSingle = onDeleteSingle;
        DeleteSingleCommand = new RelayCommand(() => _onDeleteSingle(this));
    }

    public RestorePointEntry Entry { get; }
    public uint SequenceNumber => Entry.SequenceNumber;
    public string Description => string.IsNullOrWhiteSpace(Entry.Description)
        ? Loc.I["rp_unnamed"]
        : Entry.Description;
    public bool IsLatest { get; }
    public string DateText => Entry.CreatedLocal == DateTime.MinValue
        ? ""
        : Entry.CreatedLocal.ToString("dd.MM.yyyy HH:mm");

    public string TypeLabel => Entry.RestorePointType switch
    {
        0 => Loc.I["rp_t_install"],
        1 => Loc.I["rp_t_uninstall"],
        7 or 18 => Loc.I["rp_t_update"],
        10 => Loc.I["rp_t_driver"],
        12 => Loc.I["rp_t_settings"],
        _ => Loc.I["rp_t_system"]
    };

    public string TypeKind => Entry.RestorePointType switch
    {
        0 or 1 or 10 => "blue",
        7 or 18 => "green",
        12 => "gold",
        _ => "muted"
    };

    public Brush PillBg => MakePillBrush(TypeKind, isBg: true);
    public Brush PillFg => MakePillBrush(TypeKind, isBg: false);
    public Brush LatestBg => MakePillBrush("green", isBg: true);
    public Brush LatestFg => MakePillBrush("green", isBg: false);

    public string MetaText
    {
        get
        {
            string age = FormatAge(Entry.CreatedLocal);
            string baseText = string.Format(Loc.I["rp_meta_fmt"], SequenceNumber, age);
            return IsLatest ? baseText + "  ·  " + Loc.I["rp_meta_newest"] : baseText;
        }
    }

    private bool _selected;
    public bool Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value))
                _onSelectionChanged();
        }
    }

    public RelayCommand DeleteSingleCommand { get; }

    public void RefreshVisuals()
    {
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(TypeLabel));
        OnPropertyChanged(nameof(MetaText));
        OnPropertyChanged(nameof(PillBg));
        OnPropertyChanged(nameof(PillFg));
        OnPropertyChanged(nameof(LatestBg));
        OnPropertyChanged(nameof(LatestFg));
    }

    private static string FormatAge(DateTime local)
    {
        if (local == DateTime.MinValue) return "";
        var days = (int)Math.Floor((DateTime.Now.Date - local.Date).TotalDays);
        if (days <= 0) return Loc.I["rp_age_today"];
        if (days == 1) return Loc.I["rp_age_yesterday"];
        return string.Format(Loc.I["rp_age_days"], days);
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

    private static SolidColorBrush MakePillBrush(string kind, bool isBg)
    {
        bool light = IsLightTheme();
        Color c = (kind, isBg, light) switch
        {
            ("gold", true, true) => Color.FromArgb(36, 180, 125, 10),
            ("gold", false, true) => Color.FromRgb(145, 95, 5),
            ("gold", true, false) => Color.FromArgb(46, 240, 190, 70),
            ("gold", false, false) => Color.FromRgb(245, 205, 105),

            ("green", true, true) => Color.FromArgb(30, 16, 150, 85),
            ("green", false, true) => Color.FromRgb(16, 125, 70),
            ("green", true, false) => Color.FromArgb(42, 70, 210, 130),
            ("green", false, false) => Color.FromRgb(105, 225, 155),

            ("blue", true, true) => Color.FromArgb(30, 35, 115, 215),
            ("blue", false, true) => Color.FromRgb(25, 95, 185),
            ("blue", true, false) => Color.FromArgb(44, 90, 165, 255),
            ("blue", false, false) => Color.FromRgb(135, 195, 255),

            (_, true, true) => Color.FromArgb(24, 90, 95, 105),
            (_, false, true) => Color.FromRgb(85, 90, 100),
            (_, true, false) => Color.FromArgb(36, 160, 165, 175),
            (_, false, false) => Color.FromRgb(185, 190, 200),
        };
        var br = new SolidColorBrush(c);
        br.Freeze();
        return br;
    }
}

public sealed partial class MainViewModel
{
    public ObservableCollection<RestorePointVm> RestorePoints { get; } = new();

    private bool _rpLoaded;
    private ShadowStorageInfo _rpStorage = new("C:", 0, 0, true);
    private bool _rpAccessDenied;
    private volatile bool _rpCancelRequested;

    private bool _rpBusy;
    public bool RpBusy
    {
        get => _rpBusy;
        private set
        {
            if (Set(ref _rpBusy, value))
            {
                OnPropertyChanged(nameof(RpEmptyVisible));
                RefreshRpCommands();
            }
        }
    }

    private bool _rpCreating;
    public bool RpCreating
    {
        get => _rpCreating;
        private set
        {
            if (Set(ref _rpCreating, value))
            {
                OnPropertyChanged(nameof(RpNotCreating));
                RefreshRpCommands();
            }
        }
    }
    public bool RpNotCreating => !_rpCreating;

    private bool _rpCancelling;
    public bool RpCancelling
    {
        get => _rpCancelling;
        private set
        {
            if (Set(ref _rpCancelling, value))
                RefreshRpCommands();
        }
    }

    private string _rpNewDesc = "";
    public string RpNewDesc
    {
        get => _rpNewDesc;
        set
        {
            if (Set(ref _rpNewDesc, value))
                OnPropertyChanged(nameof(RpPlaceholderVisible));
        }
    }
    public bool RpPlaceholderVisible => string.IsNullOrEmpty(_rpNewDesc);

    private string _rpStatusText = "";
    public string RpStatusText
    {
        get => _rpStatusText;
        private set
        {
            if (Set(ref _rpStatusText, value))
                OnPropertyChanged(nameof(HasRpStatus));
        }
    }
    public bool HasRpStatus => !string.IsNullOrEmpty(_rpStatusText);

    public string RpCountLine => string.Format(Loc.I["rp_stat_prefix"], RestorePoints.Count, _rpStorage.SystemDrive);
    public string RpUsedHighlight => Format.Bytes(_rpStorage.UsedBytes);
    public string RpLimitSuffix => _rpStorage.MaxBytes > 0
        ? string.Format(Loc.I["rp_stat_limit"], Format.Bytes(_rpStorage.MaxBytes), (int)Math.Round(RpStoragePercent))
        : "";
    public double RpStoragePercent => _rpStorage.MaxBytes > 0
        ? Math.Clamp(100.0 * _rpStorage.UsedBytes / _rpStorage.MaxBytes, 0, 100)
        : 0;
    public bool ShowRpStorageBar => _rpStorage.MaxBytes > 0;

    public bool RpProtectionDisabled => !RpBusy && !_rpAccessDenied && !_rpStorage.ProtectionEnabled && RestorePoints.Count == 0;
    public bool RpEmptyVisible => !RpBusy && RestorePoints.Count == 0;
    public string RpEmptyTitle => _rpAccessDenied
        ? Loc.I["rp_err_access"]
        : (RpProtectionDisabled
            ? string.Format(Loc.I["rp_disabled_t"], _rpStorage.SystemDrive)
            : Loc.I["rp_empty_t"]);
    public string RpEmptySub => _rpAccessDenied
        ? Loc.I["rp_err_access_sub"]
        : (RpProtectionDisabled
            ? Loc.I["rp_disabled_sub"]
            : Loc.I["rp_empty_sub"]);

    private int _rpSelectedCount;
    public bool HasRpSelected => _rpSelectedCount > 0;
    public bool CanDeleteOldRp => !RpBusy && RestorePoints.Count > 1;
    public string RpDeleteSelText => _rpSelectedCount > 0
        ? string.Format(Loc.I["rp_del_sel_n"], _rpSelectedCount)
        : Loc.I["rp_del_sel"];

    public RelayCommand RefreshRestorePointsCommand { get; private set; } = null!;
    public RelayCommand CreateRestorePointCommand { get; private set; } = null!;
    public RelayCommand CancelCreateRpCommand { get; private set; } = null!;
    public RelayCommand DeleteSelectedRpCommand { get; private set; } = null!;
    public RelayCommand DeleteOldRpCommand { get; private set; } = null!;
    public RelayCommand OpenSystemRestoreCommand { get; private set; } = null!;
    public RelayCommand OpenProtectionSettingsCommand { get; private set; } = null!;

    private void InitRestorePoints()
    {
        RefreshRestorePointsCommand = new RelayCommand(() => _ = LoadRestorePointsAsync(), () => !RpBusy);
        CreateRestorePointCommand = new RelayCommand(() => _ = CreateRestorePointManualAsync(), () => !RpBusy);
        CancelCreateRpCommand = new RelayCommand(CancelCreateRp, () => RpCreating && !RpCancelling);
        DeleteSelectedRpCommand = new RelayCommand(() => _ = DeleteSelectedRpAsync(), () => !RpBusy && _rpSelectedCount > 0);
        DeleteOldRpCommand = new RelayCommand(() => _ = DeleteOldRpAsync(), () => !RpBusy && RestorePoints.Count > 1);
        OpenSystemRestoreCommand = new RelayCommand(RestorePointService.OpenSystemRestoreWizard);
        OpenProtectionSettingsCommand = new RelayCommand(RestorePointService.OpenProtectionSettings);
    }

    private void CancelCreateRp()
    {
        if (!RpCreating || RpCancelling) return;
        _rpCancelRequested = true;
        RpCancelling = true;
        RpStatusText = Loc.I["rp_cancelling"];
    }

    public void EnsureRestorePointsLoaded()
    {
        if (_rpLoaded) return;
        _rpLoaded = true;
        _ = LoadRestorePointsAsync();
    }

    private async Task LoadRestorePointsAsync()
    {
        if (RpBusy) return;
        RpBusy = true;
        RpStatusText = Loc.I["rp_loading"];
        try
        {
            var snap = await Task.Run(RestorePointService.LoadSnapshot);
            _rpStorage = snap.Storage;
            _rpAccessDenied = snap.AccessDenied;

            RestorePoints.Clear();
            for (int i = 0; i < snap.Points.Count; i++)
                RestorePoints.Add(new RestorePointVm(snap.Points[i], isLatest: i == 0, UpdateRpSelection, OnDeleteSingleRp));

            UpdateRpSelection();
            RaiseRpSummaryProps();
            RpStatusText = "";
        }
        catch (Exception ex)
        {
            RpStatusText = string.Format(Loc.I["err"], ex.Message);
        }
        finally
        {
            RpBusy = false;
            RaiseRpSummaryProps();
        }
    }

    private async Task CreateRestorePointManualAsync()
    {
        if (RpBusy) return;
        string desc = string.IsNullOrWhiteSpace(RpNewDesc) ? Loc.I["rp_default_name"] : RpNewDesc.Trim();

        _rpCancelRequested = false;
        RpCancelling = false;
        RpCreating = true;
        RpBusy = true;
        RpStatusText = Loc.I["rp_creating"];
        try
        {
            var (outcome, last) = await Task.Run(() => RestorePointService.CreateCancellable(
                desc,
                () => _rpCancelRequested,
                () => Application.Current?.Dispatcher.BeginInvoke(() => RpStatusText = Loc.I["rp_cancelling"])));

            switch (outcome)
            {
                case RestorePointCreateOutcome.Created:
                    RpNewDesc = "";
                    ToastService.Ok(Loc.I["rp_created_ok"]);
                    RpStatusText = Loc.I["rp_created_ok"];
                    break;
                case RestorePointCreateOutcome.Cancelled:
                    ToastService.Info(Loc.I["rp_cancelled"]);
                    RpStatusText = Loc.I["rp_cancelled"];
                    break;
                case RestorePointCreateOutcome.RecentExists:
                    string when = last?.ToString("dd.MM.yyyy HH:mm") ?? "";
                    string msg = string.Format(Loc.I["rp_recent_24h"], when);
                    ToastService.Warn(msg);
                    RpStatusText = msg;
                    break;
                default:
                    ToastService.Error(Loc.I["rp_create_fail"]);
                    RpStatusText = Loc.I["rp_create_fail"];
                    break;
            }
        }
        finally
        {
            RpCreating = false;
            RpCancelling = false;
            RpBusy = false;
        }

        await LoadRestorePointsAsync();
    }

    private void OnDeleteSingleRp(RestorePointVm item)
    {
        if (RpBusy) return;
        string q = string.Format(Loc.I["rp_del_one_q"], item.Description, item.DateText);
        if (MessageBox.Show(q, "NakClean", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        _ = DeleteRpListAsync(new[] { item.SequenceNumber });
    }

    private async Task DeleteSelectedRpAsync()
    {
        var seqs = RestorePoints.Where(r => r.Selected).Select(r => r.SequenceNumber).ToList();
        if (seqs.Count == 0) return;

        string q = string.Format(Loc.I["rp_del_many_q"], seqs.Count);
        if (MessageBox.Show(q, "NakClean", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        await DeleteRpListAsync(seqs);
    }

    private async Task DeleteOldRpAsync()
    {
        if (RestorePoints.Count <= 1) return;
        var older = RestorePoints.Skip(1).Select(r => r.SequenceNumber).ToList();
        string newestName = RestorePoints[0].Description;

        string q = string.Format(Loc.I["rp_del_old_q"], older.Count, newestName);
        if (MessageBox.Show(q, "NakClean", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        await DeleteRpListAsync(older);
    }

    private async Task DeleteRpListAsync(IReadOnlyList<uint> seqs)
    {
        if (RpBusy || seqs.Count == 0) return;
        RpBusy = true;
        RpStatusText = Loc.I["rp_deleting"];
        try
        {
            var (ok, fail) = await Task.Run(() => RestorePointService.DeleteMany(seqs));
            if (fail == 0)
                ToastService.Ok(string.Format(Loc.I["rp_del_done"], ok));
            else
                ToastService.Warn(string.Format(Loc.I["rp_del_partial"], ok, fail));
        }
        finally
        {
            RpBusy = false;
        }

        await LoadRestorePointsAsync();
    }

    private void UpdateRpSelection()
    {
        _rpSelectedCount = RestorePoints.Count(r => r.Selected);
        OnPropertyChanged(nameof(HasRpSelected));
        OnPropertyChanged(nameof(RpDeleteSelText));
        RefreshRpCommands();
    }

    private void RaiseRpSummaryProps()
    {
        OnPropertyChanged(nameof(RpCountLine));
        OnPropertyChanged(nameof(RpUsedHighlight));
        OnPropertyChanged(nameof(RpLimitSuffix));
        OnPropertyChanged(nameof(RpStoragePercent));
        OnPropertyChanged(nameof(ShowRpStorageBar));
        OnPropertyChanged(nameof(RpProtectionDisabled));
        OnPropertyChanged(nameof(RpEmptyVisible));
        OnPropertyChanged(nameof(RpEmptyTitle));
        OnPropertyChanged(nameof(RpEmptySub));
        OnPropertyChanged(nameof(CanDeleteOldRp));
        RefreshRpCommands();
    }

    private void RefreshRpCommands()
    {
        RefreshRestorePointsCommand?.RaiseCanExecuteChanged();
        CreateRestorePointCommand?.RaiseCanExecuteChanged();
        CancelCreateRpCommand?.RaiseCanExecuteChanged();
        DeleteSelectedRpCommand?.RaiseCanExecuteChanged();
        DeleteOldRpCommand?.RaiseCanExecuteChanged();
    }

    public void RefreshRestorePointsVisuals()
    {
        foreach (var rp in RestorePoints) rp.RefreshVisuals();
        RaiseRpSummaryProps();
        OnPropertyChanged(nameof(RpDeleteSelText));
    }
}
