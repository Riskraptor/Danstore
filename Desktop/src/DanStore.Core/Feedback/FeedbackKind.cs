namespace DanStore.Core.Feedback;

/// <summary>What someone is telling us: a problem with an app in the Store, a problem with DanStore, or an idea for either.</summary>
public enum FeedbackKind { AppReport, Problem, AppSuggestion, Idea }

/// <summary>Why an app is being reported.</summary>
public enum FeedbackReason { WontInstall, WrongInfo, Harmful, Other }

/// <summary>
/// What the feedback form starts with, so nobody has to type what DanStore already knows.
/// <paramref name="Reason"/>: chosen already on an app report (a failed download's "It won't install").
/// </summary>
public sealed record FeedbackPrefill(string? ProductId = null, string? AppName = null, string? ErrorCode = null, string? ErrorText = null, string? Message = null,
    bool IncludeLogByDefault = false, FeedbackReason? Reason = null);
