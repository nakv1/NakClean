using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using NakClean.Services;

namespace NakClean.ViewModels;

/// <summary>Карточка одного сбоя в разделе «Сбои».</summary>
public sealed class CrashVm
{
    public required string WhenText { get; init; }
    public required string KindText { get; init; }
    public required Brush KindBrush { get; init; }
    public required string Title { get; init; }
    public string CodeText { get; init; } = "";
    public required string Explain { get; init; }
    public string Note { get; init; } = "";
    public required string Advice { get; init; }
    public string DumpText { get; init; } = "";

    public bool HasExplain => Explain.Length > 0;
    public bool HasAdvice => Advice.Length > 0;
    public bool HasCode => CodeText.Length > 0;
    public bool HasNote => Note.Length > 0;
    public bool HasDump => DumpText.Length > 0;

    private FlowDocument? _cardDoc;
    /// <summary>Единый выделяемый документ всей правой части карточки сбоя (заголовок + код + описание + совет + дамп).</summary>
    public FlowDocument CardDoc => _cardDoc ??= BuildCardDoc();

    private FlowDocument BuildCardDoc()
    {
        var doc = new FlowDocument { PagePadding = new Thickness(0) };

        var pTitle = new Paragraph(new Run(Title))
        {
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0)
        };
        pTitle.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
        doc.Blocks.Add(pTitle);

        if (HasCode)
        {
            var pCode = new Paragraph(new Run(CodeText)) { FontSize = 11, Margin = new Thickness(0, 2, 0, 0) };
            pCode.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
            doc.Blocks.Add(pCode);
        }
        if (HasExplain)
        {
            var pExp = new Paragraph(new Run(Explain)) { FontSize = 12.5, Margin = new Thickness(0, 6, 0, 0) };
            pExp.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
            doc.Blocks.Add(pExp);
        }
        if (HasNote)
        {
            var pNote = new Paragraph(new Run(Note)) { FontSize = 12.5, Margin = new Thickness(0, 4, 0, 0) };
            pNote.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
            doc.Blocks.Add(pNote);
        }
        if (HasAdvice)
        {
            var pAdv = new Paragraph(new Run(Advice)) { FontSize = 12.5, Margin = new Thickness(0, 6, 0, 0) };
            pAdv.SetResourceReference(TextElement.ForegroundProperty, "AccentTextBrush");
            doc.Blocks.Add(pAdv);
        }
        if (HasDump)
        {
            var pDump = new Paragraph(new Run(DumpText)) { FontSize = 11, Margin = new Thickness(0, 6, 0, 0) };
            pDump.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
            doc.Blocks.Add(pDump);
        }
        return doc;
    }
}

// ---------- Диагностика: «Сбои» (синие экраны и внезапные выключения) ----------
public sealed partial class MainViewModel
{
    public ObservableCollection<CrashVm> Crashes { get; } = new();
    private List<CrashEvent>? _crashes;
    private bool _crashReading;

    private string _crashSummary = "";
    public string CrashSummary { get => _crashSummary; private set { if (Set(ref _crashSummary, value)) OnPropertyChanged(nameof(CrashHeaderDoc)); } }

    private string _crashRepeat = "";
    public string CrashRepeat { get => _crashRepeat; private set { if (Set(ref _crashRepeat, value)) { OnPropertyChanged(nameof(HasCrashRepeat)); OnPropertyChanged(nameof(CrashHeaderDoc)); } } }
    public bool HasCrashRepeat => _crashRepeat.Length > 0;

    public FlowDocument CrashHeaderDoc
    {
        get
        {
            var doc = new FlowDocument { PagePadding = new Thickness(0) };
            if (!string.IsNullOrEmpty(_crashSummary))
            {
                var p1 = new Paragraph(new Run(_crashSummary)) { FontSize = 12.5, Margin = new Thickness(0) };
                p1.SetResourceReference(TextElement.ForegroundProperty, "MutedBrush");
                doc.Blocks.Add(p1);
            }
            if (HasCrashRepeat)
            {
                var p2 = new Paragraph(new Run(_crashRepeat)) { FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) };
                p2.SetResourceReference(TextElement.ForegroundProperty, "AccentTextBrush");
                doc.Blocks.Add(p2);
            }
            return doc;
        }
    }

    private async Task LoadCrashesAsync()
    {
        _crashReading = true;
        BuildCrashView();
        try { _crashes = await Task.Run(() => CrashService.Read()); }
        catch { _crashes = new(); }
        finally
        {
            _crashReading = false;
            BuildCrashView();
            RebuildDiagTiles();
        }
    }

    /// <summary>Раздел «Сбои» из прочитанного (и при смене языка - без повторного чтения журнала).</summary>
    private void BuildCrashView()
    {
        Crashes.Clear();
        CrashRepeat = "";
        if (_crashReading || _crashes is null) { CrashSummary = Loc.I["cr_reading"]; return; }

        int bsod = _crashes.Count(c => c.Kind == CrashKind.BlueScreen);
        int off = _crashes.Count - bsod;
        CrashSummary = _crashes.Count == 0 ? Loc.I["cr_none"] : string.Format(Loc.I["cr_summary"], bsod, off);

        // одна и та же ошибка несколько раз - главный повод разбираться
        var rep = _crashes.Where(c => c.Kind == CrashKind.BlueScreen).GroupBy(c => c.Code)
                          .Where(g => g.Count() >= 2).OrderByDescending(g => g.Count()).FirstOrDefault();
        if (rep != null) CrashRepeat = string.Format(Loc.I["cr_repeat"], $"0x{rep.Key:X}", rep.Count());

        var culture = CultureInfo.GetCultureInfo(Loc.I.IsEn ? "en-US" : "ru-RU");
        // объяснение и совет - только у самого свежего сбоя каждого вида; повторы - коротко, без одного и того же текста
        var explained = new HashSet<(CrashKind, uint)>();
        foreach (var c in _crashes.Take(60))
        {
            string when = c.When.ToString("d MMMM yyyy, HH:mm", culture);
            bool first = explained.Add((c.Kind, c.Code));
            if (c.Kind == CrashKind.SuddenOff)
            {
                Crashes.Add(new CrashVm
                {
                    WhenText = when, KindText = Loc.I["cr_kind_off"], KindBrush = DgGold,
                    Title = Loc.I["cr_off_title"],
                    Explain = first ? Loc.I["cr_off_text"] : "", Advice = first ? Loc.I["cr_off_adv"] : "",
                });
                continue;
            }

            var (name, cause) = CrashService.Describe(c.Code);
            string causeKey = "cr_c_" + cause.ToString().ToLowerInvariant();
            string hex = $"0x{c.Code:X8}";
            Crashes.Add(new CrashVm
            {
                WhenText = when, KindText = Loc.I["cr_kind_bsod"], KindBrush = DgRed,
                Title = Loc.I[causeKey],
                CodeText = name is null ? hex : $"{hex}  ·  {name}",
                Explain = first ? Loc.I[causeKey + "_t"] : "",
                Note = first && CrashService.NoteKey(c) is { } nk ? Loc.I[nk] : "",
                Advice = first ? string.Format(Loc.I[causeKey + "_a"], hex) : "",
                DumpText = string.IsNullOrEmpty(c.DumpPath) ? "" : string.Format(Loc.I["cr_dump"], c.DumpPath),
            });
        }
    }

    /// <summary>Плитка «Сводки»: сбои за последние 30 дней.</summary>
    private DiagTileVm CrashTile()
    {
        if (_crashes is null) return new DiagTileVm { Glyph = "🛑", Title = Loc.I["dg_crashes"], Target = "crashes", Value = "…" };
        var recent = _crashes.Where(c => c.When >= DateTime.Now.AddDays(-30)).ToList();
        int bsod = recent.Count(c => c.Kind == CrashKind.BlueScreen), off = recent.Count - bsod;
        string last = _crashes.Count > 0
            ? string.Format(Loc.I["dg_cr_last"], _crashes[0].When.ToString("d MMM", CultureInfo.GetCultureInfo(Loc.I.IsEn ? "en-US" : "ru-RU")))
            : "";
        return new DiagTileVm
        {
            Glyph = "🛑", Title = Loc.I["dg_crashes"], Target = "crashes",
            Value = bsod > 0 ? string.Format(Loc.I["dg_cr_bsod"], bsod)
                  : off > 0 ? string.Format(Loc.I["dg_cr_off"], off)
                  : Loc.I["dg_cr_none"],
            ValueBrush = bsod > 0 ? DgRed : off > 0 ? DgGold : DgGreen,
            Note = Loc.I["dg_cr_30"] + last,
        };
    }
}
