using DanStore.App.Services;
using DanStore.Core.Sources;
using DanStore.Core.Sources.Catalog;

namespace DanStore.UiTests;

/// <summary>
/// What DanStore knows about the other sources. On the owner's PC, "Update
/// all" ran 14 winget updates; the check after each one waited behind the
/// next install, timed out, and the winget updates vanished from the list.
/// A source that doesn't answer now keeps what it said before.
/// </summary>
public sealed class SourceStateTests
{
    private sealed class Named(string id) : PackageSource
    {
        public override string Id => id;
        public override string Name => id;
        public override string About => "";
        public override SourceCapabilities Capabilities => SourceCapabilities.ListUpdates;
        public override bool RunsOn(OsKind os) => true;
        public override Task<SourceStatus> DetectAsync(CancellationToken ct) => Task.FromResult(new SourceStatus { Found = true });
    }

    private static SourceState State() =>
        // Package jobs always "waiting": the follow-up check never runs, so only what the test does changes the state.
        new(new SourceHub(new SourceRegistry([], OsKind.Windows), null!), a => a(), packageJobsWaiting: () => true);

    private static PackageUpdate Update(string source, string id, string from, string to) =>
        new(new PackageInfo { Ref = new(source, id), Name = id, Version = to }, from, to);

    private static readonly IPackageSource Winget = new Named("winget");
    private static readonly IPackageSource Scoop = new Named("scoop");

    [Fact]
    public void A_source_that_didnt_answer_keeps_its_updates_and_the_others_are_replaced()
    {
        var state = State();
        state.Merge(new([], []), new([Update("winget", "Git.Git", "2.55", "2.56"), Update("scoop", "main/jq", "1.7", "1.8")], []));
        Assert.Equal(2, state.Updates.Count);

        // winget is busy installing and doesn't answer; Scoop answers with nothing new.
        state.Merge(new([], [Winget]), new([], [Winget]));

        Assert.Equal(["Git.Git"], state.Updates.Select(u => u.Package.Id));
        Assert.Equal(["winget"], state.Unanswered);
    }

    [Fact]
    public void A_finished_update_is_no_longer_offered_and_is_installed_at_the_new_version()
    {
        var state = State();
        state.Merge(new([], []), new([Update("winget", "Google.Antigravity", "2.35.2", "2.41.1")], []));
        Assert.Equal("2.35.2", state.InstalledVersion(new("winget", "Google.Antigravity")));

        state.Applied(new("winget", "Google.Antigravity"), OperationKind.Update, succeeded: true);

        Assert.Empty(state.Updates);
        Assert.Equal("2.41.1", state.InstalledVersion(new("winget", "Google.Antigravity")));
    }

    [Fact]
    public void A_failed_update_stays_offered()
    {
        var state = State();
        state.Merge(new([], []), new([Update("winget", "Docker.DockerDesktop", "4.102.0", "4.103.0")], []));
        state.Applied(new("winget", "Docker.DockerDesktop"), OperationKind.Update, succeeded: false);
        Assert.Single(state.Updates);
    }

    [Fact]
    public void An_uninstalled_package_is_gone()
    {
        var state = State();
        state.Merge(new([new PackageInfo { Ref = new("scoop", "main/jq"), Name = "jq", Version = "1.8" }], []), new([], []));
        state.Applied(new("scoop", "main/jq"), OperationKind.Uninstall, succeeded: true);
        Assert.False(state.IsInstalled(new("scoop", "main/jq")));
    }

    [Fact]
    public void Scoop_answering_doesnt_bring_back_what_it_removed()
    {
        var state = State();
        state.Merge(new([], []), new([Update("scoop", "main/jq", "1.7", "1.8")], []));
        state.Merge(new([], []), new([], []));
        Assert.Empty(state.Updates);
        _ = Scoop;
    }

    [Fact]
    public void An_update_the_source_had_nothing_to_install_for_isnt_offered_again()
    {
        var state = State();
        var antigravity = Update("winget", "Google.Antigravity", "2.35.2", "2.41.1");
        state.Merge(new([], []), new([antigravity], []));
        state.Applied(new("winget", "Google.Antigravity"), OperationKind.Update, succeeded: true, nothingChanged: true);
        Assert.Empty(state.Updates);

        // winget lists it again on the next check: it stays held (until a newer version comes).
        state.Merge(new([], []), new([antigravity], []));
        Assert.Empty(state.Updates);
        state.Merge(new([], []), new([Update("winget", "Google.Antigravity", "2.35.2", "2.42.0")], []));
        Assert.Single(state.Updates);
    }
}
