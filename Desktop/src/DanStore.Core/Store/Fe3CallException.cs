using System.Text;
using System.Xml;

namespace DanStore.Core.Store;

/// <summary>How a Windows Update request went wrong.</summary>
internal enum Fe3Problem
{
    /// <summary>The service answered with an HTTP error, usually with a SOAP fault that says why.</summary>
    Refused,
    /// <summary>It answered "OK" with something DanStore couldn't use.</summary>
    BadReply,
    /// <summary>It didn't answer in time.</summary>
    TimedOut,
    /// <summary>No connection could be made, or it dropped.</summary>
    Unreachable,
}

/// <summary>
/// One failed Windows Update request, with what's needed to look into it
/// later: which call it was, the HTTP status, the SOAP fault or the start of
/// the reply, and the request IDs both sides logged. Its message is for the
/// log; people see <see cref="UserMessage"/>.
/// </summary>
internal sealed class Fe3CallException : Exception
{
    /// <summary>How much of a reply that isn't a SOAP fault goes into the log.</summary>
    internal const int ExcerptLength = 400;

    private Fe3CallException(string call, Fe3Problem problem, int? status, string detail, string ids, Exception? inner)
        : base($"{call}: {Summarize(detail, ids)}", inner)
    {
        Call = call;
        Problem = problem;
        Status = status;
        Detail = detail;
        Ids = ids;
    }

    private static string Summarize(string detail, string ids) => ids.Length > 0 ? $"{detail} [{ids}]" : detail;

    /// <summary>The detail and the IDs, as one line for the log.</summary>
    public string Summary => Summarize(Detail, Ids);

    /// <summary>The SOAP call, named as Windows Update names it ("GetCookie", "SyncUpdates", "GetExtendedUpdateInfo2").</summary>
    public string Call { get; }

    public Fe3Problem Problem { get; }

    /// <summary>The HTTP status of the reply, when there was one and it was an error.</summary>
    public int? Status { get; }

    /// <summary>What happened, for the log: the status and fault, the start of the reply, or the wait that ran out.</summary>
    public string Detail { get; }

    /// <summary>The request and correlation IDs (MS-CV and friends), for matching the failure with Microsoft's side.</summary>
    public string Ids { get; }

    /// <summary>
    /// Whether a fresh session and another try could help. A bad request
    /// (400) is included: the service answered valid requests with it while
    /// it was degraded, and a malformed one gets a 500 with a fault instead.
    /// </summary>
    public bool IsRetryable => Problem != Fe3Problem.Refused || Status is 400 or 408 or 429 or >= 500;

    public static Fe3CallException Refused(string call, int status, string? reasonPhrase, string? body, string ids) =>
        new(call, Fe3Problem.Refused, status,
            $"HTTP {status}{(string.IsNullOrWhiteSpace(reasonPhrase) ? "" : " " + reasonPhrase)}, {DescribeReply(body)}", ids, null);

    public static Fe3CallException BadReply(string call, string what, string? body, string ids, Exception? inner = null) =>
        new(call, Fe3Problem.BadReply, null, $"{what}; {DescribeReply(body)}", ids, inner);

    public static Fe3CallException TimedOut(string call, string what, string ids, Exception? inner) =>
        new(call, Fe3Problem.TimedOut, null, what, ids, inner);

    public static Fe3CallException Unreachable(string call, HttpRequestException ex, string ids) =>
        new(call, Fe3Problem.Unreachable, null, $"couldn't connect ({Messages(ex)})", ids, ex);

    /// <summary>A plain sentence for the person using DanStore: no codes, no jargon.</summary>
    public string UserMessage(bool retried)
    {
        var again = retried ? " DanStore tried again; please try once more in a minute." : " Please try again in a minute.";
        return Problem switch
        {
            Fe3Problem.TimedOut => "Microsoft's update service took too long to answer." + again,
            Fe3Problem.Unreachable => "DanStore couldn't connect to Microsoft's update service. Check your internet connection, then try again.",
            _ => "Microsoft's update service didn't answer properly." + again,
        };
    }

    /// <summary>The SOAP fault in a reply, or the start of what it said.</summary>
    internal static string DescribeReply(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "empty reply";
        XmlDocument? doc = null;
        try { doc = Fe3UpdateParser.LoadXml(body); }
        catch (XmlException) { }
        if (doc is not null && DescribeFault(doc) is { } fault) return fault;
        // In an envelope, the body is what matters; the headers are the same every time.
        var text = doc is not null && First(doc.DocumentElement, "Body") is { HasChildNodes: true } soapBody ? soapBody.InnerXml : body;
        return $"reply \"{Excerpt(text, ExcerptLength)}\"";
    }

    /// <summary>
    /// "fault InvalidCookie "Fault occurred InvalidCookie", fault ID …": the
    /// service's own error code when the fault has one (in its detail),
    /// otherwise the most specific SOAP code.
    /// </summary>
    internal static string? DescribeFault(XmlDocument doc)
    {
        if (First(doc.DocumentElement, "Fault") is not { } fault) return null;
        var code = Text(First(fault, "ErrorCode"));
        if (code is null && First(fault, "Code") is { } codes)
        {
            foreach (var value in All(codes, "Value"))
            {
                if (Text(value) is { } v) code = v; // the last is the most specific (a subcode)
            }
        }
        var reason = Text(First(fault, "Text")) ?? Text(First(fault, "faultstring"));
        var id = First(fault, "Detail") is { } detail ? Text(First(detail, "ID")) : null;
        var sb = new StringBuilder("fault ").Append(code ?? "(no code)");
        if (reason is not null) sb.Append(" \"").Append(Excerpt(reason, 200)).Append('"');
        if (id is not null) sb.Append(", fault ID ").Append(id);
        return sb.ToString();
    }

    internal static string Excerpt(string text, int max)
    {
        var sb = new StringBuilder(Math.Min(text.Length, max + 1));
        var space = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                space = sb.Length > 0;
                continue;
            }
            if (sb.Length + (space ? 1 : 0) >= max) return sb.Append('…').ToString();
            if (space) sb.Append(' ');
            space = false;
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string Messages(Exception ex)
    {
        var parts = new List<string>();
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            if (!string.IsNullOrWhiteSpace(e.Message) && !parts.Contains(e.Message)) parts.Add(e.Message.Trim());
        }
        return string.Join(" ", parts);
    }

    private static string? Text(XmlElement? element) =>
        element is null || string.IsNullOrWhiteSpace(element.InnerText) ? null : element.InnerText.Trim();

    private static XmlElement? First(XmlElement? root, string localName) => All(root, localName).FirstOrDefault();

    private static IEnumerable<XmlElement> All(XmlElement? root, string localName)
    {
        if (root is null) yield break;
        foreach (XmlNode node in root.GetElementsByTagName("*"))
        {
            if (node is XmlElement e && e.LocalName == localName) yield return e;
        }
    }
}
