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
    /// <summary>
    /// Details longer than this are left out of a note in the corner or a Windows
    /// notification. Kept short enough that "If it keeps happening, select Report
    /// this problem." (which points at a button only the Downloads line has) is left out.
    /// </summary>
    public const int ShortDetails = 40;

    /// <summary>A headline shorter than this, or of fewer words, is a name or a fragment ("Mr.", "Fixed."), not a headline.</summary>
    private const int ShortestHeadline = 12;

    private const int FewestHeadlineWords = 3;

    /// <summary>A sentence after the headline that is this short and says to try again ("Try again later.") belongs on its line.</summary>
    private const int LongestFollowUp = 20;

    /// <summary>Words that end in a full stop without ending the sentence.</summary>
    private static readonly string[] Abbreviations =
        ["e.g.", "i.e.", "vs.", "cf.", "approx.", "mr.", "mrs.", "ms.", "dr.", "st.", "inc.", "ltd.", "co.", "no."];

    /// <summary>What may close a sentence after its full stop: a quote or a bracket.</summary>
    private const string Closers = "\"'”’)]»";

    /// <summary>
    /// The first sentence of <paramref name="text"/>, and what follows it (null
    /// when nothing does). A sentence ends at a full stop or question mark (with
    /// any quote or bracket that closes there) followed by a space and a word
    /// that doesn't start in lower case, or at a new line: not inside a version
    /// number (19.9903.1.0), a size (1.2 GB), a path (D:\My.Apps), an
    /// abbreviation ("e.g.", "Mr."), or the app's <paramref name="name"/>
    /// ("Kahoot! Play &amp; create quizzes"). An exclamation mark ends one only at a
    /// new line: DanStore's messages don't exclaim, but app names do. A first
    /// sentence too short to be a headline ("Fixed.") runs on into the next, and
    /// a short "Try again." after it joins it, so the line says what to do.
    /// Runs of spaces and new lines in either part become one space.
    /// </summary>
    public static (string Headline, string? Details) Split(string? text, string? name = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return ("", null);
        text = text.Trim();
        var at = SentenceEnd(text, 0, name, headline: true, out var newLine);
        if (at < 0) return (Tidy(text), null);
        if (!newLine) at = WithFollowUp(text, at, name);
        return Parts(text, at);
    }

    /// <summary>
    /// Where the sentence starting at <paramref name="from"/> ends (just after its
    /// full stop and any closer, or at its new line), or -1 when it runs to the end.
    /// </summary>
    private static int SentenceEnd(string text, int from, string? name, bool headline, out bool newLine)
    {
        newLine = false;
        for (var i = from; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '\n' or '\r')
            {
                newLine = true;
                return i;
            }
            if (c is not ('.' or '?' or '!')) continue;
            var end = i + 1;
            while (end < text.Length && text[end] is '.' or '?' or '!') end++;
            while (end < text.Length && Closers.Contains(text[end])) end++;
            if (end >= text.Length) return -1;
            if (!char.IsWhiteSpace(text[end])) continue;
            var next = end;
            while (next < text.Length && char.IsWhiteSpace(text[next])) next++;
            if (next >= text.Length) return -1;
            if (c == '!' || char.IsLower(text[next]) || (c == '.' && IsAbbreviation(text, i)) || InName(text, i, name)) continue;
            if (headline && TooShort(text[from..end])) continue;
            return end;
        }
        return -1;
    }

    /// <summary>
    /// <paramref name="at"/>, or past the sentence that follows it when that is a
    /// short "Try again." or "Try again later.": that belongs with the headline.
    /// </summary>
    private static int WithFollowUp(string text, int at, string? name)
    {
        var end = SentenceEnd(text, at, name, headline: false, out _);
        var sentence = Tidy(end < 0 ? text[at..] : text[at..end]);
        var tryAgain = sentence.StartsWith("Try again", StringComparison.OrdinalIgnoreCase)
            || sentence.StartsWith("Then try again", StringComparison.OrdinalIgnoreCase);
        if (!tryAgain || sentence.Length > LongestFollowUp) return at;
        return end < 0 ? text.Length : end;
    }

    private static bool TooShort(string headline)
    {
        var tidy = Tidy(headline);
        return tidy.Length < ShortestHeadline || tidy.Split(' ').Length < FewestHeadlineWords;
    }

    /// <summary>The character at <paramref name="index"/> is part of the app's name, where it appears in the text.</summary>
    private static bool InName(string text, int index, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        for (var start = text.IndexOf(name, StringComparison.OrdinalIgnoreCase); start >= 0 && start <= index;
             start = text.IndexOf(name, start + 1, StringComparison.OrdinalIgnoreCase))
        {
            if (index < start + name.Length) return true;
        }
        return false;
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

    /// <summary>The headline of <paramref name="text"/>, a message about the app called <paramref name="name"/>.</summary>
    public static string HeadlineOf(string? text, string? name = null) => Split(text, name).Headline;

    /// <summary>
    /// What a note in the corner or a Windows notification says, with room for
    /// a line or two: the headline, and the details after it only when they're
    /// short (<see cref="ShortDetails"/>). A short message comes back as it is.
    /// </summary>
    public static string? Brief(string? text, string? name = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        var (headline, details) = Split(text, name);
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
