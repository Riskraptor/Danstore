using DanStore.Core.Sources;

namespace DanStore.Tests.Sources;

/// <summary>
/// One search box over every source: the same app from several sources is
/// one result, the closest match comes first, and a slow or broken source
/// never holds up or spoils the rest.
/// </summary>
public sealed class UnifiedSearchTests
{
    private sealed class ListSource(string id, OsKind os = OsKind.Windows, bool found = true, TimeSpan? delay = null, bool throws = false, params (string Id, string Name, string Version)[] packages) : PackageSource
    {
        public override string Id => id;
        public override string Name => id;
        public override string About => "test source";
        public override SourceCapabilities Capabilities => SourceCapabilities.Search;
        public override bool RunsOn(OsKind kind) => kind == os;
        public override Task<SourceStatus> DetectAsync(CancellationToken ct) => Task.FromResult(found ? new SourceStatus { Found = true } : SourceStatus.Missing("not here"));

        public int Searches { get; private set; }

        public override async Task<IReadOnlyList<PackageInfo>> SearchAsync(string query, CancellationToken ct)
        {
            Searches++;
            if (delay is { } d) await Task.Delay(d, ct);
            if (throws) throw new InvalidOperationException("broken");
            return packages.Select(p => new PackageInfo { Ref = Ref(p.Id), Name = p.Name, Version = p.Version }).ToList();
        }
    }

    [Fact]
    public async Task The_same_app_from_several_sources_is_one_result_with_every_way_to_get_it()
    {
        var registry = new SourceRegistry(
        [
            new ListSource("chocolatey", packages: [("vscode", "Visual Studio Code", "1.95.0")]),
            new ListSource("winget", packages: [("Microsoft.VisualStudioCode", "Visual Studio Code", "1.96.0")]),
            new ListSource("scoop", packages: [("extras/vscode", "visual-studio-code", "1.96.0")]),
        ], OsKind.Windows);
        var results = await new UnifiedSearch(registry).SearchAsync("visual studio code", default);

        var hit = Assert.Single(results.Hits);
        Assert.Equal(["winget", "scoop", "chocolatey"], hit.Offers.Select(o => o.Source));
        Assert.Equal("winget", hit.Best.Source);
        Assert.Empty(results.Unanswered);
    }

    [Fact]
    public async Task Exact_matches_come_first_the_app_sources_before_developer_tools()
    {
        var registry = new SourceRegistry(
        [
            new ListSource("npm", packages: [("vlc-remote", "vlc-remote", "1.0"), ("vlc", "vlc", "0.1")]),
            new ListSource("winget", packages: [("VideoLAN.VLC", "VLC media player", "3.0.21")]),
        ], OsKind.Windows);
        var results = await new UnifiedSearch(registry).SearchAsync("vlc", default);

        // The winget id ends in "VLC", so both are exact; winget is an app source, npm a developer one.
        Assert.Equal(["VLC media player", "vlc", "vlc-remote"], results.Hits.Select(h => h.Name));
    }

    [Fact]
    public async Task A_slow_source_is_left_out_and_named_instead_of_holding_the_rest()
    {
        var registry = new SourceRegistry(
        [
            new ListSource("winget", packages: [("Git.Git", "Git", "2.47")]),
            new ListSource("scoop", delay: TimeSpan.FromSeconds(30), packages: [("main/git", "git", "2.47")]),
        ], OsKind.Windows);
        var search = new UnifiedSearch(registry) { PerSourceTimeout = TimeSpan.FromMilliseconds(200) };
        var started = DateTime.UtcNow;
        var results = await search.SearchAsync("git", default);

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
        Assert.Equal(["winget"], results.Hits.SelectMany(h => h.Offers).Select(o => o.Source));
        Assert.Equal(["scoop"], results.Unanswered);
    }

    [Fact]
    public async Task A_broken_source_is_left_out()
    {
        var registry = new SourceRegistry([new ListSource("winget", packages: [("Git.Git", "Git", "2.47")]), new ListSource("pip", throws: true)], OsKind.Windows);
        var results = await new UnifiedSearch(registry).SearchAsync("git", default);
        Assert.Single(results.Hits);
        Assert.Equal(["pip"], results.Unanswered);
    }

    [Fact]
    public async Task Sources_for_another_OS_turned_off_or_not_installed_are_never_asked()
    {
        var linuxOnly = new ListSource("flatpak", os: OsKind.Linux, packages: [("org.videolan.VLC", "VLC", "3")]);
        var missing = new ListSource("chocolatey", found: false, packages: [("vlc", "VLC", "3")]);
        var turnedOff = new ListSource("scoop", packages: [("extras/vlc", "VLC", "3")]);
        var on = new ListSource("winget", packages: [("VideoLAN.VLC", "VLC", "3")]);
        var registry = new SourceRegistry([linuxOnly, missing, turnedOff, on], OsKind.Windows, enabled: id => id != "scoop");
        var results = await new UnifiedSearch(registry).SearchAsync("vlc", default);

        Assert.Equal(["winget"], results.Hits.SelectMany(h => h.Offers).Select(o => o.Source));
        Assert.Equal(0, linuxOnly.Searches + missing.Searches + turnedOff.Searches);
    }

    [Fact]
    public async Task A_one_letter_search_asks_nobody()
    {
        var source = new ListSource("winget", packages: [("x", "x", "1")]);
        var results = await new UnifiedSearch(new SourceRegistry([source], OsKind.Windows)).SearchAsync("x", default);
        Assert.Empty(results.Hits);
        Assert.Equal(0, source.Searches);
    }

    [Fact]
    public void Two_sources_with_the_same_id_are_a_mistake() =>
        Assert.Throws<ArgumentException>(() => new SourceRegistry([new ListSource("winget"), new ListSource("WinGet")], OsKind.Windows));
}
