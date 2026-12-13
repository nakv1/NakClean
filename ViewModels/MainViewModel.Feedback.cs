using System.Diagnostics;
using System.IO;
using System.Windows;
using NakClean.Services;

namespace NakClean.ViewModels;

public partial class MainViewModel
{
    private bool _showFeedback;
    public bool ShowFeedback { get => _showFeedback; set => Set(ref _showFeedback, value); }

    private bool _feedbackIsBug = true;
    public bool FeedbackIsBug
    {
        get => _feedbackIsBug;
        set
        {
            if (Set(ref _feedbackIsBug, value))
            {
                OnPropertyChanged(nameof(FeedbackIsIdea));
                OnPropertyChanged(nameof(FeedbackPlaceholder));
                OnPropertyChanged(nameof(FeedbackStep1Desc));
                OnPropertyChanged(nameof(FeedbackStep2Desc));
                OnPropertyChanged(nameof(FeedbackGithubBtnText));
            }
        }
    }

    public bool FeedbackIsIdea => !_feedbackIsBug;

    private string _feedbackNote = "";
    public string FeedbackNote
    {
        get => _feedbackNote;
        set
        {
            if (Set(ref _feedbackNote, value))
                OnPropertyChanged(nameof(FeedbackNoteEmpty));
        }
    }

    public bool FeedbackNoteEmpty => string.IsNullOrEmpty(_feedbackNote);

    public string FeedbackPlaceholder => Loc.I[_feedbackIsBug ? "fb_ph_bug" : "fb_ph_idea"];
    public string FeedbackStep1Desc => Loc.I[_feedbackIsBug ? "fb_s1_bug" : "fb_s1_idea"];
    public string FeedbackStep2Desc => Loc.I[_feedbackIsBug ? "fb_s2_bug" : "fb_s2_idea"];
    public string FeedbackGithubBtnText => Loc.I[_feedbackIsBug ? "fb_gh_bug" : "fb_gh_idea"];
    public string FeedbackBotHandle => FeedbackService.TelegramBotHandle;
    public string FeedbackFooter => $"NakClean {AppVersionShort}  ·  {FeedbackService.TelegramBotHandle}";

    private bool _feedbackReportBusy;
    public bool FeedbackReportBusy
    {
        get => _feedbackReportBusy;
        private set
        {
            if (Set(ref _feedbackReportBusy, value))
                CreateFeedbackReportCommand?.RaiseCanExecuteChanged();
        }
    }

    private string _feedbackReportPath = "";
    public string FeedbackReportPath
    {
        get => _feedbackReportPath;
        private set
        {
            if (Set(ref _feedbackReportPath, value))
                OnPropertyChanged(nameof(HasFeedbackReport));
        }
    }

    public bool HasFeedbackReport => !string.IsNullOrEmpty(_feedbackReportPath);

    private string _feedbackReportStatus = "";
    public string FeedbackReportStatus { get => _feedbackReportStatus; private set => Set(ref _feedbackReportStatus, value); }

    private string _feedbackReportError = "";
    public string FeedbackReportError
    {
        get => _feedbackReportError;
        private set
        {
            if (Set(ref _feedbackReportError, value))
                OnPropertyChanged(nameof(HasFeedbackReportError));
        }
    }

    public bool HasFeedbackReportError => !string.IsNullOrEmpty(_feedbackReportError);

    public RelayCommand OpenFeedbackCommand { get; private set; } = null!;
    public RelayCommand CloseFeedbackCommand { get; private set; } = null!;
    public RelayCommand SetFeedbackBugCommand { get; private set; } = null!;
    public RelayCommand SetFeedbackIdeaCommand { get; private set; } = null!;
    public RelayCommand CreateFeedbackReportCommand { get; private set; } = null!;
    public RelayCommand RevealFeedbackReportCommand { get; private set; } = null!;
    public RelayCommand OpenFeedbackTelegramCommand { get; private set; } = null!;
    public RelayCommand CopyFeedbackBotCommand { get; private set; } = null!;
    public RelayCommand OpenFeedbackGithubCommand { get; private set; } = null!;

    private void InitFeedback()
    {
        OpenFeedbackCommand = new RelayCommand(() =>
        {
            FeedbackReportError = "";
            ShowFeedback = true;
        });
        CloseFeedbackCommand = new RelayCommand(() => ShowFeedback = false);
        SetFeedbackBugCommand = new RelayCommand(() => FeedbackIsBug = true);
        SetFeedbackIdeaCommand = new RelayCommand(() => FeedbackIsBug = false);
        CreateFeedbackReportCommand = new RelayCommand(() => _ = CreateFeedbackReportAsync(), () => !FeedbackReportBusy);
        RevealFeedbackReportCommand = new RelayCommand(RevealFeedbackReport, () => HasFeedbackReport);
        OpenFeedbackTelegramCommand = new RelayCommand(OpenFeedbackTelegram);
        CopyFeedbackBotCommand = new RelayCommand(CopyFeedbackBot);
        OpenFeedbackGithubCommand = new RelayCommand(OpenFeedbackGithub);
    }

    private void RefreshFeedbackLocalization()
    {
        OnPropertyChanged(nameof(FeedbackPlaceholder));
        OnPropertyChanged(nameof(FeedbackStep1Desc));
        OnPropertyChanged(nameof(FeedbackStep2Desc));
        OnPropertyChanged(nameof(FeedbackGithubBtnText));
        OnPropertyChanged(nameof(FeedbackFooter));
    }

    private (string Os, string Cpu, string Ram, List<string> Gpus) CaptureFeedbackSystemSnapshot()
    {
        _os ??= SystemInfoService.GetOs();
        string osLine = _os.Build.Length > 0 ? $"{_os.Caption} (build {_os.Build})" : _os.Caption;
        string cpu = _cpuInfo is { } c ? $"{c.Name} ({c.Cores}C/{c.Threads}T)" : CpuName;
        string ram = !string.IsNullOrWhiteSpace(RamSpec) ? RamSpec : RamDetail;
        var gpus = Gpus.Select(g => g.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        return (osLine, cpu, ram, gpus);
    }

    private async Task CreateFeedbackReportAsync()
    {
        if (FeedbackReportBusy) return;
        FeedbackReportBusy = true;
        FeedbackReportError = "";

        try
        {
            var snap = CaptureFeedbackSystemSnapshot();
            string note = FeedbackNote;
            string ver = AppVersionShort;
            string lang = Loc.I.Lang;

            var res = await Task.Run(() =>
                FeedbackService.CreateBugReportZip(note, ver, snap.Os, snap.Cpu, snap.Ram, snap.Gpus, lang));

            FeedbackReportPath = res.ZipPath;
            FeedbackReportStatus = string.Format(Loc.I["fb_report_ok"], res.FileName, Format.Bytes(res.SizeBytes));
            ToastService.Ok(string.Format(Loc.I["fb_report_toast"], res.FileName));
        }
        catch (Exception ex)
        {
            FeedbackReportError = string.Format(Loc.I["err"], ex.Message);
        }
        finally
        {
            FeedbackReportBusy = false;
        }
    }

    private void RevealFeedbackReport()
    {
        if (string.IsNullOrWhiteSpace(FeedbackReportPath) || !File.Exists(FeedbackReportPath)) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{FeedbackReportPath}\"")
            {
                UseShellExecute = true
            });
        }
        catch { }
    }

    private void OpenFeedbackTelegram()
    {
        if (!FeedbackNoteEmpty)
        {
            try
            {
                var snap = CaptureFeedbackSystemSnapshot();
                string draft = FeedbackService.BuildTelegramDraft(
                    FeedbackIsBug, FeedbackNote, AppVersionShort, snap.Os, snap.Cpu, snap.Ram, snap.Gpus, Loc.I.IsEn);
                Clipboard.SetText(draft);
                ToastService.Info(Loc.I["fb_draft_copied"]);
            }
            catch { }
        }

        try
        {
            Process.Start(new ProcessStartInfo(FeedbackService.TelegramBotUrl) { UseShellExecute = true });
        }
        catch { }
    }

    private void CopyFeedbackBot()
    {
        try
        {
            Clipboard.SetText(FeedbackService.TelegramBotHandle);
            ToastService.Ok(string.Format(Loc.I["fb_bot_copied"], FeedbackService.TelegramBotHandle));
        }
        catch { }
    }

    private void OpenFeedbackGithub()
    {
        try
        {
            var snap = CaptureFeedbackSystemSnapshot();
            string url = FeedbackService.BuildGithubIssueUrl(
                FeedbackIsBug, FeedbackNote, AppVersionShort, snap.Os, snap.Cpu, snap.Ram, snap.Gpus,
                HasFeedbackReport, Loc.I.IsEn);
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }
}
