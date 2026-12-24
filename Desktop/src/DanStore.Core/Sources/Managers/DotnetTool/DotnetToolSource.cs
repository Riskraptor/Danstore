using DanStore.Core.Sources.Process;

namespace DanStore.Core.Sources.Managers.DotnetTool;

/// <summary>
/// .NET global tools (dotnet-ef, dotnetsay…): programs published as NuGet
/// packages and installed for the current user with "dotnet tool install -g".
/// Search and details use the dotnet tool's own search, so whatever feeds
/// the person has set up are honoured. Update checks ask nuget.org's
/// flat-container API for each installed tool (fast and cacheable, where
/// the command-line would start a process per tool), so a tool from a private
/// feed isn't checked for updates.
/// </summary>
public sealed class DotnetToolSource(IProcessRunner runner, ExecutableFinder finder, HttpClient http) : CommandLineSource(runner, finder)
{
    private const string FlatContainer = "https://api.nuget.org/v3-flatcontainer/";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

    public override string Id => "dotnet-tool";
    public override string Name => "dotnet tool";
    public override string About => "Command-line tools for .NET developers, from nuget.org.";
    public override SourceCapabilities Capabilities =>
        SourceCapabilities.Search | SourceCapabilities.ListInstalled | SourceCapabilities.ListUpdates | SourceCapabilities.Details |
        SourceCapabilities.Install | SourceCapabilities.Update | SourceCapabilities.Uninstall | SourceCapabilities.ChooseVersion;

    public override bool RunsOn(OsKind os) => true;

    protected override IReadOnlyList<string> ToolNames => ["dotnet"];

    /// <summary>Where the .NET installers and dotnet-install put it. A folder whose variable or home isn't set on this OS is skipped.</summary>
    protected override IReadOnlyList<string> ExtraFolders =>
        [@"%LOCALAPPDATA%\Microsoft\dotnet", @"%ProgramFiles%\dotnet", "~/.dotnet", "/usr/local/share/dotnet", "/usr/share/dotnet", "/usr/lib/dotnet"];

    protected override string GetItUrl => "https://dotnet.microsoft.com/download";

    /// <summary>English output (the failure messages are matched in English), and none of the first-run welcome text.</summary>
    protected override IReadOnlyDictionary<string, string>? ToolEnvironment { get; } = new Dictionary<string, string>
    {
        ["DOTNET_CLI_UI_LANGUAGE"] = "en",
        ["DOTNET_NOLOGO"] = "1",
        ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
        ["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1",
    };

    public override async Task<IReadOnlyList<PackageInfo>> SearchAsync(string query, CancellationToken ct)
    {
        // A leading "-" would be read as an option.
        var words = SafeText.Query(query).TrimStart('-', ' ');
        if (words.Length == 0) return [];
        var result = await RunToolAsync(["tool", "search", words, "--take", "20"], ct, TimeSpan.FromSeconds(40)).ConfigureAwait(false);
        return result is null ? [] : DotnetToolOutput.Search(result.Output, Ref);
    }

    public override async Task<IReadOnlyList<PackageInfo>> ListInstalledAsync(CancellationToken ct)
    {
        var result = await RunToolAsync(["tool", "list", "-g"], ct).ConfigureAwait(false);
        return result is { Succeeded: true } ? DotnetToolOutput.Installed(result.Output, Ref) : [];
    }

    public override async Task<IReadOnlyList<PackageUpdate>> ListUpdatesAsync(CancellationToken ct)
    {
        var installed = await ListInstalledAsync(ct).ConfigureAwait(false);
        using var turn = new SemaphoreSlim(4);
        var checks = installed.Select(async tool =>
        {
            await turn.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var newest = await NewestVersionAsync(tool.Id, ct).ConfigureAwait(false);
                return newest is not null && tool.Version is { } current && PackageVersion.IsNewer(newest, current)
                    ? new PackageUpdate(tool with { Version = newest }, current, newest)
                    : null;
            }
            finally
            {
                turn.Release();
            }
        });
        return (await Task.WhenAll(checks).ConfigureAwait(false)).OfType<PackageUpdate>().ToList();
    }

    /// <summary>The newest ordinary version nuget.org has, or null when it can't say (offline, or not on nuget.org).</summary>
    private async Task<string?> NewestVersionAsync(string id, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Wait);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{FlatContainer}{Uri.EscapeDataString(id.ToLowerInvariant())}/index.json");
            request.Headers.UserAgent.ParseAdd("DanStore");
            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode ? DotnetToolOutput.NewestVersion(await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false)) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            Log.Info($"dotnet tool: nuget.org didn't answer for {id}: {Log.Causes(ex)}");
            return null;
        }
    }

    public override async Task<PackageDetails?> GetDetailsAsync(string id, CancellationToken ct)
    {
        if (!SafeText.IsPackageId(id) || id.StartsWith('-')) return null;
        var result = await RunToolAsync(["tool", "search", id, "--detail", "--take", "10"], ct, TimeSpan.FromSeconds(40)).ConfigureAwait(false);
        return result is { Succeeded: true } ? DotnetToolOutput.Details(result.Output, id, Ref) : null;
    }

    protected override IReadOnlyList<string> OperationArguments(PackageOperation operation)
    {
        var verb = operation.Kind switch { OperationKind.Update => "update", OperationKind.Uninstall => "uninstall", _ => "install" };
        List<string> arguments = ["tool", verb, "-g", operation.Package.Id];
        if (operation.Version is { } version && operation.Kind != OperationKind.Uninstall) arguments.AddRange(["--version", version]);
        return arguments;
    }

    protected override string FailureMessage(PackageOperation operation, ProcessResult result) =>
        DotnetToolErrors.Describe(result.Output + result.Error, operation.DisplayName) ?? base.FailureMessage(operation, result);
}
