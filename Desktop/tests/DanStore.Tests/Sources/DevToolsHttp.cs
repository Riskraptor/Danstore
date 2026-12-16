using System.Collections.Concurrent;
using System.Net;

namespace DanStore.Tests.Sources;

/// <summary>
/// Stands in for the internet in the pip, Cargo and .NET tool tests: answers
/// each web address from recorded text and remembers what was asked.
/// </summary>
internal sealed class DevToolsHttp : HttpMessageHandler
{
    private readonly List<(string Part, HttpStatusCode Status, string Body)> _answers = [];

    public ConcurrentQueue<string> Requests { get; } = new();
    public ConcurrentQueue<string> UserAgents { get; } = new();

    /// <summary>Answers any address that contains this text.</summary>
    public DevToolsHttp On(string part, string body, HttpStatusCode status = HttpStatusCode.OK)
    {
        _answers.Add((part, status, body));
        return this;
    }

    public HttpClient Client => new(this);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var address = request.RequestUri!.AbsoluteUri;
        Requests.Enqueue(address);
        UserAgents.Enqueue(request.Headers.UserAgent.ToString());
        for (var i = _answers.Count - 1; i >= 0; i--)
        {
            if (!address.Contains(_answers[i].Part, StringComparison.Ordinal)) continue;
            return Task.FromResult(new HttpResponseMessage(_answers[i].Status) { Content = new StringContent(_answers[i].Body) });
        }
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("") });
    }

    public static string Fixture(string folder, string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Sources", folder, name));
}
