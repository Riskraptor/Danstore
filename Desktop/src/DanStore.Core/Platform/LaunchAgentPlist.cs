using System.Xml;
using System.Xml.Linq;

namespace DanStore.Core.Platform;

/// <summary>
/// macOS launch agents (~/Library/LaunchAgents/*.plist): how DanStore starts
/// at sign-in and once a day. The program and its arguments are separate
/// strings in the file, never one command line a shell would read.
/// </summary>
public static class LaunchAgentPlist
{
    private const string DocType = "<!DOCTYPE plist PUBLIC \"-//Apple//DTD PLIST 1.0//EN\" \"http://www.apple.com/DTDs/PropertyList-1.0.dtd\">";

    /// <param name="label">The agent's unique name, reverse-DNS style.</param>
    /// <param name="everySeconds">Run again this often while signed in (as well as at sign-in), or never.</param>
    public static string Build(string label, string program, IReadOnlyList<string> arguments, int? everySeconds = null)
    {
        var dict = new XElement("dict",
            new XElement("key", "Label"), new XElement("string", label),
            new XElement("key", "ProgramArguments"),
            new XElement("array", new[] { program }.Concat(arguments).Select(a => new XElement("string", a))),
            new XElement("key", "RunAtLoad"), new XElement("true"),
            // Only in the signed-in desktop session: DanStore shows notifications there.
            new XElement("key", "LimitLoadToSessionType"), new XElement("string", "Aqua"),
            new XElement("key", "ProcessType"), new XElement("string", "Background"));
        if (everySeconds is > 0) dict.Add(new XElement("key", "StartInterval"), new XElement("integer", everySeconds.Value));
        var plist = new XElement("plist", new XAttribute("version", "1.0"), dict);
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + DocType + "\n" + plist + "\n";
    }

    /// <summary>The program and arguments a launch agent runs, or null when the file has none (or isn't one).</summary>
    public static (string Program, string[] Arguments)? ReadProgram(string xml)
    {
        XDocument document;
        try
        {
            // The DOCTYPE names Apple's DTD, which is never fetched.
            document = XDocument.Load(XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreWhitespace = true }));
        }
        catch (XmlException)
        {
            return null;
        }
        var dict = document.Root?.Element("dict");
        var key = dict?.Elements("key").FirstOrDefault(k => k.Value == "ProgramArguments");
        // A key's value is the element right after it.
        if (key?.ElementsAfterSelf().FirstOrDefault() is not { Name.LocalName: "array" } array) return null;
        var values = array.Elements("string").Select(s => s.Value).ToList();
        return values.Count > 0 ? (values[0], values.Skip(1).ToArray()) : null;
    }
}
