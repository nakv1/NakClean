using System.Windows;
using System.Windows.Media;
using NakClean.Services;

namespace NakClean.ViewModels;

public sealed partial class MainViewModel
{
    private bool _powerLoaded;
    private PowerStateSnapshot _power = new(
        PowerPlanSlot.Balanced, "", HibernateMode.Full, 0, 0, 0, "C:", BatteryLimitVendor.NotLaptop, 0);

    private bool _powerBusy;
    public bool PowerBusy
    {
        get => _powerBusy;
        private set
        {
            if (Set(ref _powerBusy, value))
                RaisePowerCommands();
        }
    }

    private string _powerNote = "";
    public string PowerNote { get => _powerNote; private set => Set(ref _powerNote, value); }

    // Активные карточки схем питания
    public bool IsPlanSaver => _power.ActivePlan == PowerPlanSlot.PowerSaver;
    public bool IsPlanBalanced => _power.ActivePlan == PowerPlanSlot.Balanced;
    public bool IsPlanHigh => _power.ActivePlan == PowerPlanSlot.HighPerformance;
    public bool IsPlanUltimate => _power.ActivePlan == PowerPlanSlot.UltimatePerformance;
    public bool HasCustomPlan => _power.ActivePlan == PowerPlanSlot.None && !string.IsNullOrWhiteSpace(_power.ActivePlanName);
    public string CustomPlanText => string.Format(Loc.I["pw_custom_active"], _power.ActivePlanName);

    // Активные карточки гибернации
    public bool IsHiberFull => _power.HiberMode == HibernateMode.Full;
    public bool IsHiberReduced => _power.HiberMode == HibernateMode.Reduced;
    public bool IsHiberOff => _power.HiberMode == HibernateMode.Off;

    public string HiberBadgeText => _power.HiberMode == HibernateMode.Off
        ? Loc.I["pw_hib_badge_off"]
        : string.Format(Loc.I["pw_hib_badge_used"], Format.Bytes(_power.HiberFileBytes), _power.SystemDrive);

    public string HiberFullSizeText => "~" + Format.Bytes(_power.EstFullBytes);
    public string HiberReducedSizeText
    {
        get
        {
            long save = Math.Max(0, _power.HiberFileBytes - _power.EstReducedBytes);
            return _power.HiberMode == HibernateMode.Full && save > 100 * 1024 * 1024
                ? string.Format(Loc.I["pw_hib_red_save"], Format.Bytes(_power.EstReducedBytes), Format.Bytes(save))
                : "~" + Format.Bytes(_power.EstReducedBytes);
        }
    }
    public string HiberOffSizeText => _power.HiberFileBytes > 0
        ? string.Format(Loc.I["pw_hib_off_save"], Format.Bytes(_power.HiberFileBytes))
        : Loc.I["pw_hib_off_zero"];

    // Ограничение заряда батареи (только ноутбук)
    public bool ShowBatteryLimitSection => IsLaptop;
    public bool BatteryLimitSupported => _power.BatteryVendor is BatteryLimitVendor.Asus or BatteryLimitVendor.Lenovo;
    public bool BatteryLimitAsus => _power.BatteryVendor == BatteryLimitVendor.Asus;
    public bool BatteryLimitLenovo => _power.BatteryVendor == BatteryLimitVendor.Lenovo;
    public bool BatteryLimitUnsupported => IsLaptop && !BatteryLimitSupported;

    public bool IsBatLim60 => _power.BatteryLimitPercent == 60;
    public bool IsBatLim80 => _power.BatteryLimitPercent == 80;
    public bool IsBatLim100 => _power.BatteryLimitPercent == 100;

    public string BatteryLimitBadge => _power.BatteryVendor switch
    {
        BatteryLimitVendor.Asus => _power.BatteryLimitPercent > 0
            ? string.Format(Loc.I["pw_bat_cur"], _power.BatteryLimitPercent)
            : Loc.I["pw_bat_asus_ready"],
        BatteryLimitVendor.Lenovo => _power.BatteryLimitPercent == 80
            ? Loc.I["pw_bat_lenovo_on"]
            : Loc.I["pw_bat_lenovo_off"],
        _ => ""
    };

    // Цвета рамок (активная золотая / обычная)
    public Brush BorderSaver => PlanBorder(IsPlanSaver);
    public Brush BorderBalanced => PlanBorder(IsPlanBalanced);
    public Brush BorderHigh => PlanBorder(IsPlanHigh);
    public Brush BorderUltimate => PlanBorder(IsPlanUltimate);
    public Brush BorderHiberFull => PlanBorder(IsHiberFull);
    public Brush BorderHiberReduced => PlanBorder(IsHiberReduced);
    public Brush BorderHiberOff => PlanBorder(IsHiberOff);
    public Brush BorderBat60 => PlanBorder(IsBatLim60);
    public Brush BorderBat80 => PlanBorder(IsBatLim80);
    public Brush BorderBat100 => PlanBorder(IsBatLim100);

    public RelayCommand RefreshPowerCommand { get; private set; } = null!;
    public RelayCommand SetPlanSaverCommand { get; private set; } = null!;
    public RelayCommand SetPlanBalancedCommand { get; private set; } = null!;
    public RelayCommand SetPlanHighCommand { get; private set; } = null!;
    public RelayCommand SetPlanUltimateCommand { get; private set; } = null!;
    public RelayCommand SetHiberFullCommand { get; private set; } = null!;
    public RelayCommand SetHiberReducedCommand { get; private set; } = null!;
    public RelayCommand SetHiberOffCommand { get; private set; } = null!;
    public RelayCommand SetBatLim60Command { get; private set; } = null!;
    public RelayCommand SetBatLim80Command { get; private set; } = null!;
    public RelayCommand SetBatLim100Command { get; private set; } = null!;

    private void InitPower()
    {
        RefreshPowerCommand = new RelayCommand(() => _ = LoadPowerAsync(), () => !PowerBusy);
        SetPlanSaverCommand = new RelayCommand(() => _ = ApplyPowerPlanAsync(PowerPlanSlot.PowerSaver), () => !PowerBusy);
        SetPlanBalancedCommand = new RelayCommand(() => _ = ApplyPowerPlanAsync(PowerPlanSlot.Balanced), () => !PowerBusy);
        SetPlanHighCommand = new RelayCommand(() => _ = ApplyPowerPlanAsync(PowerPlanSlot.HighPerformance), () => !PowerBusy);
        SetPlanUltimateCommand = new RelayCommand(() => _ = ApplyPowerPlanAsync(PowerPlanSlot.UltimatePerformance), () => !PowerBusy);
        SetHiberFullCommand = new RelayCommand(() => _ = ApplyHibernateAsync(HibernateMode.Full), () => !PowerBusy);
        SetHiberReducedCommand = new RelayCommand(() => _ = ApplyHibernateAsync(HibernateMode.Reduced), () => !PowerBusy);
        SetHiberOffCommand = new RelayCommand(() => _ = ApplyHibernateAsync(HibernateMode.Off), () => !PowerBusy);
        SetBatLim60Command = new RelayCommand(() => _ = ApplyBatteryLimitAsync(60), () => !PowerBusy && BatteryLimitAsus);
        SetBatLim80Command = new RelayCommand(() => _ = ApplyBatteryLimitAsync(80), () => !PowerBusy && BatteryLimitSupported);
        SetBatLim100Command = new RelayCommand(() => _ = ApplyBatteryLimitAsync(100), () => !PowerBusy && BatteryLimitSupported);
    }

    public void EnsurePowerLoaded()
    {
        if (_powerLoaded) return;
        _powerLoaded = true;
        _ = LoadPowerAsync();
    }

    private async Task LoadPowerAsync()
    {
        if (PowerBusy) return;
        PowerBusy = true;
        try
        {
            var settings = AppSettings.Load();
            _power = await Task.Run(() => PowerManagementService.ReadState(IsLaptop, settings.BatteryLimitPercent));
            RaiseAllPowerProps();
        }
        finally
        {
            PowerBusy = false;
        }
    }

    private async Task ApplyPowerPlanAsync(PowerPlanSlot slot)
    {
        if (PowerBusy || _power.ActivePlan == slot) return;
        PowerBusy = true;
        try
        {
            bool ok = await Task.Run(() => PowerManagementService.SetPowerPlan(slot));
            var settings = AppSettings.Load();
            _power = await Task.Run(() => PowerManagementService.ReadState(IsLaptop, settings.BatteryLimitPercent));
            RaiseAllPowerProps();

            if (ok) ToastService.Ok(Loc.I["pw_plan_ok"]);
            else ToastService.Warn(Loc.I["pw_plan_fail"]);
        }
        finally
        {
            PowerBusy = false;
        }
    }

    private async Task ApplyHibernateAsync(HibernateMode mode)
    {
        if (PowerBusy || _power.HiberMode == mode) return;
        long beforeBytes = _power.HiberFileBytes;
        PowerBusy = true;
        try
        {
            bool ok = await Task.Run(() => PowerManagementService.SetHibernateMode(mode));
            var settings = AppSettings.Load();
            _power = await Task.Run(() => PowerManagementService.ReadState(IsLaptop, settings.BatteryLimitPercent));
            RaiseAllPowerProps();
            RefreshDisks();

            if (ok)
            {
                long freed = Math.Max(0, beforeBytes - _power.HiberFileBytes);
                if (freed > 50 * 1024 * 1024)
                    ToastService.Ok(string.Format(Loc.I["pw_hib_freed"], Format.Bytes(freed)));
                else
                    ToastService.Ok(Loc.I["pw_hib_ok"]);
            }
            else
            {
                ToastService.Warn(Loc.I["pw_hib_fail"]);
            }
        }
        finally
        {
            PowerBusy = false;
        }
    }

    private async Task ApplyBatteryLimitAsync(int percent)
    {
        if (PowerBusy || !BatteryLimitSupported) return;
        PowerBusy = true;
        try
        {
            bool ok = await Task.Run(() => PowerManagementService.SetBatteryLimit(_power.BatteryVendor, percent));
            if (ok)
            {
                var settings = AppSettings.Load();
                settings.BatteryLimitPercent = percent;
                settings.Save();
                _power = _power with { BatteryLimitPercent = percent };
                RaiseAllPowerProps();
                ToastService.Ok(string.Format(Loc.I["pw_bat_ok"], percent));
            }
            else
            {
                ToastService.Warn(Loc.I["pw_bat_fail"]);
            }
        }
        finally
        {
            PowerBusy = false;
        }
    }

    private static Brush PlanBorder(bool active)
    {
        try
        {
            string key = active ? "AccentTextBrush" : "CtrlBorderBrush";
            if (Application.Current?.Resources[key] is Brush b) return b;
        }
        catch { }
        return Brushes.Gray;
    }

    public void RefreshPowerVisuals()
    {
        RaiseAllPowerProps();
    }

    private void RaiseAllPowerProps()
    {
        PowerNote = Loc.I["pw_note"];
        OnPropertyChanged(nameof(IsPlanSaver));
        OnPropertyChanged(nameof(IsPlanBalanced));
        OnPropertyChanged(nameof(IsPlanHigh));
        OnPropertyChanged(nameof(IsPlanUltimate));
        OnPropertyChanged(nameof(HasCustomPlan));
        OnPropertyChanged(nameof(CustomPlanText));
        OnPropertyChanged(nameof(IsHiberFull));
        OnPropertyChanged(nameof(IsHiberReduced));
        OnPropertyChanged(nameof(IsHiberOff));
        OnPropertyChanged(nameof(HiberBadgeText));
        OnPropertyChanged(nameof(HiberFullSizeText));
        OnPropertyChanged(nameof(HiberReducedSizeText));
        OnPropertyChanged(nameof(HiberOffSizeText));
        OnPropertyChanged(nameof(ShowBatteryLimitSection));
        OnPropertyChanged(nameof(BatteryLimitSupported));
        OnPropertyChanged(nameof(BatteryLimitAsus));
        OnPropertyChanged(nameof(BatteryLimitLenovo));
        OnPropertyChanged(nameof(BatteryLimitUnsupported));
        OnPropertyChanged(nameof(IsBatLim60));
        OnPropertyChanged(nameof(IsBatLim80));
        OnPropertyChanged(nameof(IsBatLim100));
        OnPropertyChanged(nameof(BatteryLimitBadge));
        OnPropertyChanged(nameof(BorderSaver));
        OnPropertyChanged(nameof(BorderBalanced));
        OnPropertyChanged(nameof(BorderHigh));
        OnPropertyChanged(nameof(BorderUltimate));
        OnPropertyChanged(nameof(BorderHiberFull));
        OnPropertyChanged(nameof(BorderHiberReduced));
        OnPropertyChanged(nameof(BorderHiberOff));
        OnPropertyChanged(nameof(BorderBat60));
        OnPropertyChanged(nameof(BorderBat80));
        OnPropertyChanged(nameof(BorderBat100));
        RaisePowerCommands();
    }

    private void RaisePowerCommands()
    {
        RefreshPowerCommand?.RaiseCanExecuteChanged();
        SetPlanSaverCommand?.RaiseCanExecuteChanged();
        SetPlanBalancedCommand?.RaiseCanExecuteChanged();
        SetPlanHighCommand?.RaiseCanExecuteChanged();
        SetPlanUltimateCommand?.RaiseCanExecuteChanged();
        SetHiberFullCommand?.RaiseCanExecuteChanged();
        SetHiberReducedCommand?.RaiseCanExecuteChanged();
        SetHiberOffCommand?.RaiseCanExecuteChanged();
        SetBatLim60Command?.RaiseCanExecuteChanged();
        SetBatLim80Command?.RaiseCanExecuteChanged();
        SetBatLim100Command?.RaiseCanExecuteChanged();
    }
}
