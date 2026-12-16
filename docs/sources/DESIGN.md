# DanStore for every source

DanStore started as a Microsoft Store client. It now installs and updates apps from every place people get them, in one store:

- **the Microsoft Store** (Windows only, unchanged);
- **package managers**: winget, Scoop and Chocolatey (Windows), Homebrew (macOS and Linux) and Flathub (Linux);
- **developer tools**: npm, pip, cargo and .NET tools (every OS). These start turned off;
- **the maker's own apps**: Dannex Download Manager, Dannify and DanStore, from a signed catalogue;
- **hand-picked apps**: about 40 well-known apps, such as Android Studio, VS Code, Chrome, OBS and the Microsoft 365 apps. Each points at its official package per OS.

This document says how it fits together, and how to add an app or a source.

## The idea, in one paragraph

Every source answers the same questions: *search*, *what's installed*, *what can be updated*, *tell me about this package*, and *install / update / uninstall it*. A source says up front which of these it can do (`SourceCapabilities`). The rest of DanStore only ever talks to that shape:
- search merges every source's answer into one list;
- the Updates page asks every source;
- the Downloads queue runs every source's installs, one at a time.

A source that is missing, turned off, slow or broken is left out and named. It never holds up or breaks the others.

This follows the architecture UniGetUI arrived at: contracts, then a base class, then one manager per tool, then operations and the UI. It keeps the parts UniGetUI's own issues call out as weak: tools that hang, text scraping, duplicates across managers, and "is it installed?" identity.

## Layers

```
Desktop/src/DanStore.Core/Sources/
  PackageRef.cs            "winget:Git.Git": a package is its source plus its id
  PackageModels.cs         PackageInfo, PackageUpdate, PackageDetails, SourceCapabilities, SourceStatus
  PackageOperation.cs      what to do (install/update/uninstall, scope, version) and how it ended
  IPackageSource.cs        the contract, and PackageSource: "nothing" for what a source can't do
  CommandLineSource.cs     a source that runs a manager's own tool; finds it, runs it safely, words the outcome
  Process/                 ProcessRunner (hidden, UTF-8, killed on timeout), ExecutableFinder (PATH and
                           the folders tools install to), SafeText (what may reach a command line)
  TextTable.cs             reads column tables in any language (winget, dotnet tool)
  PackageVersion.cs        compares versions as the managers write them (epochs, pre-releases)
  SourceRegistry.cs        every source, which run on this OS, are on, and have their tool
  UnifiedSearch.cs         asks every ready source at once, merges the same app, ranks by match
  SourceHub.cs             the one door the app uses: search, installed, updates, details, run
  DefaultSources.cs        the shipped sources, and which start on
  Managers/<Tool>/         one folder per manager: <Tool>Source, <Tool>Output (parsing), codes/messages
  Catalog/                 the signed catalogue: the maker's apps (KavangiSource) and the picks
```

The app (`Desktop/src/DanStore.App`) adds:
- `SourceState`: what's installed and updatable from every source, checked in the background and again after every package job;
- `PackageCardViewModel`: the row or tile for a package;
- `PackageDetailsViewModel`: a package's page;
- the "From other sources" sections of Search and Updates, Home's rows, and Settings > Where apps come from.

Installs go through the existing queue (`InstallManager`). A `JobRequest` with `Package = "winget:Git.Git"` takes the one install slot like any Store app. Its source does the work, so the Downloads page, Pause, Cancel and "one line per app" all behave the same. The code is in `Jobs/InstallManager.Sources.cs`.

## Safety rules every source follows

- **Arguments are a list, never one joined string.** A tool that is a `.cmd` script (npm, Scoop) runs through `cmd.exe`, so its arguments must be plain text or nothing runs (`ProcessRunner.StartInfo`).
- **Only plain package ids and versions reach a tool** (`SafeText.IsPackageId` / `IsVersion`). Search words lose anything a shell could read, and no word may start with a dash, so `-rf` or `--force` can never become an option.
- **Nobody is there to answer a prompt.** Each source passes its tool's flags for that: `--disable-interactivity`, `-y`, `--noninteractive`, `NONINTERACTIVE=1`, and so on. Standard input is closed.
- **A run that hangs is stopped**, killing the whole process tree. Each list has its own time limit.
- **Tools that can't run twice at once take turns** (`OneAtATime`): winget's local index and Scoop's buckets break otherwise.
- **The maker's catalogue is used only when its signature checks out.** It is signed with the same release key as DanStore's own updates, and must say it is a catalogue. Every installer it lists is downloaded through DanStore's downloader, which checks its SHA-256 before anything runs.
- **Exit codes become plain words.** For example, winget's `0x8A150101` becomes "Git is open. Close it and try again." "Already installed" and "no newer version" count as done.

## The catalogue (danstore.kavangi.co.ke/catalog/apps.json)

The website's release job builds and signs it (`StoreWeb/scripts/build-catalog.mjs`) on every deploy.

- **The maker's apps** come from `StoreWeb/catalog/apps.source.json`. The job reads each app's newest GitHub release and takes each file's link, size and SHA-256 from GitHub's own digest. DanStore's files come from its signed `latest.json`. A file without https, a size or a SHA-256 is left out. An app left with nothing to install stops the deploy.
- **The picks** come from `StoreWeb/catalog/picks.source.json`. The job checks each package where its source keeps it:
  - winget: the `microsoft/winget-pkgs` folder;
  - Homebrew: `formulae.brew.sh`;
  - Flathub: `flathub.org`.

  A package that isn't there, or can't be checked right now, is dropped. A pick with no packages left is left out. Flathub supplies the icon.
- The JSON is signed with the release key, exactly like `latest.json`, and the signature is checked against the public key before the site goes live.

### Adding one of the maker's apps

1. Make sure other people would use it. Personal and private projects never go in.
2. Add it to `apps.source.json`:
   - `github` is "owner/repo";
   - each installer has `os`, `arch`, `type`, and an `asset` regex for the release file name;
   - exe installers need `silentArgs`;
   - add `detect` so DanStore can tell it's installed: `displayName` on Windows, `packageName` on Linux, `appBundle` on macOS.
3. Put a 256 px or larger icon in `StoreWeb/public/catalog/icons/`.
4. The next site deploy publishes it. No DanStore release is needed.

### Adding a pick

1. Pick an app from its real publisher that people rely on.
2. Add it to `picks.source.json` with its `category` and its packages, in order of preference per OS: winget for Windows, `homebrew:cask/<token>` or `homebrew:<formula>` for macOS, a Flathub id for Linux. Give spare older names as later entries; the first one found wins.
3. The release job checks every package and reports any it can't find as a warning.

### Adding a source

1. Create `Sources/Managers/<Tool>/` with a `<Tool>Source : CommandLineSource`. Its parts:
   - `ToolNames`, `ExtraFolders`, `GetItUrl`, `RunsOn`;
   - search, installed, updates and details, using the tool's JSON or machine-readable output wherever it has any;
   - `OperationArguments`, `IsSuccess`, `NeedsRestart`, and `FailureMessage` in plain words.
2. Use `CannotRunReason` for "can't run now" (for example, needs administrator rights) and `IsUsable` for "answers but can't install".
3. Add it to `DefaultSources.Create`. Developer tools go in `DefaultSources.DeveloperTools`, so they start off.
4. Write tests from the tool's real output. Capture public, read-only commands only; never this PC's installed list, since the repository is public.

## Updates, end to end

- **Store apps**: unchanged. They are checked at sign-in and once a day, and installed while DanStore is closed when the person allows it.
- **Other sources**:
  - `SourceState` asks every ready source for updates when DanStore starts and after every install, update or uninstall;
  - the Updates page shows them under the Store's, with "2.55.0 → 2.56.1.2";
  - **Update all** queues the Store's updates first, then everything else, one at a time.
- **The maker's apps** update through their own catalogue entry: the newest GitHub release, SHA-256 checked. The exception is DanStore itself, which keeps updating through its own signed self-updater.

## Cross-platform

- **Engine.** Everything in `Sources/` is plain .NET and runs on Windows, Linux and macOS, with each source saying where it runs.
- **Installing the maker's apps.** The catalogue has an installer runner per OS:
  - Windows runs the setup quietly;
  - Linux uses pkexec with apt or dnf, or keeps an AppImage with a menu entry;
  - macOS copies the app out of its disk image into Applications.
- **The Microsoft Store source** stays Windows-only.
- **What's left.** Shipping DanStore itself as a Linux and macOS app (packaging, its own updates, and a real platform layer in place of the simulated one used off Windows) is the next step. The engine, the sources and the screens are ready for it.

## Testing

| Where | What |
|---|---|
| `Desktop/tests/DanStore.Tests/Sources/` | Every source, from real or faithful tool output, through `FakeProcessRunner`. The engine pieces, the catalogue (signatures, tampering, offline copies, file choice), the queue lane and the picks. |
| `Desktop/tests/DanStore.UiTests/SourcesUiTests.cs` | The screens: search beyond the Store with Get, Home's rows, Updates with Update all, a package's page, and Settings. |
| `StoreWeb/src/lib/catalogBuild.test.ts` | The catalogue builder: files without SHA-256 or https are left out, and picks keep only the packages found. |
