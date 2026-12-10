namespace StoreAPI.Feedback;

/// <summary>What a person is sending in.</summary>
public static class FeedbackKind
{
    public const string AppReport = "app-report";
    public const string Problem = "problem";
    public const string AppSuggestion = "app-suggestion";
    public const string Idea = "idea";

    public static readonly IReadOnlyList<string> All = [AppReport, Problem, AppSuggestion, Idea];
}

/// <summary>Why an app is being reported (app reports only).</summary>
public static class FeedbackReason
{
    public const string WontInstall = "wont-install";
    public const string WrongInfo = "wrong-info";
    public const string Harmful = "harmful";
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All = [WontInstall, WrongInfo, Harmful, Other];
}

/// <summary>Where a report came from.</summary>
public static class FeedbackSource
{
    public const string Web = "web";
    public const string App = "app";

    public static readonly IReadOnlyList<string> All = [Web, App];
}

/// <summary>The JSON a client posts to /api/feedback (camelCase on the wire).</summary>
public sealed record FeedbackRequest
{
    public string? ReportId { get; init; }
    public string? Kind { get; init; }
    public string? Reason { get; init; }
    public string? ProductId { get; init; }
    public string? AppName { get; init; }
    public string? Message { get; init; }
    public string? Contact { get; init; }
    public string? Source { get; init; }
    public string? AppVersion { get; init; }
    public string? WindowsVersion { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorText { get; init; }
    public string? Log { get; init; }

    /// <summary>The honeypot: people never see this field, so it must stay empty.</summary>
    public string? Website { get; init; }
}

/// <summary>
/// Where reports go: the private GitHub repository ("owner/name") and the
/// fine-grained token that can write issues there. Both come from the
/// environment on the host; neither is ever logged or returned.
/// </summary>
public sealed record FeedbackOptions(string? Repo, string? Token)
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(Repo) && !string.IsNullOrWhiteSpace(Token);

    public static FeedbackOptions FromEnvironment(Func<string, string?> env)
    {
        static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return new FeedbackOptions(
            Clean(env("DANSTORE_FEEDBACK_REPO")),
            Clean(env("DANSTORE_FEEDBACK_TOKEN")));
    }

    // The token must never show up in a log line or an exception message.
    public override string ToString() => $"FeedbackOptions {{ Repo = {Repo}, Token = {(Token is null ? "(none)" : "(hidden)")} }}";
}
