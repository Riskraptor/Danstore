using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.Core;
using DanStore.Core.Feedback;

namespace DanStore.App.ViewModels;

/// <summary>One of the reasons an app can be reported for, as a choice on the form.</summary>
public sealed partial class ReasonOption(FeedbackViewModel form, FeedbackReason reason, string label) : ObservableObject
{
    public FeedbackReason Reason { get; } = reason;
    public string Label { get; } = label;

    [ObservableProperty] private bool _isSelected;

    partial void OnIsSelectedChanged(bool value)
    {
        if (value) form.SelectedReason = Reason;
        else if (form.SelectedReason == Reason) form.SelectedReason = null;
    }
}

/// <summary>
/// The feedback form, over the window like a dialog: a report about an app
/// or a problem, or a suggestion of an app or an idea. Nothing leaves the PC
/// until Send, and then only what the form shows, to the DanStore site.
/// </summary>
public sealed partial class FeedbackViewModel : ObservableObject
{
    public const int MinMessage = 10;
    public const int MaxMessage = 4000;

    /// <summary>The DanStore website's own form, for a report the app can't send or keep.</summary>
    public const string FeedbackPage = AppInfo.Website + "/feedback";

    private readonly MainViewModel _main;
    private readonly Lazy<string?> _log;

    public FeedbackViewModel(MainViewModel main, FeedbackKind kind, FeedbackPrefill prefill)
    {
        _main = main;
        Kind = kind;
        ProductId = prefill.ProductId;
        // A failed download's error can name a folder in the profile: shown, and sent, without it,
        // and as long as the site keeps it, so the form shows just what goes.
        ErrorCode = FeedbackReport.ErrorCodeAsSent(FeedbackLog.HideUser(prefill.ErrorCode));
        ErrorText = FeedbackReport.ErrorTextAsSent(FeedbackLog.HideUser(prefill.ErrorText));
        _appName = prefill.AppName ?? "";
        _message = prefill.Message ?? "";
        _includeLog = prefill.IncludeLogByDefault;
        var logFile = main.Services.Paths.LogFile;
        // Read once, the first time it's wanted: what the preview shows is what is sent.
        _log = new Lazy<string?>(() => FeedbackLog.ForSending(logFile));
        Reasons = kind == FeedbackKind.AppReport
            ?
            [
                new ReasonOption(this, FeedbackReason.WontInstall, "It won't install"),
                new ReasonOption(this, FeedbackReason.WrongInfo, "The information is wrong"),
                new ReasonOption(this, FeedbackReason.Harmful, "It looks harmful or fake"),
                new ReasonOption(this, FeedbackReason.Other, "Something else"),
            ]
            : [];
        if (kind == FeedbackKind.AppReport && prefill.Reason is { } reason) SelectedReason = reason;
    }

    public FeedbackKind Kind { get; }
    public string? ProductId { get; }
    public string? ErrorCode { get; }
    public string? ErrorText { get; }

    public string Title => Kind switch
    {
        FeedbackKind.AppReport => "Report this app",
        FeedbackKind.Problem => "Report a problem",
        FeedbackKind.AppSuggestion => "Suggest an app",
        _ => "Suggest an idea",
    };

    public string Intro => Kind switch
    {
        FeedbackKind.AppReport => $"Tell us what's wrong with {(string.IsNullOrWhiteSpace(AppName) ? "this app" : AppName)}.",
        FeedbackKind.Problem when !string.IsNullOrWhiteSpace(AppName) => $"Tell us what happened with {AppName}. The more you say, the easier it is to put right.",
        FeedbackKind.Problem => "Tell us what went wrong. The more you say, the easier it is to put right.",
        FeedbackKind.AppSuggestion => "Which app would you like to find in DanStore?",
        _ => "What would make DanStore better for you?",
    };

    /// <summary>The same words as the website's form.</summary>
    public string MessageLabel => Kind switch
    {
        FeedbackKind.AppReport or FeedbackKind.Problem => "What happened?",
        FeedbackKind.AppSuggestion => "Why would you like it?",
        _ => "Your idea",
    };

    /// <summary>The reasons to choose from (app reports only).</summary>
    public IReadOnlyList<ReasonOption> Reasons { get; }
    public bool HasReasons => Reasons.Count > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private FeedbackReason? _selectedReason;

    partial void OnSelectedReasonChanged(FeedbackReason? value)
    {
        foreach (var option in Reasons) option.IsSelected = option.Reason == value;
    }

    /// <summary>The app it's about; typed in for a suggestion.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    [NotifyPropertyChangedFor(nameof(Intro))]
    private string _appName;

    public bool AsksForAppName => Kind == FeedbackKind.AppSuggestion;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    [NotifyPropertyChangedFor(nameof(CountText), nameof(MessageHint))]
    private string _message;

    /// <summary>"42 / 4,000": how much is written, as the site counts it (a line break is one).</summary>
    public string CountText => $"{MessageLength:N0} / {MaxMessage:N0}";

    /// <summary>
    /// Said next to the count while the message is too short or too long for
    /// the site, in its words; nothing while it's empty or fits. The box never
    /// cuts off what's typed: past the limit, Send waits.
    /// </summary>
    public string? MessageHint => MessageLength switch
    {
        > 0 and < MinMessage => $"Please write at least {MinMessage} characters.",
        > MaxMessage => $"Please keep your message under {MaxMessage:N0} characters (you have {MessageLength:N0}).",
        _ => null,
    };

    private int MessageLength => FeedbackReport.Tidy(Message)?.Length ?? 0;

    [ObservableProperty] private string _contact = "";

    /// <summary>The error from a failed download, sent with the message.</summary>
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText) || !string.IsNullOrWhiteSpace(ErrorCode);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownLog), nameof(IsLogPreviewShown))]
    private bool _includeLog;

    /// <summary>"What will be sent" is open.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownLog), nameof(IsLogPreviewShown))]
    private bool _isLogShown;

    public bool IsLogPreviewShown => IncludeLog && IsLogShown;

    /// <summary>
    /// The log as it will be sent: the end of danstore.log, without your user name. Null when
    /// it is there but couldn't be read: then the report goes without it.
    /// </summary>
    public string? LogPreview => _log.Value;

    /// <summary>The preview's text, read only once it is shown.</summary>
    public string? ShownLog => !IsLogPreviewShown ? null
        : LogPreview is null ? FeedbackLog.CouldNotRead
        : LogPreview.Length > 0 ? LogPreview
        : "The log is empty.";

    /// <summary>What went wrong sending (the site's own words, or ours), said on the form.</summary>
    [ObservableProperty] private string? _status;

    /// <summary>Sending from here won't do just now: the form offers the website's feedback page with the words.</summary>
    [ObservableProperty] private bool _offersFeedbackPage;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand), nameof(CancelCommand))]
    private bool _isSending;

    public bool CanSend =>
        !IsSending
        && MessageLength >= MinMessage && MessageLength <= MaxMessage
        && (Kind != FeedbackKind.AppReport || SelectedReason is not null)
        && (Kind != FeedbackKind.AppSuggestion || !string.IsNullOrWhiteSpace(AppName));

    private bool CanCancel => !IsSending;

    [RelayCommand]
    private void OpenFeedbackPage() => _main.Services.Platform.OpenUri(FeedbackPage);

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        IsSending = true;
        Status = null;
        OffersFeedbackPage = false;
        try
        {
            var log = IncludeLog ? await Task.Run(() => LogPreview) : null;
            var report = FeedbackReport.Create(Kind, Message, SelectedReason, ProductId, AppName, Contact, ErrorCode, ErrorText, log);
            var result = await _main.Services.FeedbackOutbox.SubmitAsync(report);
            switch (result)
            {
                // These answer the person's Send: shown even with notifications off.
                case FeedbackSendResult.Sent:
                    _main.CloseFeedback(this);
                    _main.Acknowledge(ToastKind.Success, "Thanks, your message is on its way.");
                    break;
                case FeedbackSendResult.Later:
                    _main.CloseFeedback(this);
                    _main.Acknowledge(ToastKind.Info, "We'll send it as soon as we can", "It's saved on this PC and will go on its own as soon as it can.");
                    break;
                case FeedbackSendResult.Invalid invalid:
                    Say(invalid.Message);
                    break;
                case FeedbackSendResult.TooMany tooMany:
                    Say(tooMany.Message);
                    break;
                // Nothing is kept of these, so the form stays with what was written.
                case FeedbackSendResult.Rejected:
                    Say("We couldn't send that. Please use the feedback page on the DanStore website.", offerPage: true);
                    break;
                case FeedbackSendResult.NotSaved:
                    Say("We couldn't save it on this PC. Please try again in a moment, or use the feedback page on the DanStore website.", offerPage: true);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Couldn't send a report", ex);
            Say("We couldn't send that. Please try again in a moment.");
        }
        finally
        {
            IsSending = false;
        }
    }

    private void Say(string text, bool offerPage = false)
    {
        Status = text;
        OffersFeedbackPage = offerPage;
        _main.Announce(text, urgent: true);
    }

    [RelayCommand(CanExecute = nameof(CanCancel))]
    public void Cancel() => _main.CloseFeedback(this);
}
