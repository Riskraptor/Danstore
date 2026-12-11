using System.Text;
using System.Text.RegularExpressions;

namespace StoreAPI.Feedback;

/// <summary>
/// A report turned into a GitHub issue: a readable one-line title, a short
/// table of details, the labels, and a key that says which other reports
/// mean the same thing. Everything a person typed is treated as plain text:
/// @mentions are defused, markup is escaped and the log sits in a fence the
/// log itself cannot close.
/// </summary>
public sealed partial record FeedbackIssue(string Title, string Body, IReadOnlyList<string> Labels, string? GroupKey, string? ReportId = null)
{
    public const int MaxTitle = 120;
    /// <summary>GitHub refuses bodies over 65,536 characters; stay clearly under.</summary>
    public const int MaxBody = 65000;
    private const string MarkerPrefix = "<!-- danstore-group: ";
    private const string Joiner = "\u200D";

    /// <summary>The hidden line that lets a later report find this issue.</summary>
    public static string Marker(string groupKey) =>
        MarkerPrefix + groupKey.Replace("<", "").Replace(">", "").Replace("--", "-") + " -->";

    /// <summary>
    /// The details alone, without the hidden marker: what goes in a "seen again" comment.
    /// They include the report id row, so a search for the id finds the comment too.
    /// </summary>
    public string DetailsOnly()
    {
        if (GroupKey is null) return Body;
        var at = Body.LastIndexOf(MarkerPrefix, StringComparison.Ordinal);
        return at < 0 ? Body : Body[..at].TrimEnd();
    }

    public static FeedbackIssue Compose(FeedbackRequest r)
    {
        var kind = r.Kind ?? FeedbackKind.Problem;
        var groupKey = GroupKeyFor(r);
        var labels = new List<string> { kind };
        if (kind == FeedbackKind.AppReport && r.Reason is not null) labels.Add(r.Reason);
        labels.Add(r.Source == FeedbackSource.App ? "from-app" : "from-web");

        var sb = new StringBuilder();
        sb.Append("| | |\n|---|---|\n");
        Row(sb, "Kind", KindText(kind));
        if (kind == FeedbackKind.AppReport && r.Reason is not null) Row(sb, "Reason", ReasonText(r.Reason));
        if (r.AppName is not null || r.ProductId is not null)
            Row(sb, "App", r.AppName is not null && r.ProductId is not null
                ? $"{r.AppName} ({r.ProductId})" : r.AppName ?? r.ProductId!);
        if (r.ErrorCode is not null) Row(sb, "Error code", r.ErrorCode);
        if (r.ErrorText is not null) Row(sb, "Error text", r.ErrorText);
        Row(sb, "Sent from", r.Source == FeedbackSource.App
            ? "Windows app" + (r.AppVersion is null ? "" : " " + r.AppVersion)
            : "Website");
        if (r.WindowsVersion is not null) Row(sb, "Windows", r.WindowsVersion);
        if (r.ReportId is not null) Row(sb, "Report id", r.ReportId);

        sb.Append("\n**What they wrote**\n\n");
        foreach (var line in (r.Message ?? "").Split('\n'))
            sb.Append("> ").Append(Plain(line)).Append('\n');

        // A code span shows the address exactly as typed: no escaping, and no
        // mention to defuse, so a reply goes to the right place.
        if (r.Contact is not null) sb.Append("\n**Contact:** ").Append(CodeSpan(r.Contact)).Append('\n');

        var marker = groupKey is null ? "" : "\n" + Marker(groupKey) + "\n";

        if (!string.IsNullOrEmpty(r.Log))
        {
            var log = Defuse(r.Log);
            // The fence must be longer than any run of tildes inside the log.
            var fence = new string('~', Math.Max(4, LongestRun(log, '~') + 1));
            var frame = "\n<details><summary>DanStore log</summary>\n\n" + fence + "\n" + "\n" + fence + "\n\n</details>\n";
            var room = MaxBody - sb.Length - marker.Length - frame.Length;
            if (room > 0)
            {
                var kept = FeedbackValidator.LastCharacters(log, room);
                sb.Append("\n<details><summary>DanStore log</summary>\n\n").Append(fence).Append('\n')
                  .Append(kept).Append('\n').Append(fence).Append("\n\n</details>\n");
            }
        }

        sb.Append(marker);
        return new FeedbackIssue(TitleFor(r), sb.ToString().TrimEnd() + "\n", labels, groupKey, r.ReportId);
    }

    public static string? GroupKeyFor(FeedbackRequest r)
    {
        if (r.Kind == FeedbackKind.AppReport && r.ProductId is not null && r.Reason is not null)
            return $"report:{r.ProductId}:{r.Reason}:{r.ErrorCode ?? "-"}";
        if (r.Kind == FeedbackKind.AppSuggestion && r.AppName is not null)
        {
            var name = WhitespaceRun().Replace(r.AppName, "").ToLowerInvariant();
            return name.Length == 0 ? null : $"suggest:{name}";
        }
        return null;
    }

    private static string TitleFor(FeedbackRequest r)
    {
        string title;
        switch (r.Kind)
        {
            case FeedbackKind.AppReport:
            {
                var app = r.AppName is not null && r.ProductId is not null ? $"{r.AppName} ({r.ProductId})"
                    : r.AppName ?? r.ProductId ?? "an app";
                title = $"Report: {app} {ReasonPhrase(r.Reason)}";
                if (r.ErrorCode is not null) title += ", " + r.ErrorCode;
                break;
            }
            case FeedbackKind.AppSuggestion:
                title = "Suggest an app: " + (r.AppName ?? "(no name)");
                break;
            case FeedbackKind.Idea:
                title = "Idea: " + FirstLine(r.Message);
                break;
            default:
                title = "Problem: " + FirstLine(r.Message);
                break;
        }

        title = Defuse(WhitespaceRun().Replace(title, " ").Trim());
        return title.Length <= MaxTitle ? title : title[..(MaxTitle - 1)].TrimEnd() + "…";
    }

    private static string FirstLine(string? message)
    {
        var line = (message ?? "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return line.Length <= 80 ? line : line[..79].TrimEnd() + "…";
    }

    private static string ReasonPhrase(string? reason) => reason switch
    {
        FeedbackReason.WontInstall => "won't install",
        FeedbackReason.WrongInfo => "has wrong info",
        FeedbackReason.Harmful => "looks harmful",
        _ => "has a problem",
    };

    private static string ReasonText(string reason) => reason switch
    {
        FeedbackReason.WontInstall => "Won't install or won't open",
        FeedbackReason.WrongInfo => "Wrong or misleading details",
        FeedbackReason.Harmful => "Harmful, a scam, or offensive",
        _ => "Something else",
    };

    private static string KindText(string kind) => kind switch
    {
        FeedbackKind.AppReport => "Report an app",
        FeedbackKind.AppSuggestion => "Suggest an app",
        FeedbackKind.Idea => "Idea",
        _ => "Problem",
    };

    private static void Row(StringBuilder sb, string name, string value) =>
        sb.Append("| ").Append(name).Append(" | ")
          .Append(Plain(value).Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Replace("|", "\\|"))
          .Append(" |\n");

    /// <summary>Text a person typed, made safe to show: no mentions, no HTML.</summary>
    private static string Plain(string text) =>
        Defuse(text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;"));

    /// <summary>Puts a zero-width joiner after "@" so GitHub does not notify anyone.</summary>
    internal static string Defuse(string text) => Mention().Replace(text, "@" + Joiner);

    /// <summary>
    /// One-line text as a Markdown code span, shown exactly as written. The
    /// fence is one backtick longer than any run inside, so nothing in the
    /// text can close it early; a space pads text that starts or ends with a
    /// backtick, and Markdown takes that space off again.
    /// </summary>
    private static string CodeSpan(string text)
    {
        var fence = new string('`', LongestRun(text, '`') + 1);
        var pad = text.StartsWith('`') || text.EndsWith('`') ? " " : "";
        return fence + pad + text + pad + fence;
    }

    private static int LongestRun(string text, char c)
    {
        int best = 0, run = 0;
        foreach (var ch in text)
        {
            run = ch == c ? run + 1 : 0;
            if (run > best) best = run;
        }
        return best;
    }

    // GitHub reads an "@" after anything that isn't part of a word (a space,
    // "-", "+", "." ...) as a mention. An email address always has a letter,
    // digit or "_" just before its "@", so it is never touched.
    [GeneratedRegex(@"(?<!\w)@(?=[A-Za-z0-9_])")]
    private static partial Regex Mention();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRun();
}
