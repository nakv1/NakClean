using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using NakClean.Services;

namespace NakClean.ViewModels;

public sealed class NetworkAdapterVm : ViewModelBase
{
    public NetworkAdapterVm(NetworkAdapterInfo info) => Info = info;

    public NetworkAdapterInfo Info { get; }
    public int InterfaceIndex => Info.InterfaceIndex;
    public string Name => Info.Name;
    public string DnsText => Info.DnsDisplay;
    public bool IsVpn => Info.IsVpnOrVirtual;
    public bool IsDhcp => Info.IsDhcpDns;

    public string ModeBadge => IsVpn
        ? Loc.I["net_badge_vpn"]
        : (IsDhcp ? Loc.I["net_badge_dhcp"] : Loc.I["net_badge_manual"]);

    public Brush ModeBg => NetBrushes.Pill(IsVpn ? "muted" : (IsDhcp ? "blue" : "green"), bg: true);
    public Brush ModeFg => NetBrushes.Pill(IsVpn ? "muted" : (IsDhcp ? "blue" : "green"), bg: false);
    public Brush DotBrush => NetBrushes.Pill(IsVpn ? "muted" : "green", bg: false);

    public void RefreshVisuals()
    {
        OnPropertyChanged(nameof(ModeBadge));
        OnPropertyChanged(nameof(ModeBg));
        OnPropertyChanged(nameof(ModeFg));
        OnPropertyChanged(nameof(DotBrush));
    }
}

public sealed class NetworkTargetOption(int? interfaceIndex, string label, bool isAllNonVpn)
{
    public int? InterfaceIndex { get; } = interfaceIndex;
    public string Label { get; } = label;
    public bool IsAllNonVpn { get; } = isAllNonVpn;
    public override string ToString() => Label;
}

public sealed class DnsPresetVm : ViewModelBase
{
    private readonly Action<DnsPresetVm> _onApply;

    public DnsPresetVm(DnsPresetSpec spec, Action<DnsPresetVm> onApply)
    {
        Spec = spec;
        _onApply = onApply;
        ApplyCommand = new RelayCommand(() => _onApply(this));
    }

    public DnsPresetSpec Spec { get; }
    public string Id => Spec.Id;
    public string Name => Loc.I[Spec.NameKey];
    public string Description => Loc.I[Spec.DescKey];
    public string Addresses => Spec.IsDhcp ? Loc.I["net_dhcp_addr"] : Spec.AddressesText;
    public IReadOnlyList<string> Tags => Spec.TagKeys.Select(k => Loc.I[k]).ToList();

    private bool _isActive;
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (Set(ref _isActive, value))
            {
                OnPropertyChanged(nameof(CardBorder));
                OnPropertyChanged(nameof(ShowActiveBadge));
            }
        }
    }

    private int? _pingMs;
    public int? PingMs
    {
        get => _pingMs;
        set
        {
            if (Set(ref _pingMs, value))
                RefreshPingVisuals();
        }
    }

    private bool _isFastest;
    public bool IsFastest
    {
        get => _isFastest;
        set
        {
            if (Set(ref _isFastest, value))
                RefreshPingVisuals();
        }
    }

    public bool ShowActiveBadge => IsActive;
    public bool ShowRecommendedBadge => Spec.IsRecommended && PingMs is null && !IsActive;
    public bool ShowPingBadge => PingMs is not null && !Spec.IsDhcp;

    public string PingBadgeText
    {
        get
        {
            if (PingMs is null) return "";
            if (PingMs < 0) return Loc.I["net_ping_na"];
            return IsFastest
                ? string.Format(Loc.I["net_ping_fastest"], PingMs.Value)
                : string.Format(Loc.I["net_ping_ms"], PingMs.Value);
        }
    }

    public Brush PingBadgeBg => NetBrushes.Pill(
        PingMs is < 0 ? "red" : (IsFastest ? "green" : "muted"), bg: true);

    public Brush PingBadgeFg => NetBrushes.Pill(
        PingMs is < 0 ? "red" : (IsFastest ? "green" : "muted"), bg: false);

    public Brush RecommendedBg => NetBrushes.Pill("blue", bg: true);
    public Brush RecommendedFg => NetBrushes.Pill("blue", bg: false);
    public Brush ActiveBg => NetBrushes.Pill("gold", bg: true);
    public Brush ActiveFg => NetBrushes.Pill("gold", bg: false);

    public Brush CardBorder => NetBrushes.CardBorder(IsActive);

    public RelayCommand ApplyCommand { get; }

    public void RefreshVisuals()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(Addresses));
        OnPropertyChanged(nameof(Tags));
        OnPropertyChanged(nameof(CardBorder));
        OnPropertyChanged(nameof(RecommendedBg));
        OnPropertyChanged(nameof(RecommendedFg));
        OnPropertyChanged(nameof(ActiveBg));
        OnPropertyChanged(nameof(ActiveFg));
        RefreshPingVisuals();
    }

    private void RefreshPingVisuals()
    {
        OnPropertyChanged(nameof(ShowRecommendedBadge));
        OnPropertyChanged(nameof(ShowPingBadge));
        OnPropertyChanged(nameof(PingBadgeText));
        OnPropertyChanged(nameof(PingBadgeBg));
        OnPropertyChanged(nameof(PingBadgeFg));
    }
}

public sealed class PingNodeVm : ViewModelBase
{
    public PingNodeVm(PingNodeResult res) => Result = res;
    public PingNodeResult Result { get; }

    public string Label => Loc.I[Result.LabelKey];
    public string TargetIp => Result.TargetIp;
    public string MetricsText => Result.Reachable
        ? string.Format(Loc.I["net_node_metrics"], Result.AvgMs, Result.JitterMs, Result.LossPercent)
        : Loc.I["net_node_unreach"];

    public string StatusKind => !Result.Reachable || Result.LossPercent >= 20
        ? "red"
        : (Result.LossPercent > 0 || Result.JitterMs > 25 || Result.AvgMs > 120 ? "gold" : "green");

    public string StatusText => StatusKind switch
    {
        "green" => Loc.I["net_st_ok"],
        "gold" => Loc.I["net_st_warn"],
        _ => Loc.I["net_st_bad"]
    };

    public Brush StatusBg => NetBrushes.Pill(StatusKind, bg: true);
    public Brush StatusFg => NetBrushes.Pill(StatusKind, bg: false);

    public void RefreshVisuals()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(MetricsText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusBg));
        OnPropertyChanged(nameof(StatusFg));
    }
}

internal static class NetBrushes
{
    private static bool IsLight()
    {
        try
        {
            if (Application.Current?.Resources["TextBrush"] is SolidColorBrush b)
                return b.Color.R < 100;
        }
        catch { }
        return false;
    }

    public static Brush CardBorder(bool active)
    {
        try
        {
            string key = active ? "AccentTextBrush" : "CardBorderBrush";
            if (Application.Current?.Resources[key] is Brush b) return b;
        }
        catch { }
        return Brushes.Gray;
    }

    public static SolidColorBrush Pill(string kind, bool bg)
    {
        bool light = IsLight();
        Color c = (kind, bg, light) switch
        {
            ("green", true, true) => Color.FromArgb(30, 16, 150, 85),
            ("green", false, true) => Color.FromRgb(16, 125, 70),
            ("green", true, false) => Color.FromArgb(42, 70, 210, 130),
            ("green", false, false) => Color.FromRgb(105, 225, 155),

            ("gold", true, true) => Color.FromArgb(36, 180, 125, 10),
            ("gold", false, true) => Color.FromRgb(145, 95, 5),
            ("gold", true, false) => Color.FromArgb(46, 240, 190, 70),
            ("gold", false, false) => Color.FromRgb(245, 205, 105),

            ("blue", true, true) => Color.FromArgb(30, 35, 115, 215),
            ("blue", false, true) => Color.FromRgb(25, 95, 185),
            ("blue", true, false) => Color.FromArgb(44, 90, 165, 255),
            ("blue", false, false) => Color.FromRgb(135, 195, 255),

            ("red", true, true) => Color.FromArgb(30, 210, 45, 55),
            ("red", false, true) => Color.FromRgb(185, 35, 45),
            ("red", true, false) => Color.FromArgb(44, 235, 80, 85),
            ("red", false, false) => Color.FromRgb(245, 125, 130),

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
    public ObservableCollection<NetworkAdapterVm> NetworkAdapters { get; } = new();
    public ObservableCollection<NetworkTargetOption> NetworkTargets { get; } = new();
    public ObservableCollection<DnsPresetVm> DnsPresets { get; } = new();
    public ObservableCollection<PingNodeVm> ConnectionNodes { get; } = new();

    private bool _networkLoaded;
    private string _connVerdictKind = "";
    private string _connVerdictKey = "";

    private NetworkTargetOption? _selectedNetworkTarget;
    public NetworkTargetOption? SelectedNetworkTarget
    {
        get => _selectedNetworkTarget;
        set
        {
            if (Set(ref _selectedNetworkTarget, value))
                UpdateActiveDnsHighlight();
        }
    }

    private bool _networkBusy;
    public bool NetworkBusy
    {
        get => _networkBusy;
        private set
        {
            if (Set(ref _networkBusy, value))
                RaiseNetworkCommands();
        }
    }

    private bool _dnsTesting;
    public bool DnsTesting
    {
        get => _dnsTesting;
        private set
        {
            if (Set(ref _dnsTesting, value))
            {
                OnPropertyChanged(nameof(TestAllDnsText));
                RaiseNetworkCommands();
            }
        }
    }

    public string TestAllDnsText => DnsTesting ? Loc.I["net_testing"] : Loc.I["net_test_all"];

    private bool _customDnsOpen;
    public bool CustomDnsOpen
    {
        get => _customDnsOpen;
        set
        {
            if (Set(ref _customDnsOpen, value))
                OnPropertyChanged(nameof(CustomDnsToggleText));
        }
    }
    public string CustomDnsToggleText => CustomDnsOpen ? Loc.I["net_custom_hide"] : Loc.I["net_custom_show"];

    private bool _isDhcpActive;
    public bool IsDhcpActive
    {
        get => _isDhcpActive;
        private set
        {
            if (Set(ref _isDhcpActive, value))
            {
                OnPropertyChanged(nameof(DhcpCardBorder));
                OnPropertyChanged(nameof(ShowDhcpUseButton));
                RaiseNetworkCommands();
            }
        }
    }
    public bool ShowDhcpUseButton => !IsDhcpActive;
    public Brush DhcpCardBorder => NetBrushes.CardBorder(IsDhcpActive);
    public Brush DhcpActiveBg => NetBrushes.Pill("gold", bg: true);
    public Brush DhcpActiveFg => NetBrushes.Pill("gold", bg: false);
    public Brush CustomDnsValidBrush => NetBrushes.Pill("green", bg: false);

    private string _customDnsPrimary = "";
    public string CustomDnsPrimary
    {
        get => _customDnsPrimary;
        set
        {
            if (Set(ref _customDnsPrimary, value))
                RaiseCustomDnsInputChanged();
        }
    }

    private string _customDnsSecondary = "";
    public string CustomDnsSecondary
    {
        get => _customDnsSecondary;
        set
        {
            if (Set(ref _customDnsSecondary, value))
                RaiseCustomDnsInputChanged();
        }
    }

    public bool CustomDnsPrimaryPhVisible => string.IsNullOrEmpty(_customDnsPrimary);
    public bool CustomDnsSecondaryPhVisible => string.IsNullOrEmpty(_customDnsSecondary);
    public bool CustomDnsPrimaryValid => NetworkService.IsValidIpv4(_customDnsPrimary, out _);
    public bool CustomDnsSecondaryValid => !string.IsNullOrWhiteSpace(_customDnsSecondary) && NetworkService.IsValidIpv4(_customDnsSecondary, out _);
    public bool HasCustomDnsInput => !string.IsNullOrWhiteSpace(_customDnsPrimary) || !string.IsNullOrWhiteSpace(_customDnsSecondary);
    private bool CanApplyCustomDns => !NetworkBusy && CustomDnsPrimaryValid && (string.IsNullOrWhiteSpace(_customDnsSecondary) || CustomDnsSecondaryValid);

    private void RaiseCustomDnsInputChanged()
    {
        OnPropertyChanged(nameof(CustomDnsPrimaryPhVisible));
        OnPropertyChanged(nameof(CustomDnsSecondaryPhVisible));
        OnPropertyChanged(nameof(CustomDnsPrimaryValid));
        OnPropertyChanged(nameof(CustomDnsSecondaryValid));
        OnPropertyChanged(nameof(HasCustomDnsInput));
        ApplyCustomDnsCommand?.RaiseCanExecuteChanged();
        ClearCustomDnsCommand?.RaiseCanExecuteChanged();
    }

    public bool HandleCustomDnsPaste(string? pastedText, bool isPrimaryField)
    {
        if (string.IsNullOrWhiteSpace(pastedText)) return false;
        var ips = new List<string>();
        foreach (Match m in Regex.Matches(pastedText, @"\b(?:\d{1,3}\.){3}\d{1,3}\b"))
        {
            if (NetworkService.IsValidIpv4(m.Value, out var norm) && !ips.Contains(norm, StringComparer.Ordinal))
                ips.Add(norm);
        }
        if (ips.Count == 0) return false;

        if (isPrimaryField)
        {
            CustomDnsPrimary = ips[0];
            if (ips.Count >= 2)
                CustomDnsSecondary = ips[1];
        }
        else
        {
            CustomDnsSecondary = ips[0];
        }
        return true;
    }

    public bool HasNetworkAdapters => NetworkAdapters.Count > 0;
    public bool NoNetworkAdapters => !HasNetworkAdapters;

    private bool _connTesting;
    public bool ConnTesting
    {
        get => _connTesting;
        private set
        {
            if (Set(ref _connTesting, value))
            {
                OnPropertyChanged(nameof(TestConnText));
                RaiseNetworkCommands();
            }
        }
    }
    public string TestConnText => ConnTesting ? Loc.I["net_conn_testing"] : Loc.I["net_conn_btn"];
    public bool HasConnectionResults => ConnectionNodes.Count > 0;
    public string ConnVerdictText => string.IsNullOrEmpty(_connVerdictKey) ? "" : Loc.I[_connVerdictKey];
    public Brush ConnVerdictBg => NetBrushes.Pill(string.IsNullOrEmpty(_connVerdictKind) ? "muted" : _connVerdictKind, bg: true);
    public Brush ConnVerdictFg => NetBrushes.Pill(string.IsNullOrEmpty(_connVerdictKind) ? "muted" : _connVerdictKind, bg: false);

    private bool _repairBusy;
    public bool RepairBusy
    {
        get => _repairBusy;
        private set
        {
            if (Set(ref _repairBusy, value))
                RaiseNetworkCommands();
        }
    }

    public RelayCommand RefreshNetworkCommand { get; private set; } = null!;
    public RelayCommand TestAllDnsCommand { get; private set; } = null!;
    public RelayCommand ApplyDhcpCommand { get; private set; } = null!;
    public RelayCommand ToggleCustomDnsCommand { get; private set; } = null!;
    public RelayCommand ApplyCustomDnsCommand { get; private set; } = null!;
    public RelayCommand ClearCustomDnsCommand { get; private set; } = null!;
    public RelayCommand TestConnectionCommand { get; private set; } = null!;
    public RelayCommand FlushDnsCommand { get; private set; } = null!;
    public RelayCommand RenewIpCommand { get; private set; } = null!;
    public RelayCommand ResetWinsockCommand { get; private set; } = null!;
    public RelayCommand ResetTcpIpCommand { get; private set; } = null!;

    private void InitNetwork()
    {
        foreach (var spec in NetworkService.Presets)
            DnsPresets.Add(new DnsPresetVm(spec, p => _ = ApplyDnsPresetAsync(p)));

        RefreshNetworkCommand = new RelayCommand(() => _ = LoadNetworkAsync(), () => !NetworkBusy);
        TestAllDnsCommand = new RelayCommand(() => _ = TestAllDnsAsync(), () => !DnsTesting && !NetworkBusy);
        ApplyDhcpCommand = new RelayCommand(() => _ = ApplyDhcpAsync(), () => !NetworkBusy && !IsDhcpActive);
        ToggleCustomDnsCommand = new RelayCommand(() => CustomDnsOpen = !CustomDnsOpen);
        ApplyCustomDnsCommand = new RelayCommand(() => _ = ApplyCustomDnsAsync(), () => CanApplyCustomDns);
        ClearCustomDnsCommand = new RelayCommand(() => { CustomDnsPrimary = ""; CustomDnsSecondary = ""; }, () => HasCustomDnsInput);
        TestConnectionCommand = new RelayCommand(() => _ = TestConnectionAsync(), () => !ConnTesting && !RepairBusy);
        FlushDnsCommand = new RelayCommand(() => _ = RunNetworkRepairAsync("flush"), () => !RepairBusy);
        RenewIpCommand = new RelayCommand(() => _ = RunNetworkRepairAsync("renew"), () => !RepairBusy);
        ResetWinsockCommand = new RelayCommand(() => _ = RunNetworkRepairAsync("winsock"), () => !RepairBusy);
        ResetTcpIpCommand = new RelayCommand(() => _ = RunNetworkRepairAsync("tcpip"), () => !RepairBusy);
    }

    public void EnsureNetworkLoaded()
    {
        if (_networkLoaded) return;
        _networkLoaded = true;
        _ = LoadNetworkAsync();
    }

    private async Task LoadNetworkAsync()
    {
        if (NetworkBusy) return;
        NetworkBusy = true;
        try
        {
            var prevIdx = SelectedNetworkTarget?.InterfaceIndex;
            bool prevAll = SelectedNetworkTarget?.IsAllNonVpn ?? true;

            var adapters = await Task.Run(NetworkService.GetAdapters);
            NetworkAdapters.Clear();
            foreach (var a in adapters)
                NetworkAdapters.Add(new NetworkAdapterVm(a));

            RebuildNetworkTargets(prevIdx, prevAll);
            OnPropertyChanged(nameof(HasNetworkAdapters));
            OnPropertyChanged(nameof(NoNetworkAdapters));
            UpdateActiveDnsHighlight();
        }
        finally
        {
            NetworkBusy = false;
        }
    }

    private void RebuildNetworkTargets(int? prevIdx, bool prevAll)
    {
        NetworkTargets.Clear();
        bool hasNonVpn = NetworkAdapters.Any(a => !a.IsVpn);
        if (hasNonVpn)
            NetworkTargets.Add(new NetworkTargetOption(null, Loc.I["net_target_all"], isAllNonVpn: true));

        foreach (var a in NetworkAdapters)
        {
            string lbl = a.IsVpn ? $"{a.Name} ({Loc.I["net_badge_vpn"]})" : a.Name;
            NetworkTargets.Add(new NetworkTargetOption(a.InterfaceIndex, lbl, isAllNonVpn: false));
        }

        if (prevAll && hasNonVpn)
            SelectedNetworkTarget = NetworkTargets.FirstOrDefault(t => t.IsAllNonVpn);
        else if (prevIdx is not null)
            SelectedNetworkTarget = NetworkTargets.FirstOrDefault(t => t.InterfaceIndex == prevIdx) ?? NetworkTargets.FirstOrDefault();
        else
            SelectedNetworkTarget = NetworkTargets.FirstOrDefault();
    }

    private List<int> GetTargetInterfaceIndices()
    {
        if (SelectedNetworkTarget is { IsAllNonVpn: true })
            return NetworkAdapters.Where(a => !a.IsVpn).Select(a => a.InterfaceIndex).ToList();
        if (SelectedNetworkTarget?.InterfaceIndex is int idx)
            return [idx];
        return [];
    }

    private void UpdateActiveDnsHighlight()
    {
        var indices = GetTargetInterfaceIndices().ToHashSet();
        var targets = NetworkAdapters.Where(a => indices.Contains(a.InterfaceIndex)).ToList();

        string activeId = "";
        bool dhcpActive = false;
        if (targets.Count > 0)
        {
            if (targets.All(a => a.IsDhcp))
            {
                dhcpActive = true;
            }
            else
            {
                string firstPrimary = targets[0].Info.DnsServers.FirstOrDefault() ?? "";
                if (!string.IsNullOrEmpty(firstPrimary) &&
                    targets.All(a => !a.IsDhcp && string.Equals(a.Info.DnsServers.FirstOrDefault(), firstPrimary, StringComparison.Ordinal)))
                {
                    var match = DnsPresets.FirstOrDefault(p => string.Equals(p.Spec.Primary, firstPrimary, StringComparison.Ordinal));
                    if (match is not null)
                    {
                        activeId = match.Id;
                    }
                    else if (!HasCustomDnsInput)
                    {
                        // Если задан свой нестандартный DNS - подставим его в поля, чтобы было сразу видно
                        CustomDnsPrimary = firstPrimary;
                        CustomDnsSecondary = targets[0].Info.DnsServers.Skip(1).FirstOrDefault() ?? "";
                    }
                }
            }
        }

        IsDhcpActive = dhcpActive;
        foreach (var p in DnsPresets)
            p.IsActive = p.Id == activeId;
    }

    private async Task ApplyDhcpAsync()
    {
        if (NetworkBusy) return;
        var indices = GetTargetInterfaceIndices();
        if (indices.Count == 0)
        {
            ToastService.Warn(Loc.I["net_no_target"]);
            return;
        }

        NetworkBusy = true;
        try
        {
            var res = await Task.Run(() => NetworkService.ApplyDns(indices, null, null));
            if (res.Success)
                ToastService.Ok(string.Format(Loc.I["net_apply_ok"], Loc.I["net_p_dhcp"]));
            else
                ToastService.Warn(string.Format(Loc.I["net_apply_fail"], res.Detail));
        }
        finally
        {
            NetworkBusy = false;
        }

        await LoadNetworkAsync();
    }

    private async Task TestAllDnsAsync()
    {
        if (DnsTesting) return;
        DnsTesting = true;
        try
        {
            var testable = DnsPresets.Where(p => !p.Spec.IsDhcp).ToList();
            foreach (var p in testable)
            {
                p.PingMs = null;
                p.IsFastest = false;
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var tasks = testable.Select(async p =>
            {
                int ms = await NetworkService.MeasureDnsMsAsync(p.Spec.Primary, cts.Token);
                return (Preset: p, Ms: ms);
            }).ToArray();

            var results = await Task.WhenAll(tasks);

            int bestMs = results.Where(r => r.Ms > 0).Select(r => r.Ms).DefaultIfEmpty(-1).Min();
            foreach (var (preset, ms) in results)
            {
                preset.PingMs = ms;
                preset.IsFastest = bestMs > 0 && ms == bestMs;
            }

            if (bestMs > 0)
            {
                var best = results.First(r => r.Ms == bestMs).Preset;
                ToastService.Ok(string.Format(Loc.I["net_test_done"], best.Name, bestMs));
            }
            else
            {
                ToastService.Warn(Loc.I["net_test_fail"]);
            }
        }
        finally
        {
            DnsTesting = false;
        }
    }

    private async Task ApplyDnsPresetAsync(DnsPresetVm preset)
    {
        if (NetworkBusy) return;
        var indices = GetTargetInterfaceIndices();
        if (indices.Count == 0)
        {
            ToastService.Warn(Loc.I["net_no_target"]);
            return;
        }

        NetworkBusy = true;
        try
        {
            var res = await Task.Run(() => preset.Spec.IsDhcp
                ? NetworkService.ApplyDns(indices, null, null)
                : NetworkService.ApplyDns(indices, preset.Spec.Primary, preset.Spec.Secondary));

            if (res.Success)
                ToastService.Ok(string.Format(Loc.I["net_apply_ok"], preset.Name));
            else
                ToastService.Warn(string.Format(Loc.I["net_apply_fail"], res.Detail));
        }
        finally
        {
            NetworkBusy = false;
        }

        await LoadNetworkAsync();
    }

    private async Task ApplyCustomDnsAsync()
    {
        if (NetworkBusy) return;
        if (!NetworkService.IsValidIpv4(CustomDnsPrimary, out string pNorm))
        {
            ToastService.Warn(Loc.I["net_custom_bad_ip"]);
            return;
        }
        string sNorm = "";
        if (!string.IsNullOrWhiteSpace(CustomDnsSecondary) &&
            !NetworkService.IsValidIpv4(CustomDnsSecondary, out sNorm))
        {
            ToastService.Warn(Loc.I["net_custom_bad_ip"]);
            return;
        }

        var indices = GetTargetInterfaceIndices();
        if (indices.Count == 0)
        {
            ToastService.Warn(Loc.I["net_no_target"]);
            return;
        }

        NetworkBusy = true;
        try
        {
            var res = await Task.Run(() => NetworkService.ApplyDns(indices, pNorm, sNorm));
            if (res.Success)
            {
                string label = string.IsNullOrEmpty(sNorm) ? pNorm : $"{pNorm} / {sNorm}";
                ToastService.Ok(string.Format(Loc.I["net_apply_ok"], label));
            }
            else
            {
                ToastService.Warn(string.Format(Loc.I["net_apply_fail"], res.Detail));
            }
        }
        finally
        {
            NetworkBusy = false;
        }

        await LoadNetworkAsync();
    }

    private async Task TestConnectionAsync()
    {
        if (ConnTesting) return;
        ConnTesting = true;
        try
        {
            if (NetworkAdapters.Count == 0)
                await LoadNetworkAsync();

            string? gw = NetworkAdapters.FirstOrDefault(a => !a.IsVpn && !string.IsNullOrEmpty(a.Info.GatewayIp))?.Info.GatewayIp
                         ?? NetworkAdapters.FirstOrDefault(a => !string.IsNullOrEmpty(a.Info.GatewayIp))?.Info.GatewayIp;

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var results = await NetworkService.TestConnectionAsync(gw, cts.Token);

            ConnectionNodes.Clear();
            foreach (var r in results)
                ConnectionNodes.Add(new PingNodeVm(r));

            EvaluateConnectionVerdict(results);
            OnPropertyChanged(nameof(HasConnectionResults));
            OnPropertyChanged(nameof(ConnVerdictText));
            OnPropertyChanged(nameof(ConnVerdictBg));
            OnPropertyChanged(nameof(ConnVerdictFg));
        }
        finally
        {
            ConnTesting = false;
        }
    }

    private void EvaluateConnectionVerdict(IReadOnlyList<PingNodeResult> results)
    {
        var router = results.FirstOrDefault(r => r.LabelKey == "net_node_router");
        var ext = results.Where(r => r.LabelKey != "net_node_router").ToList();
        bool extAllDown = ext.Count > 0 && ext.All(r => !r.Reachable);
        bool extLoss = ext.Any(r => r.LossPercent >= 15);
        bool routerBad = router is not null && (!router.Reachable || router.LossPercent >= 15 || router.JitterMs > 20 || router.AvgMs > 30);

        if (extAllDown)
        {
            _connVerdictKind = "red";
            _connVerdictKey = router is { Reachable: true } ? "net_v_no_inet" : "net_v_no_router";
        }
        else if (routerBad)
        {
            _connVerdictKind = "gold";
            _connVerdictKey = "net_v_router_warn";
        }
        else if (extLoss || ext.Any(r => r.JitterMs > 25))
        {
            _connVerdictKind = "gold";
            _connVerdictKey = "net_v_isp_warn";
        }
        else
        {
            _connVerdictKind = "green";
            _connVerdictKey = "net_v_ok";
        }
    }

    private async Task RunNetworkRepairAsync(string action)
    {
        if (RepairBusy) return;

        if (action is "winsock" or "tcpip")
        {
            string qKey = action == "winsock" ? "net_rep_winsock_q" : "net_rep_tcpip_q";
            if (MessageBox.Show(Loc.I[qKey], Loc.I["net_rep_confirm_title"], MessageBoxButton.YesNo, MessageBoxImage.Question)
                != MessageBoxResult.Yes)
                return;
        }

        RepairBusy = true;
        try
        {
            NetworkActionResult res = await Task.Run(() => action switch
            {
                "flush" => NetworkService.FlushDns(),
                "renew" => NetworkService.RenewIp(),
                "winsock" => NetworkService.ResetWinsock(),
                "tcpip" => NetworkService.ResetTcpIp(),
                _ => new NetworkActionResult(false, "")
            });

            if (res.Success)
            {
                string okKey = action switch
                {
                    "flush" => "net_rep_flush_ok",
                    "renew" => "net_rep_renew_ok",
                    "winsock" => "net_rep_winsock_ok",
                    _ => "net_rep_tcpip_ok"
                };
                ToastService.Ok(Loc.I[okKey]);
                if (action == "renew")
                    await LoadNetworkAsync();
            }
            else
            {
                ToastService.Warn(string.IsNullOrWhiteSpace(res.Detail)
                    ? Loc.I["net_rep_fail"]
                    : string.Format(Loc.I["net_rep_fail_detail"], res.Detail));
            }
        }
        finally
        {
            RepairBusy = false;
        }
    }

    public void RefreshNetworkVisuals()
    {
        var prevIdx = SelectedNetworkTarget?.InterfaceIndex;
        bool prevAll = SelectedNetworkTarget?.IsAllNonVpn ?? true;
        foreach (var a in NetworkAdapters) a.RefreshVisuals();
        if (NetworkAdapters.Count > 0) RebuildNetworkTargets(prevIdx, prevAll);
        foreach (var p in DnsPresets) p.RefreshVisuals();
        foreach (var n in ConnectionNodes) n.RefreshVisuals();
        OnPropertyChanged(nameof(DhcpCardBorder));
        OnPropertyChanged(nameof(DhcpActiveBg));
        OnPropertyChanged(nameof(DhcpActiveFg));
        OnPropertyChanged(nameof(CustomDnsValidBrush));
        OnPropertyChanged(nameof(TestAllDnsText));
        OnPropertyChanged(nameof(CustomDnsToggleText));
        OnPropertyChanged(nameof(TestConnText));
        OnPropertyChanged(nameof(ConnVerdictText));
        OnPropertyChanged(nameof(ConnVerdictBg));
        OnPropertyChanged(nameof(ConnVerdictFg));
    }

    private void RaiseNetworkCommands()
    {
        RefreshNetworkCommand?.RaiseCanExecuteChanged();
        TestAllDnsCommand?.RaiseCanExecuteChanged();
        ApplyDhcpCommand?.RaiseCanExecuteChanged();
        ApplyCustomDnsCommand?.RaiseCanExecuteChanged();
        ClearCustomDnsCommand?.RaiseCanExecuteChanged();
        TestConnectionCommand?.RaiseCanExecuteChanged();
        FlushDnsCommand?.RaiseCanExecuteChanged();
        RenewIpCommand?.RaiseCanExecuteChanged();
        ResetWinsockCommand?.RaiseCanExecuteChanged();
        ResetTcpIpCommand?.RaiseCanExecuteChanged();
    }
}
