using System.Windows.Media;
using NakClean.Services;

namespace NakClean.ViewModels;

public sealed class OptTweakVm : ViewModelBase
{
    public Tweak Tweak { get; }

    public OptTweakVm(Tweak t)
    {
        Tweak = t;
        _applied = t.IsApplied();
        // ничего не предвыбрано: человек сам отмечает нужное (или жмёт профиль)
    }

    public string Name => Loc.I[Tweak.NameKey];
    public string Description => Loc.I[Tweak.DescKey];
    public string Tier => Loc.I[Tweak.TierKey];

    /// <summary>Честная метка реального эффекта (заметный / небольшой / удобство / снижает безопасность).</summary>
    public string EffectText => Loc.I[Tweak.EffectKey];
    /// <summary>Расшифровка метки эффекта (в тултипе).</summary>
    public string EffectTip => Loc.I[Tweak.EffectKey + "_tip"];
    public Brush EffectBrush => Tweak.EffectKey switch
    {
        OptimizationService.EfNotable => Frozen(0x3D, 0xD6, 0x8C),    // зелёный
        OptimizationService.EfSmall => Frozen(0x5B, 0x9B, 0xD5),      // синий
        OptimizationService.EfSpace => Frozen(0x4A, 0xC8, 0xC0),      // бирюзовый
        OptimizationService.EfSecurity => Frozen(0xE0, 0x8A, 0x3A),   // оранжевый - снижает безопасность
        _ => Frozen(0x8C, 0x8C, 0x95),                                // серый - удобство/приватность
    };

    private static Brush Frozen(byte r, byte g, byte b)
    { var br = new SolidColorBrush(Color.FromRgb(r, g, b)); br.Freeze(); return br; }

    /// <summary>Перечитать локализованные строки (при смене языка) - без обращения к WMI/реестру.</summary>
    public void RaiseLocalized()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(Tier));
        OnPropertyChanged(nameof(EffectText));
        OnPropertyChanged(nameof(EffectTip));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(PrivacyStatusText));
    }

    private bool _selected;
    public bool Selected { get => _selected; set => Set(ref _selected, value); }

    private bool _applied;
    public bool IsApplied
    {
        get => _applied;
        set
        {
            if (Set(ref _applied, value))
            {
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(StatusBrush));
                OnPropertyChanged(nameof(PrivacyStatusText));
                OnPropertyChanged(nameof(PrivacyStatusBg));
                OnPropertyChanged(nameof(PrivacyStatusFg));
            }
        }
    }

    public string StatusText => IsApplied ? Loc.I["opt_applied"] : "-";
    public Brush StatusBrush => IsApplied
        ? Frozen(0x3D, 0xD6, 0x8C)
        : Frozen(0x8C, 0x8C, 0x95);

    // Оформление для подвкладки «Приватность»
    public bool IsPrivacyWarn => Tweak.EffectKey is OptimizationService.PrivMaps or OptimizationService.PrivWarn;
    public string PrivacyStatusText => IsPrivacyWarn
        ? Loc.I[IsApplied ? "priv_st_blocked" : "priv_st_allowed"]
        : Loc.I[IsApplied ? "priv_st_off" : "priv_st_on"];

    public Brush PrivacyBadgeBg => IsPrivacyWarn
        ? FrozenA(0x28, 0xDD, 0xB4, 0x4B)
        : FrozenA(0x22, 0x22, 0xB5, 0x73);

    public Brush PrivacyBadgeFg => IsPrivacyWarn
        ? Frozen(0xC9, 0x95, 0x1E)
        : Frozen(0x22, 0xB5, 0x73);

    public Brush PrivacyStatusBg => IsApplied
        ? FrozenA(0x22, 0x22, 0xB5, 0x73)
        : FrozenA(0x1E, 0xDD, 0xB4, 0x4B);

    public Brush PrivacyStatusFg => IsApplied
        ? Frozen(0x22, 0xB5, 0x73)
        : Frozen(0xC9, 0x95, 0x1E);

    private static Brush FrozenA(byte a, byte r, byte g, byte b)
    { var br = new SolidColorBrush(Color.FromArgb(a, r, g, b)); br.Freeze(); return br; }

    public void RefreshStatus() => IsApplied = Tweak.IsApplied();
}
