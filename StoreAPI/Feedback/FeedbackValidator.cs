using StoreAPI.Catalog;
using StoreLib.Models;

namespace StoreAPI.Feedback;

/// <summary>
/// Checks and tidies a report. Every error is a plain sentence a person can
/// act on, because the site and the app show it as written.
/// </summary>
public static class FeedbackValidator
{
    public const int MinMessage = 10;
    public const int MaxMessage = 4000;
    public const int MaxLog = 65536;
    public const int MaxErrorText = 1000;

    private const string FormBroken = "Something went wrong with this form. Please reload and try again.";

    public static (FeedbackRequest? Value, string? Error) Validate(FeedbackRequest raw)
    {
        var kind = OneLine(raw.Kind)?.ToLowerInvariant();
        if (kind is null || !FeedbackKind.All.Contains(kind))
            return Fail("Please choose what you'd like to send.");

        var source = OneLine(raw.Source)?.ToLowerInvariant();
        if (source is null || !FeedbackSource.All.Contains(source)) return Fail(FormBroken);

        var reportId = OneLine(raw.ReportId);
        if (reportId is null || !Guid.TryParse(reportId, out var guid)) return Fail(FormBroken);

        string? reason = null;
        if (kind == FeedbackKind.AppReport)
        {
            reason = OneLine(raw.Reason)?.ToLowerInvariant();
            if (reason is null || !FeedbackReason.All.Contains(reason))
                return Fail("Please choose what's wrong with the app.");
        }

        string? productId = null;
        var productRaw = OneLine(raw.ProductId);
        if (productRaw is not null)
        {
            if (!StoreIds.TryNormalize(productRaw, IdentiferType.ProductID, out productId))
                return Fail("We couldn't recognise that app. Please check it and try again.");
        }

        var appName = OneLine(raw.AppName);
        if (appName is { Length: > 200 }) return Fail("The app name is too long. Please keep it under 200 characters.");
        if (kind == FeedbackKind.AppSuggestion && appName is null)
            return Fail("Please tell us the name of the app.");

        var message = Tidy(raw.Message) ?? "";
        if (message.Length < MinMessage) return Fail("Please write at least 10 characters.");
        if (message.Length > MaxMessage) return Fail("Please keep your message under 4,000 characters.");

        var contact = OneLine(raw.Contact);
        if (contact is { Length: > 200 }) return Fail("That email address is too long. Please use fewer than 200 characters.");

        var appVersion = OneLine(raw.AppVersion);
        if (appVersion is { Length: > 40 }) return Fail(FormBroken);
        var windowsVersion = OneLine(raw.WindowsVersion);
        if (windowsVersion is { Length: > 80 }) return Fail(FormBroken);
        var errorCode = OneLine(raw.ErrorCode);
        if (errorCode is { Length: > 40 }) return Fail(FormBroken);
        // The person didn't write the error and can't edit it, so a long one is cut, not refused.
        var errorText = Tidy(raw.ErrorText);
        if (errorText is { Length: > MaxErrorText }) errorText = FirstCharacters(errorText, MaxErrorText);

        // A log that is too long is not a reason to lose the report: the end
        // of a log is the part that explains what just went wrong.
        var log = raw.Log?.Replace("\r\n", "\n").Replace('\r', '\n');
        if (string.IsNullOrWhiteSpace(log)) log = null;
        else if (log.Length > MaxLog) log = LastCharacters(log, MaxLog);

        var value = raw with
        {
            ReportId = guid.ToString("D"),
            Kind = kind,
            Reason = reason,
            ProductId = productId,
            AppName = appName,
            Message = message,
            Contact = contact,
            Source = source,
            AppVersion = appVersion,
            WindowsVersion = windowsVersion,
            ErrorCode = errorCode,
            ErrorText = errorText,
            Log = log,
            Website = null,
        };
        return (value, null);
    }

    /// <summary>The last <paramref name="count"/> characters, never starting inside a surrogate pair.</summary>
    internal static string LastCharacters(string text, int count)
    {
        if (text.Length <= count) return text;
        var start = text.Length - count;
        if (char.IsLowSurrogate(text[start])) start++;
        return text[start..];
    }

    /// <summary>The first <paramref name="count"/> characters, never ending inside a surrogate pair.</summary>
    internal static string FirstCharacters(string text, int count)
    {
        if (text.Length <= count) return text;
        var end = count;
        if (char.IsHighSurrogate(text[end - 1])) end--;
        return text[..end];
    }

    private static (FeedbackRequest?, string?) Fail(string error) => (null, error);

    // Single-line fields: line breaks become spaces, blanks become null.
    private static string? OneLine(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var flat = value.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
        return flat.Length == 0 ? null : flat;
    }

    // Multi-line fields: trimmed, with one kind of line ending.
    private static string? Tidy(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return value.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
    }
}
