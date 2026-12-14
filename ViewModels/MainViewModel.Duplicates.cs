using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using NakClean.Services;

namespace NakClean.ViewModels;

public sealed class DupSizeOption(string key, long bytes)
{
    public string Key { get; } = key;
    public long Bytes { get; } = bytes;
    public override string ToString() => Loc.I[Key];
}

public sealed class DupFileVm : ViewModelBase
{
    private readonly Action _onSelectionChanged;

    public DupFileVm(DuplicateFileItem item, Action onSelectionChanged)
    {
        Path = item.Path;
        Name = item.Name;
        Folder = item.Folder;
        Size = item.Size;
        ModifiedText = item.ModifiedUtc.ToLocalTime().ToString("dd.MM.yyyy HH:mm");
        IsOriginal = item.IsOriginal;
        _onSelectionChanged = onSelectionChanged;
    }

    public string Path { get; }
    public string Name { get; }
    public string Folder { get; }
    public long Size { get; }
    public string ModifiedText { get; }
    public bool IsOriginal { get; }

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
}

public sealed class DupGroupVm : ViewModelBase
{
    public DupGroupVm(DuplicateGroup g, Action onSelectionChanged)
    {
        FileSize = g.FileSize;
        Title = g.Files.FirstOrDefault()?.Name ?? "";
        Files = new ObservableCollection<DupFileVm>(g.Files.Select(f => new DupFileVm(f, onSelectionChanged)));
    }

    public long FileSize { get; }
    public string Title { get; }
    public ObservableCollection<DupFileVm> Files { get; }

    public long WastedBytes => FileSize * Math.Max(0, Files.Count - 1);
    public string MetaText => string.Format(Loc.I["dup_grp_meta"], Format.Bytes(FileSize), Files.Count);
    public string WastedText => string.Format(Loc.I["dup_grp_wasted"], Format.Bytes(WastedBytes));

    public void RefreshHeader()
    {
        OnPropertyChanged(nameof(MetaText));
        OnPropertyChanged(nameof(WastedText));
    }
}

public sealed partial class MainViewModel
{
    public ObservableCollection<DupSizeOption> DupMinSizes { get; } = new();
    private DupSizeOption? _selectedDupMinSize;
    public DupSizeOption? SelectedDupMinSize { get => _selectedDupMinSize; set => Set(ref _selectedDupMinSize, value); }

    public ObservableCollection<DupGroupVm> DupGroups { get; } = new();

    private CancellationTokenSource? _dupCts;
    private string _dupCustomFolder = "";
    private bool _dupScanned;

    private bool _dupBusy;
    public bool DupBusy
    {
        get => _dupBusy;
        private set
        {
            if (Set(ref _dupBusy, value))
            {
                OnPropertyChanged(nameof(DupScanBtnText));
                OnPropertyChanged(nameof(ShowDupSummaryBar));
                OnPropertyChanged(nameof(DupEmptyVisible));
                BrowseDupFolderCommand?.RaiseCanExecuteChanged();
                MarkDupExtrasCommand?.RaiseCanExecuteChanged();
                ClearDupSelectionCommand?.RaiseCanExecuteChanged();
                DeleteDupSelectedCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    private double _dupProgressPercent;
    public double DupProgressPercent { get => _dupProgressPercent; private set => Set(ref _dupProgressPercent, value); }

    private bool _dupProgressIndeterminate;
    public bool DupProgressIndeterminate { get => _dupProgressIndeterminate; private set => Set(ref _dupProgressIndeterminate, value); }

    private string _dupProgressText = "";
    public string DupProgressText { get => _dupProgressText; private set => Set(ref _dupProgressText, value); }

    private string _dupStatusLine = Loc.I["dup_intro"];
    public string DupStatusLine { get => _dupStatusLine; private set => Set(ref _dupStatusLine, value); }

    private string _dupWastedBadge = "";
    public string DupWastedBadge { get => _dupWastedBadge; private set => Set(ref _dupWastedBadge, value); }

    private string _dupElapsedText = "";
    public string DupElapsedText { get => _dupElapsedText; private set => Set(ref _dupElapsedText, value); }

    private TimeSpan? _dupLastElapsed;

    public bool HasDupGroups => DupGroups.Count > 0;
    public bool ShowDupSummaryBar => DupBusy || DupGroups.Count > 0;
    public bool DupEmptyVisible => !DupBusy && DupGroups.Count == 0;
    public string DupScanBtnText => Loc.I[DupBusy ? "dup_cancel" : "dup_scan"];

    private int _dupSelectedCount;
    private long _dupSelectedBytes;
    public bool HasDupSelected => _dupSelectedCount > 0;
    public string DupDeleteBtnText => _dupSelectedCount > 0
        ? string.Format(Loc.I["dup_del_n"], Format.Bytes(_dupSelectedBytes))
        : Loc.I["dup_del"];

    public RelayCommand ScanDuplicatesCommand { get; private set; } = null!;
    public RelayCommand BrowseDupFolderCommand { get; private set; } = null!;
    public RelayCommand MarkDupExtrasCommand { get; private set; } = null!;
    public RelayCommand ClearDupSelectionCommand { get; private set; } = null!;
    public RelayCommand DeleteDupSelectedCommand { get; private set; } = null!;

    private void InitDuplicates()
    {
        RebuildDupSizeOptions();
        DupGroups.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasDupGroups));
            OnPropertyChanged(nameof(ShowDupSummaryBar));
            OnPropertyChanged(nameof(DupEmptyVisible));
            MarkDupExtrasCommand?.RaiseCanExecuteChanged();
        };

        ScanDuplicatesCommand = new RelayCommand(() =>
        {
            if (DupBusy) { _dupCts?.Cancel(); return; }
            _ = ScanDuplicatesAsync(customFolder: null);
        });
        BrowseDupFolderCommand = new RelayCommand(BrowseDupFolder, () => !DupBusy);
        MarkDupExtrasCommand = new RelayCommand(MarkDupExtras, () => !DupBusy && DupGroups.Count > 0);
        ClearDupSelectionCommand = new RelayCommand(ClearDupSelection, () => !DupBusy && _dupSelectedCount > 0);
        DeleteDupSelectedCommand = new RelayCommand(() => _ = DeleteDupSelectedAsync(), () => !DupBusy && _dupSelectedCount > 0);
    }

    private void RebuildDupSizeOptions()
    {
        long prev = _selectedDupMinSize?.Bytes ?? (1024L * 1024L);
        DupMinSizes.Clear();
        DupMinSizes.Add(new DupSizeOption("dup_sz_100k", 100L * 1024));
        DupMinSizes.Add(new DupSizeOption("dup_sz_1m", 1024L * 1024));
        DupMinSizes.Add(new DupSizeOption("dup_sz_10m", 10L * 1024 * 1024));
        DupMinSizes.Add(new DupSizeOption("dup_sz_100m", 100L * 1024 * 1024));
        SelectedDupMinSize = DupMinSizes.FirstOrDefault(x => x.Bytes == prev) ?? DupMinSizes[1];
    }

    private void RefreshDuplicatesLocalization()
    {
        RebuildDupSizeOptions();
        foreach (var g in DupGroups) g.RefreshHeader();
        OnPropertyChanged(nameof(DupScanBtnText));
        OnPropertyChanged(nameof(DupDeleteBtnText));
        if (!_dupScanned && !DupBusy) DupStatusLine = Loc.I["dup_intro"];
        else if (_dupScanned && !DupBusy) UpdateDupSummary();
    }

    private void BrowseDupFolder()
    {
        var dlg = new OpenFolderDialog { Title = Loc.I["dup_pick_folder"] };
        if (dlg.ShowDialog() != true) return;
        _dupCustomFolder = dlg.FolderName;
        _ = ScanDuplicatesAsync(customFolder: _dupCustomFolder);
    }

    private async Task ScanDuplicatesAsync(string? customFolder)
    {
        string target = !string.IsNullOrWhiteSpace(customFolder)
            ? customFolder
            : (SelectedDrive?.Path ?? "");
        if (string.IsNullOrWhiteSpace(target) || !Directory.Exists(target))
        {
            DupStatusLine = Loc.I["fs_badpath"];
            return;
        }

        _dupCts?.Dispose();
        _dupCts = new CancellationTokenSource();
        var ct = _dupCts.Token;
        long minBytes = SelectedDupMinSize?.Bytes ?? (1024L * 1024L);

        DupBusy = true;
        _dupScanned = true;
        DupGroups.Clear();
        UpdateDupSelectionStats();
        OnPropertyChanged(nameof(HasDupGroups));
        DupWastedBadge = "";
        DupElapsedText = "";
        _dupLastElapsed = null;
        DupProgressIndeterminate = true;
        DupProgressPercent = 0;
        DupProgressText = string.Format(Loc.I["dup_st_walk"], 0);
        DupStatusLine = string.Format(Loc.I["dup_scanning"], target);

        var progress = new Progress<DupScanProgress>(p =>
        {
            if (p.Total > 0)
            {
                DupProgressIndeterminate = false;
                DupProgressPercent = Math.Clamp(100.0 * p.Done / p.Total, 0, 100);
                DupProgressText = string.Format(Loc.I[p.StageKey], p.Done, p.Total);
            }
            else
            {
                DupProgressIndeterminate = true;
                DupProgressText = string.Format(Loc.I[p.StageKey], p.Done);
            }
        });

        try
        {
            var res = await Task.Run(() => DuplicateFinderService.Scan(target, minBytes, progress, ct), ct);
            foreach (var g in res.Groups)
                DupGroups.Add(new DupGroupVm(g, UpdateDupSelectionStats));

            OnPropertyChanged(nameof(HasDupGroups));
            UpdateDupSelectionStats();
            _dupLastElapsed = res.Elapsed;
            UpdateDupSummary();
        }
        catch (OperationCanceledException)
        {
            DupStatusLine = Loc.I["dup_cancelled"];
            DupWastedBadge = "";
        }
        catch (Exception ex)
        {
            DupStatusLine = string.Format(Loc.I["err"], ex.Message);
            DupWastedBadge = "";
        }
        finally
        {
            DupBusy = false;
            DupProgressText = "";
            OnPropertyChanged(nameof(DupEmptyVisible));
            ReleaseMemory();
        }
    }

    private void MarkDupExtras()
    {
        foreach (var g in DupGroups)
            foreach (var f in g.Files)
                f.Selected = !f.IsOriginal;
        UpdateDupSelectionStats();
    }

    private void ClearDupSelection()
    {
        foreach (var g in DupGroups)
            foreach (var f in g.Files)
                f.Selected = false;
        UpdateDupSelectionStats();
    }

    private void UpdateDupSelectionStats()
    {
        int cnt = 0;
        long bytes = 0;
        foreach (var g in DupGroups)
            foreach (var f in g.Files)
                if (f.Selected) { cnt++; bytes += f.Size; }

        _dupSelectedCount = cnt;
        _dupSelectedBytes = bytes;
        OnPropertyChanged(nameof(HasDupSelected));
        OnPropertyChanged(nameof(DupDeleteBtnText));
        ClearDupSelectionCommand?.RaiseCanExecuteChanged();
        DeleteDupSelectedCommand?.RaiseCanExecuteChanged();
    }

    private void UpdateDupSummary()
    {
        if (DupGroups.Count == 0)
        {
            DupStatusLine = Loc.I["dup_none"];
            DupWastedBadge = "";
            DupElapsedText = "";
            return;
        }

        int extras = DupGroups.Sum(g => Math.Max(0, g.Files.Count - 1));
        long wasted = DupGroups.Sum(g => g.WastedBytes);
        DupStatusLine = string.Format(Loc.I["dup_found"], DupGroups.Count, extras);
        DupWastedBadge = Format.Bytes(wasted);
        DupElapsedText = _dupLastElapsed.HasValue
            ? $"  ·  {_dupLastElapsed.Value.TotalSeconds:0.0} {Loc.I["u_sec"]}"
            : "";
    }

    private async Task DeleteDupSelectedAsync()
    {
        var targets = new List<(DupGroupVm Group, DupFileVm File)>();
        foreach (var g in DupGroups)
            foreach (var f in g.Files)
                if (f.Selected) targets.Add((g, f));

        if (targets.Count == 0) return;

        // Предупреждаем, если в какой-то группе отмечены ВСЕ копии (даже оригинал)
        bool allMarkedInAny = DupGroups.Any(g => g.Files.Count > 0 && g.Files.All(f => f.Selected));
        string msg = string.Format(Loc.I[allMarkedInAny ? "dup_del_q_all" : "dup_del_q"],
            targets.Count, Format.Bytes(targets.Sum(x => x.File.Size)));

        if (MessageBox.Show(msg, "NakClean", MessageBoxButton.YesNo,
                allMarkedInAny ? MessageBoxImage.Warning : MessageBoxImage.Question,
                MessageBoxResult.No) != MessageBoxResult.Yes)
            return;

        IntPtr owner = Application.Current.MainWindow is { } w ? new WindowInteropHelper(w).Handle : IntPtr.Zero;
        DupBusy = true;
        int moved = 0, failed = 0;
        long freed = 0;

        try
        {
            var removed = new List<(DupGroupVm Group, DupFileVm File)>();
            await Task.Run(() =>
            {
                foreach (var item in targets)
                {
                    if (RecycleBin.IsProtected(item.File.Path)) { failed++; continue; }
                    var r = RecycleBin.Move(item.File.Path, owner);
                    if (r == RecycleBin.Result.Moved)
                    {
                        moved++;
                        freed += item.File.Size;
                        removed.Add(item);
                    }
                    else if (r == RecycleBin.Result.Cancelled)
                    {
                        break;
                    }
                    else
                    {
                        failed++;
                    }
                }
            });

            foreach (var (g, f) in removed)
            {
                g.Files.Remove(f);
                g.RefreshHeader();
            }
            for (int i = DupGroups.Count - 1; i >= 0; i--)
                if (DupGroups[i].Files.Count < 2) DupGroups.RemoveAt(i);

            OnPropertyChanged(nameof(HasDupGroups));
            UpdateDupSelectionStats();
            UpdateDupSummary();

            if (moved > 0)
                ToastService.Ok(string.Format(Loc.I["dup_del_toast"], moved, Format.Bytes(freed)));
            if (failed > 0)
                ToastService.Warn(string.Format(Loc.I["dup_del_fail"], failed));
        }
        finally
        {
            DupBusy = false;
            OnPropertyChanged(nameof(DupEmptyVisible));
        }
    }

    internal void RemovePathFromDuplicates(string path)
    {
        if (DupGroups.Count == 0 || string.IsNullOrWhiteSpace(path)) return;
        bool changed = false;
        for (int i = DupGroups.Count - 1; i >= 0; i--)
        {
            var g = DupGroups[i];
            var match = g.Files.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
            if (match is null) continue;
            g.Files.Remove(match);
            changed = true;
            if (g.Files.Count < 2) DupGroups.RemoveAt(i);
            else g.RefreshHeader();
        }
        if (changed)
        {
            OnPropertyChanged(nameof(HasDupGroups));
            UpdateDupSelectionStats();
            UpdateDupSummary();
        }
    }
}
