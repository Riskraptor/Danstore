using System.Net;
using DanStore.Core.Sources;
using DanStore.Core.Sources.Managers.Pip;

namespace DanStore.Tests.Sources;

/// <summary>
/// pip: installed and outdated lists in pip's JSON layout, search and details
/// from PyPI's JSON (captured for requests), and the commands DanStore gives
/// "python -m pip".
/// </summary>
public sealed class PipSourceTests
{
    private const string PipVersion = "pip 25.0.1 from /usr/lib/python3/dist-packages/pip (python 3.12)";
    private static string Fixture(string name) => DevToolsHttp.Fixture("pip", name);

    private static (PipSource Source, FakeProcessRunner Runner, DevToolsHttp Http) Pip(OsKind os = OsKind.Linux, string python = "python3", Action<FakeProcessRunner>? answers = null, Action<DevToolsHttp>? web = null)
    {
        var runner = new FakeProcessRunner().On("-m pip --version", PipVersion);
        answers?.Invoke(runner);
        var http = new DevToolsHttp();
        web?.Invoke(http);
        return (new PipSource(runner, FakeProcessRunner.FinderWith(os, python), http.Client, os), runner, http);
    }

    [Fact]
    public async Task Search_looks_the_words_up_on_PyPI_as_package_names()
    {
        var (pip, _, http) = Pip(web: h => h.On("/pypi/requests/json", Fixture("project-requests.json")));
        var results = await pip.SearchAsync("requests", default);

        Assert.Single(results);
        Assert.Equal(new PackageRef("pip", "requests"), results[0].Ref);
        Assert.Equal("2.34.2", results[0].Version);
        Assert.Equal("Python HTTP for Humans.", results[0].Summary);
        Assert.Equal("https://pypi.org/project/requests/", results[0].Homepage);
        Assert.Equal("https://pypi.org/pypi/requests/json", http.Requests.Single());
        Assert.Equal("DanStore", http.UserAgents.Single());
    }

    [Fact]
    public void Several_words_are_tried_as_one_name_and_as_the_words_themselves()
    {
        Assert.Equal(["data-frame", "dataframe", "data", "frame"], PyPiClient.Candidates("data frame"));
        Assert.Equal(["flask"], PyPiClient.Candidates("flask"));
        Assert.Equal(["prefix"], PyPiClient.Candidates("--prefix"));
        Assert.Empty(PyPiClient.Candidates("  "));
    }

    [Fact]
    public async Task Search_finds_nothing_when_PyPI_has_no_such_name_or_cant_be_reached()
    {
        var (pip, _, _) = Pip();
        Assert.Empty(await pip.SearchAsync("zzqqxxnothingxx", default));

        var (offline, _, _) = Pip(web: h => h.On("pypi.org", "", HttpStatusCode.ServiceUnavailable));
        Assert.Empty(await offline.SearchAsync("requests", default));
    }

    [Fact]
    public async Task Installed_comes_from_pip_list_in_json()
    {
        var (pip, runner, _) = Pip(answers: r => r.On("-m pip list", Fixture("list.json")));
        var installed = await pip.ListInstalledAsync(default);

        Assert.Equal(["certifi", "pip", "requests", "Pillow"], installed.Select(p => p.Id));
        Assert.Equal("2.31.0", installed[2].Version);
        Assert.Equal("-m pip list --format=json --disable-pip-version-check", runner.Commands[^1]);
    }

    [Fact]
    public async Task Updates_have_the_installed_and_newest_version()
    {
        var (pip, runner, _) = Pip(answers: r => r.On("-m pip list --outdated", Fixture("list-outdated.json")));
        var updates = await pip.ListUpdatesAsync(default);

        Assert.Equal(["requests", "Pillow"], updates.Select(u => u.Package.Id));
        Assert.Equal(("2.31.0", "2.34.2"), (updates[0].InstalledVersion, updates[0].NewVersion));
        Assert.Contains("-m pip list --outdated --format=json --disable-pip-version-check", runner.Commands);
    }

    [Fact]
    public async Task A_warning_before_the_json_doesnt_hide_the_list()
    {
        var (pip, _, _) = Pip(answers: r => r.On("-m pip list", "WARNING: something odd\n" + Fixture("list.json")));
        Assert.Equal(4, (await pip.ListInstalledAsync(default)).Count);
    }

    [Fact]
    public async Task Details_come_from_the_PyPI_project_page()
    {
        var (pip, _, _) = Pip(web: h => h.On("/pypi/requests/json", Fixture("project-requests.json")));
        var details = await pip.GetDetailsAsync("requests", default);

        Assert.NotNull(details);
        Assert.Equal(("requests", "2.34.2"), (details.Package.Id, details.Package.Version));
        Assert.Equal("Apache-2.0", details.License);
        Assert.Equal("Python HTTP for Humans.", details.Description);
        Assert.Equal("the Python Package Index", details.DownloadsFrom);
        Assert.Null(await pip.GetDetailsAsync("zzqqxxnothingxx", default));
        Assert.Null(await pip.GetDetailsAsync("bad name/../x", default));
    }

    [Fact]
    public async Task A_pasted_in_licence_gives_way_to_the_classifier_and_the_size_and_links_are_read()
    {
        const string json = """
            {"info": {"name": "Example-Lib", "version": "1.0", "summary": "A library.", "author": "Someone",
              "license": "Permission is hereby granted, free of charge,\nto any person obtaining a copy of this software",
              "classifiers": ["License :: OSI Approved :: MIT License"], "keywords": "http, client web",
              "project_urls": {"Homepage": "https://example.org", "Release notes": "https://example.org/changes"}},
             "urls": [{"packagetype": "sdist", "size": 900}, {"packagetype": "bdist_wheel", "size": 1234}]}
            """;
        var (pip, _, _) = Pip(web: h => h.On("/pypi/Example-Lib/json", json));
        var details = await pip.GetDetailsAsync("Example-Lib", default);

        Assert.NotNull(details);
        Assert.Equal("MIT License", details.License);
        Assert.Equal(1234, details.Size);
        Assert.Equal("Someone", details.Package.Publisher);
        Assert.Equal("https://example.org", details.Package.Homepage);
        Assert.Equal("https://example.org/changes", details.ReleaseNotesUrl);
        Assert.Equal(["http", "client", "web"], details.Tags);
    }

    [Theory]
    [InlineData(OperationKind.Install, null, InstallScope.Default, "-m pip install requests --no-input --no-color --disable-pip-version-check --user")]
    [InlineData(OperationKind.Install, "2.31.0", InstallScope.Default, "-m pip install requests==2.31.0 --no-input --no-color --disable-pip-version-check --user")]
    [InlineData(OperationKind.Install, null, InstallScope.User, "-m pip install requests --no-input --no-color --disable-pip-version-check --user")]
    [InlineData(OperationKind.Install, null, InstallScope.Machine, "-m pip install requests --no-input --no-color --disable-pip-version-check")]
    [InlineData(OperationKind.Update, null, InstallScope.Default, "-m pip install --upgrade requests --no-input --no-color --disable-pip-version-check")]
    [InlineData(OperationKind.Update, "2.34.2", InstallScope.User, "-m pip install --upgrade requests==2.34.2 --no-input --no-color --disable-pip-version-check --user")]
    [InlineData(OperationKind.Uninstall, null, InstallScope.Default, "-m pip uninstall requests --yes --no-input --no-color --disable-pip-version-check")]
    public async Task Each_operation_runs_exactly_these_arguments(OperationKind kind, string? version, InstallScope scope, string expected)
    {
        var (pip, runner, _) = Pip(answers: r => r.On("-m pip install", "Successfully installed requests").On("-m pip uninstall", "Successfully uninstalled requests"));
        var result = await pip.RunAsync(new PackageOperation(kind, new("pip", "requests")) { Version = version, Scope = scope, Title = "Requests" }, null, default);

        Assert.True(result.Succeeded);
        Assert.Equal(expected, runner.Commands[^1]);
        Assert.DoesNotContain(runner.Commands, c => c.Contains("--break-system-packages"));
    }

    [Fact]
    public async Task A_system_managed_python_is_not_forced_open()
    {
        var (pip, runner, _) = Pip(answers: r => r.On("-m pip install", "", exitCode: 1, error: Fixture("externally-managed.txt")));
        var result = await pip.RunAsync(new PackageOperation(OperationKind.Install, new("pip", "requests")) { Title = "Requests" }, null, default);

        Assert.False(result.Succeeded);
        Assert.Equal("This computer's Python is managed by the system, so DanStore won't add Requests to it. Install Requests with your system's package manager, or use a Python of your own (from python.org, or a virtual environment).", result.Message);
        Assert.Single(runner.Commands, c => c.StartsWith("-m pip install", StringComparison.Ordinal));
        Assert.DoesNotContain(runner.Commands, c => c.Contains("--break-system-packages"));
    }

    [Theory]
    [InlineData("ERROR: No matching distribution found for requestz", "The Python Package Index doesn't have Requests (or that version of it). Check the name and try again.")]
    [InlineData("ERROR: Could not install packages due to an OSError: [WinError 5] Access is denied", "Python isn't allowed to change its folders, so Requests wasn't changed. Install it just for you, or run DanStore as administrator.")]
    [InlineData("ERROR: Can not perform a '--user' install. User site-packages are not visible in this virtualenv.", "This Python is in a virtual environment, which can't install just for you. Choose to install Requests for everyone on this PC instead.")]
    [InlineData("WARNING: Retrying (Retry(total=4)) after connection broken by 'NewConnectionError'\nMax retries exceeded with url", "pip couldn't reach the internet to get Requests. Check your connection and try again.")]
    [InlineData("OSError: [Errno 28] No space left on device", "There isn't enough free space for Requests. Free some space and try again.")]
    [InlineData("error: subprocess-exited-with-error\n× Building wheel for x failed", "pip couldn't build Requests on this computer. It may need developer tools that aren't installed. Details has what pip said.")]
    [InlineData("something unexpected", "pip couldn't install Requests. Details has what it said.")]
    public async Task A_failure_says_what_went_wrong_in_plain_words(string said, string message)
    {
        var (pip, _, _) = Pip(answers: r => r.On("-m pip install", "", exitCode: 1, error: said));
        var result = await pip.RunAsync(new PackageOperation(OperationKind.Install, new("pip", "requests")) { Title = "Requests" }, null, default);
        Assert.False(result.Succeeded);
        Assert.Equal(message, result.Message);
    }

    [Fact]
    public async Task An_unsafe_name_or_version_is_refused_before_anything_runs()
    {
        var (pip, runner, _) = Pip();
        var name = await pip.RunAsync(new PackageOperation(OperationKind.Install, new("pip", "requests; calc")), null, default);
        var version = await pip.RunAsync(new PackageOperation(OperationKind.Install, new("pip", "requests")) { Version = "1 --index-url x" }, null, default);
        Assert.False(name.Succeeded);
        Assert.False(version.Succeeded);
        Assert.DoesNotContain(runner.Commands, c => c.StartsWith("-m pip install", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(OsKind.Linux, "python3")]
    [InlineData(OsKind.Linux, "python")]
    [InlineData(OsKind.MacOS, "python3")]
    [InlineData(OsKind.Windows, "python.exe")]
    [InlineData(OsKind.Windows, "py.exe")]
    public async Task Python_is_found_by_the_names_each_system_uses_and_pip_asked_for_its_version(OsKind os, string python)
    {
        var (pip, runner, _) = Pip(os, python);
        var status = await pip.DetectAsync(default);

        Assert.True(status.Found);
        Assert.Equal("25.0.1", status.Version);
        Assert.Equal("-m pip --version", runner.Commands[0]);
        Assert.True(pip.RunsOn(os));
    }

    [Fact]
    public async Task Python3_is_preferred_over_python_on_Linux_and_python_over_the_py_launcher_on_Windows()
    {
        var linux = new PipSource(new FakeProcessRunner().On("-m pip --version", PipVersion), FakeProcessRunner.FinderWith(OsKind.Linux, "python", "python3"), new DevToolsHttp().Client, OsKind.Linux);
        Assert.EndsWith("python3", (await linux.DetectAsync(default)).Path);
        var windows = new PipSource(new FakeProcessRunner().On("-m pip --version", PipVersion), FakeProcessRunner.FinderWith(OsKind.Windows, "py.exe", "python.exe"), new DevToolsHttp().Client, OsKind.Windows);
        Assert.EndsWith("python.exe", (await windows.DetectAsync(default)).Path);
    }

    [Fact]
    public async Task A_python_without_pip_is_reported_not_set_up_and_nothing_is_run_or_looked_up()
    {
        var runner = new FakeProcessRunner().On("-m pip --version", "", exitCode: 1, error: "/usr/bin/python3: No module named pip");
        var http = new DevToolsHttp().On("pypi.org", Fixture("project-requests.json"));
        var pip = new PipSource(runner, FakeProcessRunner.FinderWith(OsKind.Linux, "python3"), http.Client, OsKind.Linux);

        var status = await pip.DetectAsync(default);
        Assert.False(status.Found);
        Assert.Equal("pip needs Python with pip set up, and this computer doesn't have that yet.", status.Problem);
        Assert.Empty(await pip.SearchAsync("requests", default));
        Assert.Empty(await pip.ListInstalledAsync(default));
        var result = await pip.RunAsync(new PackageOperation(OperationKind.Install, new("pip", "requests")) { Title = "Requests" }, null, default);
        Assert.False(result.Succeeded);
        Assert.Equal("pip isn't set up on this computer, so DanStore can't install Requests with it.", result.Message);
        Assert.Empty(http.Requests);
        Assert.Equal(["-m pip --version"], runner.Commands.Distinct());
    }

    private const string Outdated = """[{"name": "sacremoses", "version": "0.1.1", "latest_version": "0.2.0"}, {"name": "smart_open", "version": "10.0.5", "latest_version": "10.0.6"}]""";
    private const string SacremosesHeld = """[{"by": "argostranslate", "package": "sacremoses", "versions": "<0.2,>=0.0.53"}]""";

    /// <summary>What "pip install --dry-run --report -" prints, for these packages.</summary>
    private static string Report(params string[] packages) =>
        "{\"version\": \"1\", \"install\": [" + string.Join(", ", packages.Select(p => p.Split("==")).Select(p => $"{{\"metadata\": {{\"name\": \"{p[0]}\", \"version\": \"{p[1]}\"}}}}")) + "]}";

    private static FakeProcessRunner WithReport(FakeProcessRunner runner, string report) =>
        runner.On("-m pip install", "Successfully installed").On(c => c.Arguments.Contains("--dry-run"), new Core.Sources.Process.ProcessResult(0, report, ""));

    private static List<string> RealInstalls(FakeProcessRunner runner) =>
        runner.Commands.Where(c => c.StartsWith("-m pip install", StringComparison.Ordinal) && !c.Contains("--dry-run")).ToList();

    [Fact]
    public async Task An_update_another_package_doesnt_allow_isnt_offered()
    {
        var (pip, runner, _) = Pip(answers: r => r.On("-m pip list --outdated", Outdated).On("-c", SacremosesHeld));
        var updates = await pip.ListUpdatesAsync(default);

        Assert.Equal(["smart_open"], updates.Select(u => u.Package.Id));
        Assert.Equal(["sacremoses==0.2.0", "smart_open==10.0.6"], runner.Ran.Last().Arguments.Skip(2));
    }

    [Theory]
    [InlineData("[]", 0)]
    [InlineData("ModuleNotFoundError: No module named 'pip._vendor'", 1)]
    [InlineData("something else", 0)]
    public async Task Every_update_is_offered_when_nothing_is_in_the_way_or_nobody_can_tell(string said, int exitCode)
    {
        var (pip, _, _) = Pip(answers: r => r.On("-m pip list --outdated", Outdated).On("-c", said, exitCode));
        Assert.Equal(2, (await pip.ListUpdatesAsync(default)).Count);
    }

    [Fact]
    public async Task An_update_that_would_break_another_package_isnt_made()
    {
        // srsly 3.0.1 itself is fine, but it brings a ujson that something else doesn't allow.
        var (pip, runner, _) = Pip(answers: r => WithReport(r, Report("srsly==3.0.1", "ujson==5.12.0")).On("-c", """[{"by": "spacy", "package": "srsly", "versions": "<3.0.0,>=2.5.3"}]"""));
        var result = await pip.RunAsync(new PackageOperation(OperationKind.Update, new("pip", "srsly")), null, default);

        Assert.True(result.Succeeded);
        Assert.True(result.NothingChanged);
        Assert.Equal("srsly stays as it is: the new version would break other Python packages (spacy needs srsly <3.0.0,>=2.5.3).", result.Message);
        Assert.Empty(RealInstalls(runner));
        Assert.Equal(["srsly==3.0.1", "ujson==5.12.0"], runner.Ran.Last().Arguments.Skip(2));
    }

    [Fact]
    public async Task An_install_that_would_break_another_package_fails_and_changes_nothing()
    {
        var (pip, runner, _) = Pip(answers: r => WithReport(r, Report("newtool==1.0", "ujson==6.1.0")).On("-c", """[{"by": "srsly", "package": "ujson", "versions": "<6,>=5.11.0"}]"""));
        var result = await pip.RunAsync(new PackageOperation(OperationKind.Install, new("pip", "newtool")), null, default);

        Assert.False(result.Succeeded);
        Assert.Equal("newtool wasn't installed, because it would break other Python packages (srsly needs ujson <6,>=5.11.0).", result.Message);
        Assert.Empty(RealInstalls(runner));
    }

    [Fact]
    public async Task Packages_that_pin_each_other_update_together()
    {
        // The httpx2 installed now pins httpcore2 2.18.1, but it's replaced in the same go.
        var (pip, runner, _) = Pip(answers: r => WithReport(r, Report("httpx2==2.18.2", "httpcore2==2.18.2")).On("-c", """[{"by": "HTTPX2", "package": "httpcore2", "versions": "==2.18.1"}]"""));
        var result = await pip.RunAsync(new PackageOperation(OperationKind.Update, new("pip", "httpx2")), null, default);

        Assert.True(result.Succeeded);
        Assert.False(result.NothingChanged);
        Assert.Single(RealInstalls(runner));
    }

    [Fact]
    public async Task A_pip_too_old_to_say_what_it_would_change_updates_and_its_warning_is_passed_on()
    {
        const string warning = "ERROR: pip's dependency resolver does not currently take into account all the packages that are installed.\nspacy 3.8.21 requires srsly<3.0.0,>=2.5.3, but you have srsly 3.0.1 which is incompatible.\n";
        var (pip, runner, _) = Pip(answers: r => r.On("-m pip install", "Successfully installed srsly-3.0.1\n", error: warning)
            .On(c => c.Arguments.Contains("--dry-run"), new Core.Sources.Process.ProcessResult(2, "", "no such option: --report")));
        var result = await pip.RunAsync(new PackageOperation(OperationKind.Update, new("pip", "srsly")), null, default);

        Assert.True(result.Succeeded);
        Assert.Equal("srsly was updated. pip warns that these may not work with it: spacy.", result.Message);
        Assert.Single(RealInstalls(runner));
    }

    [Fact]
    public void Several_packages_in_the_way_are_named_in_short()
    {
        PipNeed Need(string by) => new(by, "numpy", "<3");
        Assert.Equal("a needs numpy <3", PipNeeds.Describe([Need("a")]));
        Assert.Equal("a needs numpy <3, and b needs numpy <3, and 2 more like that", PipNeeds.Describe([Need("a"), Need("b"), Need("c"), Need("d")]));
        Assert.Equal("smart-open", PipNeeds.Key("Smart_.Open"));
    }

    [Fact]
    public async Task Without_python_the_source_says_so_and_how_to_get_it()
    {
        var pip = new PipSource(new FakeProcessRunner(), FakeProcessRunner.FinderWith(OsKind.Windows), new DevToolsHttp().Client, OsKind.Windows);
        var status = await pip.DetectAsync(default);
        Assert.False(status.Found);
        Assert.Equal("pip isn't installed on this computer.", status.Problem);
        Assert.Equal("https://www.python.org/downloads/", status.GetItUrl);
    }
}
