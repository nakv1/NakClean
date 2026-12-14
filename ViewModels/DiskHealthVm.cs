using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using NakClean.Models;
using NakClean.Services;

namespace NakClean.ViewModels;

public sealed class DiskHealthVm : ViewModelBase
{
    private static readonly Brush Green = Frozen(0x3D, 0xD6, 0x8C);
    private static readonly Brush Gold = Frozen(0xDD, 0xB4, 0x4B);
    private static readonly Brush Red = Frozen(0xE5, 0x48, 0x4D);
    private static readonly Brush Gray = Frozen(0x8C, 0x8C, 0x95);

    private static Brush Frozen(byte r, byte g, byte b, byte a = 0xFF)
    {
        var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }

    private readonly DiskHealth _d;
    private readonly string? _benchDrive;
    private CancellationTokenSource? _benchCts;
    private DiskBenchResult? _benchRes;

    public DiskHealthVm(DiskHealth d)
    {
        _d = d;
        _benchDrive = DiskBenchmarkService.PickWritableDrive(d.Letters);
        Features = d.Features
            .Select(f => new DiskFeatureVm(f.Name == "cache" ? Loc.I["dh_cache"] : f.Name, f.On))
            .ToList();
        Issues = d.Issues
            .Select(i => new DiskIssueVm(string.Format(Loc.I[i.Key], i.Arg), i.Severe ? Red : Gold))
            .ToList();
        Attributes = d.Attributes.Select(a => new SmartAttrVm(a, _d.Attributes)).ToList();
        Metrics = BuildMetrics();
        ToggleSerialCommand = new RelayCommand(() => SerialShown = !SerialShown);
        ToggleAttrsCommand = new RelayCommand(() => AttrsExpanded = !AttrsExpanded);
        RunBenchCommand = new RelayCommand(() => _ = RunBenchAsync(), () => CanBenchmark && !BenchBusy);
        CancelBenchCommand = new RelayCommand(() => _benchCts?.Cancel(), () => BenchBusy);
    }

    public string Name => _d.Name;
    public string TypeBadge =>
        _d.MediaType == "-" ? _d.BusType
        : _d.BusType == "-" ? _d.MediaType
        : $"{_d.MediaType} · {_d.BusType}";

    public string SizeText => Format.Capacity(_d.SizeBytes);

    public string StateText
    {
        get
        {
            string prefix = _d.State switch
            {
                HealthState.Healthy => "✓ ",
                HealthState.Warning => "! ",
                HealthState.Unhealthy => "✕ ",
                _ => "",
            };
            string s = _d.State switch
            {
                HealthState.Healthy => Loc.I["st_healthy"],
                HealthState.Warning => Loc.I["st_warning"],
                HealthState.Unhealthy => Loc.I["st_unhealthy"],
                _ => Loc.I["st_unknown"],
            };
            return _d.LifePercent is int life
                ? $"{prefix}{s} · {string.Format(Loc.I["dh_life_badge"], life)}"
                : $"{prefix}{s}";
        }
    }

    public Brush StateBrush => _d.State switch
    {
        HealthState.Healthy => Green,
        HealthState.Warning => Gold,
        HealthState.Unhealthy => Red,
        _ => Gray,
    };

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

    public Brush StateBg => MakePillBrush(_d.State switch
    {
        HealthState.Healthy => "green",
        HealthState.Warning => "gold",
        HealthState.Unhealthy => "red",
        _ => "muted"
    }, role: 0);

    public Brush StateBorder => MakePillBrush(_d.State switch
    {
        HealthState.Healthy => "green",
        HealthState.Warning => "gold",
        HealthState.Unhealthy => "red",
        _ => "muted"
    }, role: 1);

    public Brush StateFg => MakePillBrush(_d.State switch
    {
        HealthState.Healthy => "green",
        HealthState.Warning => "gold",
        HealthState.Unhealthy => "red",
        _ => "muted"
    }, role: 2);

    // role: 0 = мягкий фон, 1 = тонкая рамка, 2 = читаемый текст
    private static Brush MakePillBrush(string kind, int role)
    {
        bool light = IsLightTheme();
        return (kind, role, light) switch
        {
            ("green", 0, false) => Frozen(0x3D, 0xD6, 0x8C, 0x24),
            ("green", 1, false) => Frozen(0x3D, 0xD6, 0x8C, 0x66),
            ("green", 2, false) => Frozen(0x6E, 0xE7, 0xA8),
            ("green", 0, true) => Frozen(0x10, 0x96, 0x55, 0x20),
            ("green", 1, true) => Frozen(0x10, 0x96, 0x55, 0x55),
            ("green", 2, true) => Frozen(0x10, 0x7D, 0x46),

            ("gold", 0, false) => Frozen(0xF0, 0xBE, 0x46, 0x28),
            ("gold", 1, false) => Frozen(0xF0, 0xBE, 0x46, 0x66),
            ("gold", 2, false) => Frozen(0xF5, 0xCD, 0x69),
            ("gold", 0, true) => Frozen(0xB4, 0x7D, 0x0A, 0x22),
            ("gold", 1, true) => Frozen(0xB4, 0x7D, 0x0A, 0x55),
            ("gold", 2, true) => Frozen(0x91, 0x5F, 0x05),

            ("red", 0, false) => Frozen(0xE5, 0x48, 0x4D, 0x26),
            ("red", 1, false) => Frozen(0xE5, 0x48, 0x4D, 0x66),
            ("red", 2, false) => Frozen(0xFF, 0x85, 0x89),
            ("red", 0, true) => Frozen(0xD9, 0x38, 0x3E, 0x1E),
            ("red", 1, true) => Frozen(0xD9, 0x38, 0x3E, 0x55),
            ("red", 2, true) => Frozen(0xB8, 0x23, 0x28),

            (_, 0, false) => Frozen(0xA0, 0xA5, 0xAF, 0x24),
            (_, 1, false) => Frozen(0xA0, 0xA5, 0xAF, 0x55),
            (_, 2, false) => Frozen(0xB9, 0xBE, 0xC8),
            (_, 0, true) => Frozen(0x5A, 0x5F, 0x69, 0x18),
            (_, 1, true) => Frozen(0x5A, 0x5F, 0x69, 0x44),
            _ => Frozen(0x55, 0x5A, 0x64),
        };
    }

    // если доступ к счётчику надёжности есть, но конкретный показатель пуст -
    // значит сам диск/драйвер его не сообщает (а не дело в правах)
    private string Na => _d.ReliabilityUnavailable ? "-" : Loc.I["dh_na"];

    public string TempText => _d.TemperatureC.HasValue ? $"{_d.TemperatureC} °C" : Na;

    /// <summary>До 50° - норма, до 60° - тепло, выше - перегрев.</summary>
    public Brush TempBrush => _d.TemperatureC switch
    {
        null => Gray,
        < 50 => Green,
        < 60 => Gold,
        _ => Red,
    };

    public string PowerOnText
    {
        get
        {
            if (!_d.PowerOnHours.HasValue) return Na;
            long h = _d.PowerOnHours.Value;
            double days = h / 24.0;
            return days >= 365
                ? $"{h:N0} {Loc.I["u_h"]} (~{days / 365:0.0} {Loc.I["u_years"]})"
                : $"{h:N0} {Loc.I["u_h"]} (~{days:0} {Loc.I["u_days"]})";
        }
    }

    public string WearText => _d.WearPercent.HasValue ? $"{_d.WearPercent}%" : Na;

    /// <summary>
    /// Вердикт по остатку ресурса SSD (отдельно от надёжности):
    /// 90+ как новый, 70+ норма, 40+ заметный износ, 11+ сильный износ, 10 и меньше - пора менять.
    /// </summary>
    public string WearVerdict => _d.LifePercent switch
    {
        null => "",
        >= 90 => Loc.I["dh_wv_new"],
        >= 70 => Loc.I["dh_wv_ok"],
        >= 40 => Loc.I["dh_wv_noticeable"],
        > 10 => Loc.I["dh_wv_heavy"],
        _ => Loc.I["dh_wv_replace"],
    };

    public bool HasWearVerdict => _d.LifePercent.HasValue;

    public Brush WearBrush => _d.LifePercent switch
    {
        null => Gray, // не используется: без вердикта XAML оставляет обычный цвет текста
        >= 70 => Green,
        > 10 => Gold,
        _ => Red,
    };

    public string ErrorsText =>
        _d.ReadErrors.HasValue || _d.WriteErrors.HasValue
            ? $"{Loc.I["dh_read"]} {_d.ReadErrors ?? 0} / {Loc.I["dh_write"]} {_d.WriteErrors ?? 0}"
            : Na;

    public bool ReliabilityUnavailable => _d.ReliabilityUnavailable;

    // ---------- паспорт ----------
    /// <summary>«Прошивка 3B4QFXO7 · C: D: · PCIe 4.0 x4 · 7200 об/мин».</summary>
    public string PassportText
    {
        get
        {
            var parts = new List<string>();
            if (_d.Firmware is { } fw) parts.Add($"{Loc.I["dh_fw"]} {fw}");
            if (_d.Letters.Length > 0) parts.Add(_d.Letters);
            if (_d.Interface is { } i) parts.Add(i);
            if (_d.Rpm is int rpm) parts.Add(string.Format(Loc.I["dh_rpm"], rpm.ToString("N0")));
            return string.Join("  ·  ", parts);
        }
    }

    public bool HasSerial => _d.Serial is not null;

    private bool _serialShown;
    public bool SerialShown
    {
        get => _serialShown;
        private set { if (Set(ref _serialShown, value)) OnPropertyChanged(nameof(SerialText)); }
    }

    public string SerialText => "S/N " + (SerialShown ? _d.Serial : "••••••••");
    public ICommand ToggleSerialCommand { get; }

    // ---------- второй ряд метрик ----------
    public string WrittenText => _d.BytesWritten is long w ? Format.Capacity(w) : Na;
    public string ReadText => _d.BytesRead is long r ? Format.Capacity(r) : Na;
    public string CyclesText => _d.PowerCycles is long c ? c.ToString("N0") : Na;
    public string UnsafeText => _d.UnsafeShutdowns is long u ? u.ToString("N0") : Na;

    /// <summary>Второй ряд показываем, только если SMART прочитан (иначе там одни прочерки).</summary>
    public bool HasExtra => _d.Attributes.Count > 0;

    // ---------- показатели одной сеткой: только те, что диск реально сообщил ----------
    public List<DiskMetricVm> Metrics { get; }

    private List<DiskMetricVm> BuildMetrics()
    {
        var list = new List<DiskMetricVm>();
        if (_d.TemperatureC.HasValue) list.Add(new(Loc.I["dh_temp"], TempText, TempBrush));
        if (_d.PowerOnHours.HasValue) list.Add(new(Loc.I["dh_hours"], PowerOnText, null));
        if (_d.WearPercent.HasValue)
            list.Add(new(Loc.I["dh_wear"], WearText, HasWearVerdict ? WearBrush : null,
                HasWearVerdict ? WearVerdict : "", WearBrush));
        if (_d.ReadErrors.HasValue || _d.WriteErrors.HasValue) list.Add(new(Loc.I["dh_errors"], ErrorsText, null));
        if (_d.BytesWritten.HasValue) list.Add(new(Loc.I["dh_written"], WrittenText, null));
        if (_d.BytesRead.HasValue) list.Add(new(Loc.I["dh_readtot"], ReadText, null));
        if (_d.PowerCycles.HasValue) list.Add(new(Loc.I["dh_cycles"], CyclesText, null));
        if (_d.UnsafeShutdowns.HasValue) list.Add(new(Loc.I["dh_unsafe"], UnsafeText, null));
        return list;
    }

    // ---------- функции, проблемы, атрибуты ----------
    public List<DiskFeatureVm> Features { get; }
    public bool HasFeatures => Features.Count > 0;

    public List<DiskIssueVm> Issues { get; }
    public bool HasIssues => Issues.Count > 0;

    private FlowDocument? _issuesDoc;
    public FlowDocument IssuesDoc
    {
        get
        {
            if (_issuesDoc != null) return _issuesDoc;
            var doc = new FlowDocument { PagePadding = new Thickness(0) };
            for (int i = 0; i < Issues.Count; i++)
            {
                var p = new Paragraph(new Run("⚠ " + Issues[i].Text))
                {
                    FontSize = 12,
                    Foreground = Issues[i].Brush,
                    Margin = new Thickness(0, i == 0 ? 0 : 4, 0, 0)
                };
                doc.Blocks.Add(p);
            }
            return _issuesDoc = doc;
        }
    }

    // ---------- Честный тест скорости диска ----------
    public bool CanBenchmark => _benchDrive is not null;

    private bool _benchBusy;
    public bool BenchBusy
    {
        get => _benchBusy;
        private set
        {
            if (Set(ref _benchBusy, value))
            {
                OnPropertyChanged(nameof(BenchNotBusy));
                OnPropertyChanged(nameof(ShowBenchPanel));
                RunBenchCommand.RaiseCanExecuteChanged();
                CancelBenchCommand.RaiseCanExecuteChanged();
            }
        }
    }
    public bool BenchNotBusy => !BenchBusy;

    private double _benchPercent;
    public double BenchPercent { get => _benchPercent; private set => Set(ref _benchPercent, value); }

    private string _benchStatus = "";
    public string BenchStatus { get => _benchStatus; private set => Set(ref _benchStatus, value); }

    private string _benchError = "";
    public string BenchError
    {
        get => _benchError;
        private set { if (Set(ref _benchError, value)) { OnPropertyChanged(nameof(HasBenchError)); OnPropertyChanged(nameof(ShowBenchPanel)); } }
    }
    public bool HasBenchError => !string.IsNullOrEmpty(_benchError);

    public bool HasBenchResult => _benchRes is not null && !BenchBusy;
    public bool ShowBenchPanel => BenchBusy || _benchRes is not null || HasBenchError;

    public string BenchTitle => _benchRes is null ? "" : string.Format(Loc.I["db_res_title"], _benchRes.DriveLetter, _benchRes.FileSizeMb);
    public string BenchVerdict => _benchRes is null ? "" : Loc.I[_benchRes.VerdictKey];
    public Brush BenchVerdictBg => MakePillBrush(_benchRes?.VerdictKind ?? "muted", 0);
    public Brush BenchVerdictFg => MakePillBrush(_benchRes?.VerdictKind ?? "muted", 2);

    public string SeqReadNum => _benchRes is null ? "" : FormatSpeed(_benchRes.SeqReadMbS);
    public string SeqWriteNum => _benchRes is null ? "" : FormatSpeed(_benchRes.SeqWriteMbS);
    public string Rnd4kReadNum => _benchRes is null ? "" : FormatSpeed(_benchRes.Rnd4kReadMbS);
    public string Rnd4kWriteNum => _benchRes is null ? "" : FormatSpeed(_benchRes.Rnd4kWriteMbS);

    // Полоски прогресса относительно ожидаемого максимума для данного типа шины
    private double SeqCap => _d.BusType.Contains("NVMe", StringComparison.OrdinalIgnoreCase) ? 3500.0
        : _d.MediaType.Equals("HDD", StringComparison.OrdinalIgnoreCase) ? 200.0 : 560.0;
    private double RndCap => _d.BusType.Contains("NVMe", StringComparison.OrdinalIgnoreCase) ? 90.0
        : _d.MediaType.Equals("HDD", StringComparison.OrdinalIgnoreCase) ? 2.5 : 45.0;

    public double SeqReadPct => _benchRes is null ? 0 : Math.Clamp(100.0 * _benchRes.SeqReadMbS / SeqCap, 6, 100);
    public double SeqWritePct => _benchRes is null ? 0 : Math.Clamp(100.0 * _benchRes.SeqWriteMbS / SeqCap, 6, 100);
    public double Rnd4kReadPct => _benchRes is null ? 0 : Math.Clamp(100.0 * _benchRes.Rnd4kReadMbS / RndCap, 6, 100);
    public double Rnd4kWritePct => _benchRes is null ? 0 : Math.Clamp(100.0 * _benchRes.Rnd4kWriteMbS / RndCap, 6, 100);

    public RelayCommand RunBenchCommand { get; }
    public RelayCommand CancelBenchCommand { get; }

    private async Task RunBenchAsync()
    {
        if (BenchBusy || _benchDrive is null) return;
        _benchCts?.Dispose();
        _benchCts = new CancellationTokenSource();
        var ct = _benchCts.Token;

        BenchError = "";
        BenchPercent = 0;
        BenchStatus = Loc.I["db_st_seqw"];
        BenchBusy = true;

        var prog = new Progress<DiskBenchProgress>(p =>
        {
            BenchPercent = p.Percent;
            BenchStatus = Loc.I[p.StageKey];
        });

        try
        {
            var res = await Task.Run(() => DiskBenchmarkService.Run(_benchDrive, _d.MediaType, _d.BusType, prog, ct), ct);
            _benchRes = res;
            RaiseBenchProps();
            ToastService.Ok(string.Format(Loc.I["db_toast_done"], _benchDrive, SeqReadNum, SeqWriteNum));
        }
        catch (OperationCanceledException)
        {
            BenchStatus = "";
            ToastService.Info(Loc.I["db_cancelled"]);
        }
        catch (Exception ex)
        {
            BenchError = ex.Message;
            ToastService.Warn(ex.Message);
        }
        finally
        {
            BenchBusy = false;
            OnPropertyChanged(nameof(HasBenchResult));
            OnPropertyChanged(nameof(ShowBenchPanel));
        }
    }

    private void RaiseBenchProps()
    {
        OnPropertyChanged(nameof(HasBenchResult));
        OnPropertyChanged(nameof(ShowBenchPanel));
        OnPropertyChanged(nameof(BenchTitle));
        OnPropertyChanged(nameof(BenchVerdict));
        OnPropertyChanged(nameof(BenchVerdictBg));
        OnPropertyChanged(nameof(BenchVerdictFg));
        OnPropertyChanged(nameof(SeqReadNum));
        OnPropertyChanged(nameof(SeqWriteNum));
        OnPropertyChanged(nameof(Rnd4kReadNum));
        OnPropertyChanged(nameof(Rnd4kWriteNum));
        OnPropertyChanged(nameof(SeqReadPct));
        OnPropertyChanged(nameof(SeqWritePct));
        OnPropertyChanged(nameof(Rnd4kReadPct));
        OnPropertyChanged(nameof(Rnd4kWritePct));
    }

    public void RefreshVisuals()
    {
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(StateBg));
        OnPropertyChanged(nameof(StateBorder));
        OnPropertyChanged(nameof(StateFg));
        RaiseBenchProps();
    }

    private static string FormatSpeed(double mbS) => mbS >= 100
        ? $"{Math.Round(mbS):N0}"
        : (mbS >= 10 ? $"{mbS:0.0}" : $"{mbS:0.00}");

    public List<SmartAttrVm> Attributes { get; }
    public bool HasAttributes => Attributes.Count > 0;
    public bool ShowThresholds => !_d.IsNvme;
    public string AttrsHeader => string.Format(Loc.I["dh_attrs"], Attributes.Count);

    private bool _attrsExpanded;
    public bool AttrsExpanded
    {
        get => _attrsExpanded;
        private set { if (Set(ref _attrsExpanded, value)) OnPropertyChanged(nameof(AttrsChevron)); }
    }
    public string AttrsChevron => AttrsExpanded ? "▾" : "▸";
    public ICommand ToggleAttrsCommand { get; }

    internal static Brush DotGreen => Green;
    internal static Brush DotGold => Gold;
    internal static Brush DotRed => Red;
}

/// <summary>Плашка функции диска (TRIM, NCQ...): включена - подсвечена, нет - приглушена.</summary>
public sealed record DiskFeatureVm(string Name, bool On)
{
    public double Opacity => On ? 1.0 : 0.4;
}

public sealed record DiskIssueVm(string Text, Brush Brush);

/// <summary>Показатель диска: подпись, значение (своим цветом, если есть) и вердикт под ним.</summary>
public sealed record DiskMetricVm(string Label, string Value, Brush? ValueBrush, string Note = "", Brush? NoteBrush = null)
{
    public bool HasNote => Note.Length > 0;
}

/// <summary>Строка таблицы атрибутов SMART.</summary>
public sealed class SmartAttrVm
{
    private readonly SmartAttr _a;
    private readonly IReadOnlyList<SmartAttr> _all;
    public SmartAttrVm(SmartAttr a, IReadOnlyList<SmartAttr> all) { _a = a; _all = all; }

    public string IdText => _a.Id.ToString("X2");
    public string Name => SmartNames.Name(_a.Id, _a.IsNvme);
    public string CurText => _a.Cur?.ToString() ?? "";
    public string WorstText => _a.Worst?.ToString() ?? "";
    public string ThreshText => _a.Thresh?.ToString() ?? "";

    public string RawText
    {
        get
        {
            long low = _a.Raw & 0xFFFFFFFF;
            if (_a.IsNvme)
                return _a.Id switch
                {
                    0x02 => _a.Raw > 0 ? $"{_a.Raw - 273} °C" : "-",
                    0x03 or 0x04 or 0x05 => $"{_a.Raw}%",
                    0x06 or 0x07 => $"{_a.Raw:N0}  ({Format.Capacity(_a.Raw * 512_000)})",
                    0x0A => $"{_a.Raw:N0} {Loc.I["u_min"]}",
                    0x0C => $"{_a.Raw:N0} {Loc.I["u_h"]}",
                    _ => _a.Raw.ToString("N0"),
                };
            return _a.Id switch
            {
                194 or 190 => _a.RawBytes.Length > 0 && _a.RawBytes[0] is > 0 and < 110 ? $"{_a.RawBytes[0]} °C" : low.ToString("N0"),
                9 => $"{low:N0} {Loc.I["u_h"]}",
                _ => _a.Raw.ToString("N0"),
            };
        }
    }

    /// <summary>Цвет точки - по тем же правилам, что и общая оценка диска.</summary>
    public Brush DotBrush
    {
        get
        {
            if (_a.IsNvme)
            {
                var thr = _all.FirstOrDefault(x => x.Id == 0x04)?.Raw ?? 0;
                return _a.Id switch
                {
                    0x01 when _a.Raw > 0 => DiskHealthVm.DotRed,
                    0x03 when thr > 0 && _a.Raw < thr => DiskHealthVm.DotRed,
                    0x05 when _a.Raw >= 90 => DiskHealthVm.DotGold,
                    0x0E when _a.Raw > 0 => DiskHealthVm.DotGold,
                    _ => DiskHealthVm.DotGreen,
                };
            }
            if (_a.Thresh is > 0 && _a.Cur is > 0 && _a.Cur <= _a.Thresh) return DiskHealthVm.DotRed;
            if (_a.Id is 5 or 197 or 198 && (_a.Raw & 0xFFFFFFFF) > 0) return DiskHealthVm.DotGold;
            return DiskHealthVm.DotGreen;
        }
    }
}
