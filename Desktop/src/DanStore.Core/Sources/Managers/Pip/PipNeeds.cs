using System.Text.Json;
using System.Text.RegularExpressions;

namespace DanStore.Core.Sources.Managers.Pip;

/// <summary>One installed package's rule about another: "spacy" needs "srsly" to be "&lt;3.0.0,&gt;=2.5.3".</summary>
/// <param name="By">The package that has the rule.</param>
/// <param name="Package">The package it's about, as pip compares names (see <see cref="PipNeeds.Key"/>).</param>
/// <param name="Versions">The versions it allows.</param>
public sealed record PipNeed(string By, string Package, string Versions);

/// <summary>
/// Which new versions the packages already installed don't allow. pip changes
/// one package without looking at what the others need, and only says afterwards
/// that some of them no longer work; so DanStore asks first, with the same
/// Python and pip's own rules for comparing versions.
/// </summary>
public static partial class PipNeeds
{
    /// <summary>
    /// Run as "python -c": given "name==version" for each new version, prints
    /// the rules of installed packages that those versions break, as JSON.
    /// Only reads. (The first line keeps it from importing a file that happens
    /// to be in the folder DanStore runs in.)
    /// </summary>
    internal static readonly string Script = """
        import sys
        sys.path[:] = [p for p in sys.path if p]
        import json
        from importlib import metadata
        from pip._vendor.packaging.requirements import Requirement
        from pip._vendor.packaging.utils import canonicalize_name
        new = {}
        for a in sys.argv[1:]:
            n, v = a.split('==', 1)
            new[canonicalize_name(n)] = v
        broken, seen = [], set()
        for d in metadata.distributions():
            by = d.metadata['Name']
            if not by or canonicalize_name(by) in seen:
                continue
            seen.add(canonicalize_name(by))
            for line in d.requires or []:
                try:
                    r = Requirement(line)
                    n = canonicalize_name(r.name)
                    if n not in new or n == canonicalize_name(by) or r.url:
                        continue
                    if r.marker and not r.marker.evaluate({'extra': ''}):
                        continue
                    if not r.specifier.contains(new[n], prereleases=True):
                        broken.append({'by': by, 'package': n, 'versions': str(r.specifier)})
                except Exception:
                    pass
        print(json.dumps(broken))
        """.ReplaceLineEndings("\n");

    [GeneratedRegex("[-_.]+")]
    private static partial Regex Separators();

    /// <summary>A name the way pip compares it: "Smart_Open" and "smart-open" are one package.</summary>
    public static string Key(string name) => Separators().Replace(name, "-").ToLowerInvariant();

    /// <summary>What the script printed, or null when it isn't an answer (then nothing is known).</summary>
    public static IReadOnlyList<PipNeed>? Parse(string output)
    {
        if (Array(output) is not { } entries) return null;
        return entries.Select(e => (By: PipOutput.Text(e, "by"), Package: PipOutput.Text(e, "package"), Versions: PipOutput.Text(e, "versions")))
            .Where(e => e.By is not null && e.Package is not null)
            .Select(e => new PipNeed(e.By!, e.Package!, e.Versions ?? ""))
            .ToList();
    }

    private static List<JsonElement>? Array(string output)
    {
        var start = output.IndexOf('[');
        if (start < 0) return null;
        try
        {
            using var document = JsonDocument.Parse(output[start..]);
            return document.RootElement.EnumerateArray().Select(e => e.Clone()).ToList();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>"spacy needs srsly &lt;3.0.0,&gt;=2.5.3", for a message; two at most, then how many more.</summary>
    public static string Describe(IReadOnlyList<PipNeed> needs)
    {
        var said = needs.Take(2).Select(n => $"{n.By} needs {n.Package} {n.Versions}").ToList();
        if (needs.Count > 2) said.Add($"{needs.Count - 2} more like that");
        return string.Join(", and ", said);
    }
}
