using System.Text;
using System.Text.RegularExpressions;

namespace DanStore.Core.Feedback;

/// <summary>
/// The part of danstore.log that can go with a report: its last 64 KB, from
/// a whole line, with the person's profile folder written %USERPROFILE% and
/// their Windows user name, where it is a folder's name, %USERNAME% (and a
/// failed download's error the same way). The form shows exactly this before
/// anything is sent.
/// </summary>
public static class FeedbackLog
{
    public const int MaxBytes = 65_536;

    // The name ends here: not followed by more of a name ("Dan" in "Daniel",
    // "Dan-PC" or "Dan.Smith"), though a full stop ending a sentence is fine.
    private const string EndOfName = @"(?![\w-]|\.\w)";

    /// <summary>Shown in place of the log when it is there but couldn't be read; the report then goes without it.</summary>
    public const string CouldNotRead = "DanStore's log couldn't be read just now.";

    /// <summary>
    /// The log at <paramref name="logPath"/>, ready to show and to send; "" when there is none;
    /// null when it is there but couldn't be read (see <see cref="CouldNotRead"/>).
    /// </summary>
    public static string? ForSending(string logPath) => HideUser(Read(logPath));

    /// <summary>Other words that go with a report (a failed download's error, which can name a folder), the same way.</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    public static string? HideUser(string? text) =>
        string.IsNullOrEmpty(text) ? text : Scrub(text, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName);

    /// <summary>Takes the person's profile folder and user name out of <paramref name="text"/>, matching any case.</summary>
    public static string Scrub(string text, string? profile, string? userName)
    {
        if (text.Length == 0) return text;
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        if (profile?.Trim().TrimEnd('\\', '/') is { Length: > 3 } folder)
        {
            // As Windows writes it, with forward slashes, and escaped (in JSON that was logged).
            var spellings = new[] { folder, folder.Replace('\\', '/'), folder.Replace(@"\", @"\\") }
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(s => s.Length)
                .Select(Regex.Escape);
            text = Regex.Replace(text, $"(?:{string.Join('|', spellings)}){EndOfName}", "%USERPROFILE%", options);
        }
        if (userName?.Trim() is { Length: > 0 } name)
            text = Regex.Replace(text, $@"(?<=[\\/]){Regex.Escape(name)}{EndOfName}", "%USERNAME%", options);
        return FromWholeLine(text, FeedbackReport.LastCharacters(text, FeedbackReport.MaxLog));
    }

    /// <summary>
    /// Hiding the profile can make the text longer (/home/runner or C:\Users\Dan become
    /// %USERPROFILE%, Dan becomes %USERNAME%), so the last 64 KB can start part-way through
    /// a line even when <paramref name="text"/> started on one: then from the next line.
    /// </summary>
    private static string FromWholeLine(string text, string cut)
    {
        if (cut.Length == text.Length || text[text.Length - cut.Length - 1] == '\n') return cut;
        var newline = cut.IndexOf('\n');
        // One long line with nothing after it: its end is still better than nothing.
        return newline >= 0 && newline + 1 < cut.Length ? cut[(newline + 1)..] : cut;
    }

    /// <summary>
    /// The last <see cref="MaxBytes"/> of the file from the first whole line, with \n line
    /// endings; "" when there is no file; null when it couldn't be read.
    /// </summary>
    internal static string? Read(string path)
    {
        try
        {
            // DanStore may be writing to it right now.
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = Math.Max(0, stream.Length - MaxBytes);
            stream.Seek(start, SeekOrigin.Begin);
            var buffer = new byte[MaxBytes];
            var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            var text = Encoding.UTF8.GetString(buffer, 0, read);
            // Started part-way through a line: from the next one.
            if (start > 0 && text.IndexOf('\n') is var newline and >= 0) text = text[(newline + 1)..];
            return text.Replace("\r\n", "\n").Replace('\r', '\n');
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't read the log to send with a report: {ex.GetType().Name} 0x{ex.HResult:X8}");
            return null;
        }
    }
}
