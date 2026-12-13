using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using NakClean.Services;

namespace NakClean.ViewModels;

public sealed partial class MainViewModel
{
    private static readonly HashSet<string> PrivacyIdSet =
        OptimizationService.BuildPrivacyTweaks().Select(t => t.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public ObservableCollection<OptTweakVm> PrivacyTweaks { get; } = new();
    public ICollectionView PrivacyView { get; private set; } = null!;

    public ObservableCollection<ChangeEntryVm> PrivacyChangeLog { get; } = new();
    public bool HasPrivacyChanges => PrivacyChangeLog.Count > 0;
    private string _privacyChangesNote = "";
    public string PrivacyChangesNote { get => _privacyChangesNote; private set => Set(ref _privacyChangesNote, value); }

    private bool _privacyLoaded;
    private string _privacyFilter = "all"; // "all" | "on" | "off"
    public string PrivacyFilter
    {
        get => _privacyFilter;
        set
        {
            if (Set(ref _privacyFilter, value))
            {
                OnPropertyChanged(nameof(PrivFilterAll));
                OnPropertyChanged(nameof(PrivFilterOn));
                OnPropertyChanged(nameof(PrivFilterOff));
                PrivacyView?.Refresh();
            }
        }
    }

    public bool PrivFilterAll => _privacyFilter == "all";
    public bool PrivFilterOn => _privacyFilter == "on";
    public bool PrivFilterOff => _privacyFilter == "off";

    private string _privacyNote = Loc.I["priv_note"];
    public string PrivacyNote { get => _privacyNote; private set => Set(ref _privacyNote, value); }

    public int PrivacyProtectedCount => PrivacyTweaks.Count(t => t.IsApplied);
    public int PrivacyTotalCount => PrivacyTweaks.Count;
    public int PrivacyUnprotectedCount => Math.Max(0, PrivacyTotalCount - PrivacyProtectedCount);
    public double PrivacyPercent => PrivacyTotalCount == 0 ? 0 : Math.Round(100.0 * PrivacyProtectedCount / PrivacyTotalCount);
    public string PrivacySummaryText => string.Format(Loc.I["priv_summary"], PrivacyProtectedCount, PrivacyTotalCount);
    public string PrivacyPercentText => $"{PrivacyPercent:0}%";
    public string PrivFilterAllText => string.Format(Loc.I["priv_f_all"], PrivacyTotalCount);
    public string PrivFilterOnText => string.Format(Loc.I["priv_f_on"], PrivacyProtectedCount);
    public string PrivFilterOffText => string.Format(Loc.I["priv_f_off"], PrivacyUnprotectedCount);

    public RelayCommand ApplyPrivacyCommand { get; private set; } = null!;
    public RelayCommand RevertPrivacyCommand { get; private set; } = null!;
    public RelayCommand RefreshPrivacyCommand { get; private set; } = null!;
    public RelayCommand SelectPrivacyRecommendedCommand { get; private set; } = null!;
    public RelayCommand ClearPrivacySelectionCommand { get; private set; } = null!;
    public RelayCommand SetPrivacyFilterCommand { get; private set; } = null!;
    public RelayCommand RevertAllPrivacyCommand { get; private set; } = null!;

    private void InitPrivacy()
    {
        PrivacyView = CollectionViewSource.GetDefaultView(PrivacyTweaks);
        PrivacyView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(OptTweakVm.Tier)));
        PrivacyView.Filter = obj =>
        {
            if (obj is not OptTweakVm t) return false;
            return _privacyFilter switch
            {
                "on" => t.IsApplied,
                "off" => !t.IsApplied,
                _ => true,
            };
        };

        ApplyPrivacyCommand = new RelayCommand(async () => await ApplyPrivacyAsync(true), () => !OptBusy);
        RevertPrivacyCommand = new RelayCommand(async () => await ApplyPrivacyAsync(false), () => !OptBusy);
        RefreshPrivacyCommand = new RelayCommand(() =>
        {
            EnsurePrivacyLoaded();
            foreach (var t in PrivacyTweaks) t.RefreshStatus();
            RaisePrivacyStats();
            PrivacyView.Refresh();
        }, () => !OptBusy);
        SelectPrivacyRecommendedCommand = new RelayCommand(SelectPrivacyRecommended);
        ClearPrivacySelectionCommand = new RelayCommand(() =>
        {
            foreach (var t in PrivacyTweaks) t.Selected = false;
        });
        SetPrivacyFilterCommand = new RelayCommand(p => PrivacyFilter = p as string ?? "all");
        RevertAllPrivacyCommand = new RelayCommand(async () => await RevertScopeAsync(privacyOnly: true),
            () => !OptBusy && PrivacyChangeLog.Count > 0);
    }

    public static bool IsPrivacyTweakId(string id) => PrivacyIdSet.Contains(id);

    public void EnsurePrivacyLoaded()
    {
        if (_privacyLoaded) return;
        _privacyLoaded = true;
        PrivacyTweaks.Clear();
        foreach (var tw in OptimizationService.BuildPrivacyTweaks())
            PrivacyTweaks.Add(new OptTweakVm(tw));
        PrivacyView.Refresh();
        RaisePrivacyStats();
    }

    private void SelectPrivacyRecommended()
    {
        EnsurePrivacyLoaded();
        foreach (var t in PrivacyTweaks)
            t.Selected = OptimizationService.PrivacyRecommendedIds.Contains(t.Tweak.Id) && !t.IsApplied;
    }

    private void RaisePrivacyStats()
    {
        OnPropertyChanged(nameof(PrivacyProtectedCount));
        OnPropertyChanged(nameof(PrivacyTotalCount));
        OnPropertyChanged(nameof(PrivacyUnprotectedCount));
        OnPropertyChanged(nameof(PrivacyPercent));
        OnPropertyChanged(nameof(PrivacySummaryText));
        OnPropertyChanged(nameof(PrivacyPercentText));
        OnPropertyChanged(nameof(PrivFilterAllText));
        OnPropertyChanged(nameof(PrivFilterOnText));
        OnPropertyChanged(nameof(PrivFilterOffText));
    }

    private void RefreshPrivacyLocalization()
    {
        foreach (var t in PrivacyTweaks) t.RaiseLocalized();
        PrivacyView?.Refresh();
        PrivacyNote = Loc.I["priv_note"];
        RaisePrivacyStats();
    }

    private async Task ApplyPrivacyAsync(bool apply)
    {
        EnsurePrivacyLoaded();
        var sel = PrivacyTweaks.Where(t => t.Selected).ToList();
        if (sel.Count == 0) { PrivacyNote = Loc.I["opt_none"]; return; }

        if (apply && sel.Any(t => t.IsPrivacyWarn))
        {
            if (MessageBox.Show(Loc.I["priv_warn_q"], Loc.I["opt_title"],
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
        }

        OptBusy = true;
        try
        {
            string restoreNote = "";
            if (apply && CreateRestore)
            {
                PrivacyNote = Loc.I["opt_rp_creating"];
                var (rp, last) = await Task.Run(() => OptimizationService.CreateRestorePoint(Loc.I["opt_rp_name"]));
                string when = last?.ToString("g", System.Globalization.CultureInfo.GetCultureInfo(Loc.I.IsEn ? "en-US" : "ru-RU")) ?? "";
                restoreNote = rp switch
                {
                    RestorePointResult.Created => Loc.I["opt_rp_ok"],
                    RestorePointResult.RecentExists => string.Format(Loc.I["opt_rp_recent"], when),
                    _ => Loc.I["opt_rp_fail"],
                };

                if (rp == RestorePointResult.Failed &&
                    MessageBox.Show(Loc.I["opt_rp_fail_q"], Loc.I["opt_title"],
                        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                {
                    PrivacyNote = Loc.I["opt_rp_fail_cancel"];
                    return;
                }
            }

            PrivacyNote = Loc.I[apply ? "opt_applying" : "opt_reverting"];
            int done = 0, skipped = 0;
            foreach (var t in sel)
            {
                var tw = t.Tweak;
                if (apply)
                {
                    bool ok = await Task.Run(() =>
                    {
                        string? snap = ChangeLogService.Get(tw.Id) is null ? tw.Snapshot() : null;
                        if (!tw.Apply()) return false;
                        ChangeLogService.Add(tw.Id, tw.NameKey, snap);
                        return true;
                    });
                    if (ok) { done++; t.Selected = false; }
                }
                else
                {
                    var r = await Task.Run(() => OptimizationService.RevertOne(tw));
                    if (r == RevertResult.Reverted) { done++; t.Selected = false; }
                    else if (r == RevertResult.NotApplied) skipped++;
                }
                t.RefreshStatus();
            }

            ReloadChangeLog();
            RaisePrivacyStats();
            PrivacyView.Refresh();

            PrivacyNote = (apply
                              ? string.Format(Loc.I["opt_applied_n"], done, sel.Count)
                              : string.Format(Loc.I["opt_reverted_n"], done, sel.Count - skipped)
                                + (skipped > 0 ? string.Format(Loc.I["opt_skipped"], skipped) : ""))
                          + restoreNote + Loc.I["opt_after"];
        }
        catch (Exception ex) { PrivacyNote = string.Format(Loc.I["err"], ex.Message); }
        finally { OptBusy = false; }
    }
}
