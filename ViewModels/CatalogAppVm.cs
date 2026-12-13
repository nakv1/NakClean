using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NakClean.Services;

namespace NakClean.ViewModels;

public enum CatalogOpState { None, Queued, Running, Done, Already, Failed }

public sealed class CatalogAppVm : ViewModelBase
{
    private static readonly Dictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Brush Green = Frozen(0x3D, 0xD6, 0x8C);
    private static readonly Brush GreenBg = FrozenA(0x22, 0x3D, 0xD6, 0x8C);
    private static readonly Brush Gold = Frozen(0xDD, 0xB4, 0x4B);
    private static readonly Brush GoldBg = FrozenA(0x22, 0xDD, 0xB4, 0x4B);
    private static readonly Brush Red = Frozen(0xE5, 0x48, 0x4D);
    private static readonly Brush RedBg = FrozenA(0x24, 0xE5, 0x48, 0x4D);
    private static readonly Brush Gray = Frozen(0x9A, 0x9A, 0xA4);
    private static readonly Brush GrayBg = FrozenA(0x1E, 0xFF, 0xFF, 0xFF);
    private static readonly Brush DefaultBorder = FrozenA(0x1E, 0xFF, 0xFF, 0xFF);

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    private static Brush FrozenA(byte a, byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }

    private readonly CatalogApp _app;
    private readonly Action _onSelectionChanged;
    private readonly Func<bool> _isBusy;

    public CatalogAppVm(CatalogApp app, Action onSelectionChanged, Func<bool> isBusy)
    {
        _app = app;
        _onSelectionChanged = onSelectionChanged;
        _isBusy = isBusy;
        Icon = string.IsNullOrEmpty(app.IconKey) ? null : LoadIcon(app.IconKey);
        OpenUrlCommand = new RelayCommand(OpenUrl, () => HasUrl);
        ToggleCommand = new RelayCommand(() => { if (!_isBusy()) Selected = !Selected; });
        ShowErrorCommand = new RelayCommand(ShowError, () => OpState == CatalogOpState.Failed && !string.IsNullOrWhiteSpace(OpDetail));
    }

    public string Id => _app.Id;
    public string IdText => $"ID: {_app.Id}";
    public string Name => _app.Id == "Yandex.Browser" && Loc.I.IsEn ? "Yandex Browser" : _app.Name;
    public string CategoryKey => _app.CategoryKey;
    public string Url => _app.Url;
    public bool HasUrl => !string.IsNullOrWhiteSpace(_app.Url);
    public string Description => Loc.I.IsEn ? _app.DescEn : _app.DescRu;
    public ImageSource? Icon { get; }
    public bool HasIcon => Icon is not null;
    public string FallbackLetter => string.IsNullOrWhiteSpace(Name) ? "?" : Name[..1].ToUpperInvariant();

    public ICommand OpenUrlCommand { get; }
    public ICommand ToggleCommand { get; }
    public ICommand ShowErrorCommand { get; }

    private bool _selected;
    public bool Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value))
            {
                OnPropertyChanged(nameof(CardBorder));
                _onSelectionChanged();
            }
        }
    }

    private bool _isInstalled;
    public bool IsInstalled
    {
        get => _isInstalled;
        set
        {
            if (Set(ref _isInstalled, value))
                OnPropertyChanged(nameof(ShowInstalledBadge));
        }
    }

    private CatalogOpState _opState;
    public CatalogOpState OpState
    {
        get => _opState;
        set
        {
            if (Set(ref _opState, value))
            {
                OnPropertyChanged(nameof(HasOpBadge));
                OnPropertyChanged(nameof(IsFailedBadge));
                OnPropertyChanged(nameof(ShowInstalledBadge));
                OnPropertyChanged(nameof(OpBadgeText));
                OnPropertyChanged(nameof(OpBadgeBrush));
                OnPropertyChanged(nameof(OpBadgeBg));
                OnPropertyChanged(nameof(CardBorder));
            }
        }
    }

    private string _opDetail = "";
    public string OpDetail
    {
        get => _opDetail;
        set => Set(ref _opDetail, value);
    }

    public bool HasOpBadge => OpState != CatalogOpState.None && OpState != CatalogOpState.Failed;
    public bool IsFailedBadge => OpState == CatalogOpState.Failed;
    public bool ShowInstalledBadge => IsInstalled && OpState == CatalogOpState.None;

    public string OpBadgeText => OpState switch
    {
        CatalogOpState.Queued => Loc.I["ins_st_queued"],
        CatalogOpState.Running => Loc.I["ins_st_running"],
        CatalogOpState.Done => Loc.I["ins_st_done"],
        CatalogOpState.Already => Loc.I["ins_st_already"],
        CatalogOpState.Failed => Loc.I["ins_st_failed"],
        _ => "",
    };

    public Brush OpBadgeBrush => OpState switch
    {
        CatalogOpState.Running => Gold,
        CatalogOpState.Done or CatalogOpState.Already => Green,
        CatalogOpState.Failed => Red,
        _ => Gray,
    };

    public Brush OpBadgeBg => OpState switch
    {
        CatalogOpState.Running => GoldBg,
        CatalogOpState.Done or CatalogOpState.Already => GreenBg,
        CatalogOpState.Failed => RedBg,
        _ => GrayBg,
    };

    public Brush CardBorder => OpState switch
    {
        CatalogOpState.Done or CatalogOpState.Already => Green,
        CatalogOpState.Running => Gold,
        CatalogOpState.Failed => Red,
        _ => Selected ? Gold : DefaultBorder,
    };

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        return _app.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || _app.Id.Contains(query, StringComparison.OrdinalIgnoreCase)
            || _app.DescRu.Contains(query, StringComparison.OrdinalIgnoreCase)
            || _app.DescEn.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    public void RaiseLocalized()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(OpBadgeText));
    }

    private void OpenUrl()
    {
        if (string.IsNullOrEmpty(_app.Url)) return;
        try { Process.Start(new ProcessStartInfo(_app.Url) { UseShellExecute = true }); } catch { }
    }

    private void ShowError()
    {
        if (string.IsNullOrWhiteSpace(OpDetail)) return;
        MessageBox.Show(OpDetail, $"NakClean - {Name}", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    internal static ImageSource? LoadIcon(string iconKey)
    {
        if (IconCache.TryGetValue(iconKey, out var cached)) return cached;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri($"pack://application:,,,/NakClean;component/Assets/Apps/{iconKey}.png", UriKind.Absolute);
            bmp.DecodePixelWidth = 64;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            IconCache[iconKey] = bmp;
            return bmp;
        }
        catch
        {
            IconCache[iconKey] = null;
            return null;
        }
    }
}

public sealed class CatalogGroupVm : ViewModelBase
{
    public string CategoryKey { get; }
    public string Title => Loc.I[CategoryKey];
    public List<CatalogAppVm> Items { get; } = new();

    public CatalogGroupVm(string categoryKey) => CategoryKey = categoryKey;

    public void RaiseLocalized() => OnPropertyChanged(nameof(Title));
}

public sealed class CatalogChipVm : ViewModelBase
{
    public string Key { get; }
    public string Title => Loc.I[Key];

    private bool _active;
    public bool Active
    {
        get => _active;
        set => Set(ref _active, value);
    }

    public CatalogChipVm(string key, bool active = false)
    {
        Key = key;
        _active = active;
    }

    public void RaiseLocalized() => OnPropertyChanged(nameof(Title));
}

public sealed class PcAppVm : ViewModelBase
{
    private static readonly Brush Gold = Frozen(0xDD, 0xB4, 0x4B);
    private static readonly Brush DefaultBorder = FrozenA(0x1A, 0xFF, 0xFF, 0xFF);

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    private static Brush FrozenA(byte a, byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }

    private readonly PcWingetApp _app;
    private readonly Action _onChanged;

    public PcAppVm(PcWingetApp app, Action onChanged)
    {
        _app = app;
        _onChanged = onChanged;
        Icon = string.IsNullOrEmpty(app.IconKey) ? null : CatalogAppVm.LoadIcon(app.IconKey);
        ToggleCommand = new RelayCommand(() => Selected = !Selected);
    }

    public string Id => _app.Id;
    public string IdText => $"ID: {_app.Id}";
    public string Name => _app.Name;
    public string Version => _app.Version;
    public bool HasVersion => !string.IsNullOrWhiteSpace(_app.Version);
    public ImageSource? Icon { get; }
    public bool HasIcon => Icon is not null;
    public string FallbackLetter => string.IsNullOrWhiteSpace(Name) ? "?" : Name[..1].ToUpperInvariant();
    public ICommand ToggleCommand { get; }

    private bool _selected;
    public bool Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value))
            {
                OnPropertyChanged(nameof(CardBorder));
                _onChanged();
            }
        }
    }

    public Brush CardBorder => Selected ? Gold : DefaultBorder;

    public bool Matches(string q)
    {
        if (string.IsNullOrWhiteSpace(q)) return true;
        return _app.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
            || _app.Id.Contains(q, StringComparison.OrdinalIgnoreCase);
    }
}
