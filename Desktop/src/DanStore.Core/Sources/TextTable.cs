namespace DanStore.Core.Sources;

/// <summary>
/// Reads the column tables command-line tools print (winget, dotnet tool):
///
///   Name        Id             Version
///   --------------------------------------
///   PowerToys   Microsoft.Pow… 0.102.0
///
/// Columns are found from where each header word starts, so the reading
/// doesn't depend on the header's language. A two-word header over short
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
    /// Where each header word starts. A header word that the rows run
    /// straight across (two words of one header, like "Match Type") isn't
    /// a column of its own.
    /// </summary>
    private static List<int> ColumnStarts(string header, List<string> body)
    {
        var starts = new List<int>();
        for (var i = 0; i < header.Length; i++)
        {
            if (header[i] != ' ' && (i == 0 || header[i - 1] == ' ')) starts.Add(i);
        }
        if (body.Count == 0) return starts;
        return starts.Where((start, index) => index == 0 || IsBoundary(start, body)).ToList();
    }

    private static bool IsBoundary(int start, List<string> body)
    {
        var crossed = body.Count(line => start < line.Length && line[start - 1] != ' ' && line[start] != ' ');
        return crossed <= body.Count / 5;
    }

    private static string[] Cut(string line, List<int> starts)
    {
        var values = new string[starts.Count];
        for (var c = 0; c < starts.Count; c++)
        {
            var from = Math.Min(starts[c], line.Length);
            var to = c + 1 < starts.Count ? Math.Min(starts[c + 1], line.Length) : line.Length;
            values[c] = line[from..to].Trim();
        }
        return values;
    }
}
