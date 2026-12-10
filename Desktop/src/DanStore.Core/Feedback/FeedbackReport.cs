using System.Runtime.InteropServices;
using System.Text.Json;
using DanStore.Core.Serialization;

namespace DanStore.Core.Feedback;

/// <summary>
/// A report or suggestion as the DanStore site takes it (POST /api/feedback,
/// StoreAPI/Feedback/FeedbackRequest): camelCase names, the site's words for
/// the kind and the reason, and nothing that isn't filled in. There is no
/// "website" field: that one is the site's trap for bots, never sent.
/// </summary>
public sealed record FeedbackReport
{
    /// <summary>The site keeps a report's text this long at most; the end of a log is the part that explains.</summary>
    public const int MaxLog = 65_536;

    /// <summary>Its own id: sent again with the same one, the site files it once.</summary>
    public string ReportId { get; init; } = "";

    /// <summary>app-report, problem, app-suggestion or idea.</summary>
    public string Kind { get; init; } = "";

    /// <summary>What's wrong with an app (app reports only): wont-install, wrong-info, harmful or other.</summary>
    public string? Reason { get; init; }

    public string? ProductId { get; init; }
    public string? AppName { get; init; }
    public string Message { get; init; } = "";

    /// <summary>An email address, given only for a reply.</summary>
    public string? Contact { get; init; }

    public string Source { get; init; } = "app";
    public string? AppVersion { get; init; }
    public string? WindowsVersion { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorText { get; init; }

    /// <summary>The end of danstore.log, already without the person's name (see <see cref="FeedbackLog"/>).</summary>
    public string? Log { get; init; }

    /// <summary>A new report from this copy of DanStore, tidied to fit what the site accepts.</summary>
    public static FeedbackReport Create(FeedbackKind kind, string message, FeedbackReason? reason = null, string? productId = null,
        string? appName = null, string? contact = null, string? errorCode = null, string? errorText = null, string? log = null) => new()
        {
            ReportId = Guid.NewGuid().ToString("D"),
            Kind = Code(kind),
            Reason = reason is { } r ? Code(r) : null,
            ProductId = OneLine(productId),
            AppName = OneLine(appName),
            Message = Tidy(message) ?? "",
            Contact = OneLine(contact),
            Source = "app",
            AppVersion = AppInfo.VersionText,
            WindowsVersion = Cap(WindowsVersionText(), 80),
            ErrorCode = Cap(OneLine(errorCode), 40),
            ErrorText = Cap(Tidy(errorText), 1000),
            Log = string.IsNullOrWhiteSpace(log) ? null : LastCharacters(log, MaxLog),
        };

    /// <summary>What is posted to the site.</summary>
    public string ToJson() => JsonSerializer.Serialize(this, CoreJson.Default.FeedbackReport);

    /// <summary>The site's word for a kind.</summary>
    public static string Code(FeedbackKind kind) => kind switch
    {
        FeedbackKind.AppReport => "app-report",
        FeedbackKind.Problem => "problem",
        FeedbackKind.AppSuggestion => "app-suggestion",
        _ => "idea",
    };

    /// <summary>The site's word for a reason.</summary>
    public static string Code(FeedbackReason reason) => reason switch
    {
        FeedbackReason.WontInstall => "wont-install",
        FeedbackReason.WrongInfo => "wrong-info",
        FeedbackReason.Harmful => "harmful",
        _ => "other",
    };

    /// <summary>The message as the site counts it: trimmed, with one kind of line ending.</summary>
    public static string? Tidy(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();

    /// <summary>"Windows 11 (build 26300) x64": enough to tell which Windows, nothing about the person.</summary>
    internal static string WindowsVersionText()
    {
        var arch = RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant();
        if (!OperatingSystem.IsWindows()) return $"{RuntimeInformation.OSDescription} {arch}";
        var v = Environment.OSVersion.Version;
        var name = v.Major == 10 && v.Build >= 22000 ? "Windows 11" : v.Major == 10 ? "Windows 10" : $"Windows {v.Major}.{v.Minor}";
        return $"{name} (build {v.Build}) {arch}";
    }

    /// <summary>The last <paramref name="count"/> characters, never starting inside a surrogate pair.</summary>
    internal static string LastCharacters(string text, int count)
    {
        if (text.Length <= count) return text;
        var start = text.Length - count;
        if (char.IsLowSurrogate(text[start])) start++;
        return text[start..];
    }

    private static string? OneLine(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return value.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
    }

    private static string? Cap(string? value, int length)
    {
        if (value is null || value.Length <= length) return value;
        var end = length;
        if (char.IsHighSurrogate(value[end - 1])) end--;
        return value[..end];
    }
}
