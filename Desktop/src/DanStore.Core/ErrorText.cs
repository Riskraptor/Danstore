using System.Text;
using DanStore.Core.Downloads;

namespace DanStore.Core;

/// <summary>
/// A message cut for a short line, as the Microsoft Store shows a failure: its
/// headline (the first sentence) on the line, and the rest a click away.
/// Messages are written headline first ("Microsoft's servers took too long.
/// Try again."), and kept whole wherever they're saved (jobs.json), so a
/// message saved by an older DanStore splits the same way.
/// </summary>
public static class ErrorText
{
    /// <summary>Details longer than this are left out of a note in the corner or a Windows notification.</summary>
    public const int ShortDetails = 50;

    /// <summary>Words that end in a full stop without ending the sentence.</summary>
    private static readonly string[] Abbreviations = ["e.g.", "i.e.", "vs.", "cf.", "approx."];

    /// <summary>What may close a sentence after its full stop: a quote or a bracket.</summary>
    private const string Closers = "\"'”’)]»";

    /// <summary>
    /// The first sentence of <paramref name="text"/>, and what follows it (null
    /// when nothing does). A sentence ends at a full stop, question mark or
    /// exclamation mark (with any quote or bracket that closes there) followed
    /// by a space and a word that doesn't start in lower case, or at a new
    /// line: not inside a version number (19.9903.1.0), a size (1.2 GB), a
    /// path (D:\My.Apps), "e.g." or "i.e.". Runs of spaces and new lines in
    /// either part become one space.
    /// </summary>
    public static (string Headline, string? Details) Split(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return ("", null);
        text = text.Trim();
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '\n' or '\r') return Parts(text, i);
            if (c is not ('.' or '?' or '!')) continue;
            var end = i + 1;
            while (end < text.Length && text[end] is '.' or '?' or '!') end++;
            while (end < text.Length && Closers.Contains(text[end])) end++;
            if (end >= text.Length) break;
            if (!char.IsWhiteSpace(text[end])) continue;
            var next = end;
            while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
            if (next >= text.Length) break;
            if (char.IsLower(text[next]) || (c == '.' && IsAbbreviation(text, i))) continue;
            return Parts(text, end);
        }
        return (Tidy(text), null);
    }

    private static (string Headline, string? Details) Parts(string text, int at)
    {
        var details = Tidy(text[at..]);
        return (Tidy(text[..at]), details.Length == 0 ? null : details);
    }

    /// <summary>The word ending at the full stop at <paramref name="dot"/> is one that doesn't end a sentence ("e.g.").</summary>
    private static bool IsAbbreviation(string text, int dot)
    {
        var start = dot;
        while (start > 0 && !char.IsWhiteSpace(text[start - 1]) && text[start - 1] is not ('(' or '"' or '“' or '\'')) start--;
        var word = text.AsSpan(start, dot - start + 1);
        foreach (var abbreviation in Abbreviations)
        {
            if (word.Equals(abbreviation, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>Trimmed, with every run of spaces and new lines made one space.</summary>
    private static string Tidy(string text)
    {
        var tidy = new StringBuilder(text.Length);
        var space = false;
        foreach (var c in text.Trim())
        {
            if (char.IsWhiteSpace(c))
            {
                space = true;
                continue;
            }
            if (space) tidy.Append(' ');
            space = false;
            tidy.Append(c);
        }
        return tidy.ToString();
    }

    /// <summary>The headline of <paramref name="text"/>.</summary>
    public static string HeadlineOf(string? text) => Split(text).Headline;

    /// <summary>
    /// What a note in the corner or a Windows notification says, with room for
    /// a line or two: the headline, and the details after it only when they're
    /// short (<see cref="ShortDetails"/>). A short message comes back as it is.
    /// </summary>
    public static string? Brief(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        var (headline, details) = Split(text);
        return details is null || details.Length <= ShortDetails ? text : headline;
    }

    /// <summary>
    /// The 1.2.0 words for a failure DanStore didn't expect, still in jobs.json
    /// after updating: they asked people to send the log by hand.
    /// </summary>
    private const string UnexpectedIn120 =
        "Something unexpected stopped this. Select Retry. If it happens again, select Open log in Settings and send the log to us from danstore.kavangi.co.ke/contact.";

    /// <summary>A failure's words saved by an older DanStore, in today's words where they changed; anything else as it is.</summary>
    public static string? FromOlderVersion(string? saved) => saved == UnexpectedIn120 ? LocalFileProblem.Unexpected : saved;
}
