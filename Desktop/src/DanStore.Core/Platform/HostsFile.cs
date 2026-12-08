using System.Net;
using System.Text;

namespace DanStore.Core.Platform;

/// <summary>
/// Reads and edits the Windows hosts file, where tweaking and "privacy"
/// tools often point Microsoft's Store and update servers at nowhere.
/// DanStore only ever touches the entries for the servers it needs.
/// </summary>
public static class HostsFile
{
    /// <summary>The servers DanStore can't work without.</summary>
    public static IReadOnlyList<string> StoreHosts { get; } =
    [
        "displaycatalog.mp.microsoft.com",
        "fe3cr.delivery.mp.microsoft.com",
        "tlu.dl.delivery.mp.microsoft.com",
        "dl.delivery.mp.microsoft.com",
        "storeedgefd.dsx.mp.microsoft.com",
    ];

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");

    /// <summary>The hosts (of <paramref name="hosts"/>) the file points somewhere, with the address it gives them.</summary>
    public static IReadOnlyList<(string Host, string Address)> FindEntries(string content, IEnumerable<string> hosts)
    {
        var wanted = new HashSet<string>(hosts, StringComparer.OrdinalIgnoreCase);
        var found = new List<(string, string)>();
        foreach (var line in content.Split('\n'))
        {
            if (Parse(line) is not { } entry) continue;
            foreach (var name in entry.Names)
            {
                if (wanted.Contains(name)) found.Add((name, entry.Address));
            }
        }
        return found;
    }

    /// <summary>
    /// The same file with every entry for those hosts taken out (lines that
    /// list other names too keep those). Null when nothing needed changing.
    /// </summary>
    public static string? Unblock(string content, IEnumerable<string> hosts)
    {
        var wanted = new HashSet<string>(hosts, StringComparer.OrdinalIgnoreCase);
        var newline = content.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = content.Replace("\r\n", "\n").Split('\n');
        var output = new StringBuilder(content.Length);
        var changed = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (Parse(line) is { } entry && entry.Names.Any(n => wanted.Contains(n)))
            {
                changed = true;
                var keep = entry.Names.Where(n => !wanted.Contains(n)).ToList();
                output.Append("# Unblocked by DanStore: ").Append(line.Trim());
                if (keep.Count > 0) output.Append(newline).Append(entry.Address).Append(' ').Append(string.Join(' ', keep)).Append(entry.Comment);
            }
            else
            {
                output.Append(line);
            }
            if (i < lines.Length - 1) output.Append(newline);
        }
        return changed ? output.ToString() : null;
    }

    /// <summary>True for addresses that lead nowhere: what blocking tools use.</summary>
    public static bool IsSinkhole(IPAddress address) =>
        address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || IPAddress.IsLoopback(address)
        || address.Equals(IPAddress.Broadcast) || address.Equals(IPAddress.None);

    private sealed record Entry(string Address, List<string> Names, string Comment);

    private static Entry? Parse(string line)
    {
        var comment = "";
        var hash = line.IndexOf('#');
        if (hash >= 0)
        {
            comment = " " + line[hash..].TrimEnd();
            line = line[..hash];
        }
        var parts = line.Split([' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !IPAddress.TryParse(parts[0], out _)) return null;
        return new Entry(parts[0], parts[1..].ToList(), comment);
    }
}
