using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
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

    public const int MaxErrorCode = 40;
    public const int MaxErrorText = 1000;

    /// <summary>The most a report's body may be, in bytes (the site turns away more than 256 KB).</summary>
    public const int MaxBody = 200 * 1024;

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
            ErrorCode = ErrorCodeAsSent(errorCode),
            ErrorText = ErrorTextAsSent(errorText),
            Log = string.IsNullOrWhiteSpace(log) ? null : LastCharacters(log, MaxLog),
        };

    /// <summary>
    /// What is posted to the site: compact, and at most <see cref="MaxBody"/>
    /// bytes, well inside the 256 KB the site takes. A log too big for that
    /// is sent without its oldest lines; the newest, which explain, stay.
    /// </summary>
    public string ToJson()
    {
        var report = this;
        var body = Utf8Json(report);
        while (body.Length > MaxBody && report.Log is { } log)
        {
            report = report with { Log = WithoutOldest(log, body.Length - MaxBody) };
            body = Utf8Json(report);
        }
        return Encoding.UTF8.GetString(body);
    }

    /// <summary>
    /// Only what JSON itself needs is escaped (a quote is \", not \u0022, and
    /// other languages' letters go as they are): the body is only ever read by
    /// DanStore's own site, never put into a web page.
    /// </summary>
    private static readonly JsonWriterOptions BodyOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Indented = false };

    private static byte[] Utf8Json(FeedbackReport report)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, BodyOptions))
            JsonSerializer.Serialize(writer, report, CoreJson.Default.FeedbackReport);
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>
    /// <paramref name="log"/> without its oldest characters, about
    /// <paramref name="bytes"/> of the body's worth, from the start of the next
    /// line when one is left; null when nothing is.
    /// </summary>
    private static string? WithoutOldest(string log, int bytes)
    {
        var start = 0;
        for (var dropped = 0; start < log.Length && dropped < bytes; start++) dropped += BodyBytes(log[start]);
        if (start < log.Length && log[start - 1] != '\n' && log.IndexOf('\n', start) is var end and >= 0 && end + 1 < log.Length) start = end + 1;
        if (start < log.Length && char.IsLowSurrogate(log[start])) start++;
        return start < log.Length ? log[start..] : null;
    }

    /// <summary>About how many bytes <paramref name="c"/> takes in the body, escaped and in UTF-8.</summary>
    private static int BodyBytes(char c) => c switch
    {
        '"' or '\\' or '\b' or '\f' or '\n' or '\r' or '\t' => 2,
        < ' ' => 6,
        < '\u0080' => 1,
        < '\u0800' => 2,
        _ when char.IsSurrogate(c) => 2,
        _ => 3,
    };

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

    /// <summary>
    /// An error code as it is sent: on one line, up to the site's 40 characters.
    /// Doing it twice changes nothing, so what the form shows is what goes.
    /// </summary>
    public static string? ErrorCodeAsSent(string? code) => Cap(OneLine(code), MaxErrorCode)?.TrimEnd();

    /// <summary>
    /// An error as it is sent: tidied like the message, up to the site's 1,000
    /// characters. A cut that ends on a space drops it here, not when the report
    /// is made, so what the form shows is what goes.
    /// </summary>
    public static string? ErrorTextAsSent(string? text) => Cap(Tidy(text), MaxErrorText)?.TrimEnd();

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
