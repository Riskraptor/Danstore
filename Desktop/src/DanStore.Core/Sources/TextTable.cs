namespace DanStore.Core.Sources;

/// <summary>
/// Reads the column tables command-line tools print (winget, dotnet tool):
///
///   Name        Id             Version
///   --------------------------------------
///   PowerToys   Microsoft.Pow… 0.102.0
///
/// Columns are found from where each header word starts, so the reading
/// doesn't depend on the header's language. Positions are counted the way
/// the tool pads them, in screen columns: Chinese, Japanese and Korean
/// characters take two, so a table in those languages (or a row with such
/// a name) lines up as it does on screen. A two-word header over short
/// values ("Installed Version" above "1.2") can look like two columns, so
/// tools with such headers (scoop status) are read word by word instead.
/// Anything before the header (progress spinners) and after the table (a
/// count line) is left out.
/// </summary>
public static class TextTable
{
    /// <summary>The table's rows, each with one value per column (trimmed, "" when empty).</summary>
    public static IReadOnlyList<string[]> Parse(string output)
    {
        var lines = output.Replace("\r\n", "\n").Split('\n').Select(StripCarriageReturns).ToList();
        var rule = lines.FindIndex(IsRule);
        if (rule <= 0) return [];
        var header = lines[rule - 1];
        var body = lines.Skip(rule + 1).TakeWhile(l => !string.IsNullOrWhiteSpace(l)).ToList();
        var starts = ColumnStarts(header, body);
        if (starts.Count == 0) return [];
        return body.Select(line => Cut(line, starts)).ToList();
    }

    /// <summary>A line of dashes under the header.</summary>
    private static bool IsRule(string line)
    {
        var trimmed = line.Trim();
        return trimmed.Length >= 5 && trimmed.All(c => c is '-' or '─' or ' ');
    }

    /// <summary>A spinner writes "\r-\r\\" before the table: only what follows the last carriage return shows.</summary>
    private static string StripCarriageReturns(string line)
    {
        var last = line.LastIndexOf('\r');
        return last >= 0 ? line[(last + 1)..] : line;
    }

    /// <summary>
    /// Where each header word starts, in screen columns. A word after two or
    /// more spaces is a column for certain: the tool padded the one before
    /// it. A word after one space may be the second word of one header
    /// ("Package Id", "Match Type"): it's a column only if the rows don't
    /// run straight across it. A line that runs across a certain column
    /// isn't a row ("2 upgrades available." under a short table) and has no
    /// say in that.
    /// </summary>
    private static List<int> ColumnStarts(string header, List<string> body)
    {
        var starts = new List<(int Start, bool Padded)>();
        var column = 0;
        var spaces = 2;
        foreach (var c in header)
        {
            if (c != ' ' && spaces > 0) starts.Add((column, spaces >= 2));
            spaces = c == ' ' ? spaces + 1 : 0;
            column += Width(c);
        }
        var certain = starts.Skip(1).Where(s => s.Padded).Select(s => s.Start).ToList();
        var rows = body.Where(line => !certain.Any(start => Crosses(line, start))).ToList();
        return starts.Where((s, index) => index == 0 || s.Padded || IsBoundary(s.Start, rows)).Select(s => s.Start).ToList();
    }

    private static bool IsBoundary(int start, List<string> rows) =>
        rows.Count(line => Crosses(line, start)) <= rows.Count / 5;

    /// <summary>Whether the line's text runs on across this screen column.</summary>
    private static bool Crosses(string line, int start) => CharAt(line, start - 1) != ' ' && CharAt(line, start) != ' ';

    private static string[] Cut(string line, List<int> starts)
    {
        var values = new string[starts.Count];
        for (var c = 0; c < starts.Count; c++)
        {
            var from = IndexAt(line, starts[c]);
            var to = c + 1 < starts.Count ? IndexAt(line, starts[c + 1]) : line.Length;
            values[c] = from < to ? line[from..to].Trim() : "";
        }
        return values;
    }

    /// <summary>The character shown at a screen column (' ' past the end).</summary>
    private static char CharAt(string line, int column)
    {
        if (column < 0) return ' ';
        var position = 0;
        foreach (var c in line)
        {
            var width = Width(c);
            if (column < position + width) return c;
            position += width;
        }
        return ' ';
    }

    /// <summary>The index of the first character at or after a screen column.</summary>
    private static int IndexAt(string line, int column)
    {
        var position = 0;
        for (var i = 0; i < line.Length; i++)
        {
            if (position >= column) return i;
            position += Width(line[i]);
        }
        return line.Length;
    }

    /// <summary>
    /// Screen columns a character takes: two for East Asian wide and
    /// full-width characters (and characters outside the basic plane, whose
    /// first half counts for both), none for a second half.
    /// </summary>
    internal static int Width(char c) => c switch
    {
        _ when char.IsLowSurrogate(c) => 0,
        _ when char.IsHighSurrogate(c) => 2,
        >= 'ᄀ' and <= 'ᅟ' => 2,
        >= '⺀' and <= '〾' => 2,
        >= 'ぁ' and <= '㏿' => 2,
        >= '㐀' and <= '䶿' => 2,
        >= '一' and <= '鿿' => 2,
        >= 'ꀀ' and <= '꓏' => 2,
        >= '가' and <= '힣' => 2,
        >= '豈' and <= '﫿' => 2,
        >= '︰' and <= '﹏' => 2,
        >= '＀' and <= '｠' => 2,
        >= '￠' and <= '￦' => 2,
        _ => 1,
    };
}
