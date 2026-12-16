using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core.Jobs;
using DanStore.Core.Library;

namespace DanStore.App.ViewModels;

public sealed partial class UpdateItemViewModel(AppUpdate update, string? iconOverride) : ObservableObject
{
    public AppUpdate Update { get; } = update;
    public string Title => Update.Title;
    public string? Publisher => Update.Publisher;
    public string? IconUrl => iconOverride ?? Update.IconUrl;
    public string VersionText => Update.InstalledVersion is { } from ? $"{from} → {NewVersion}" : $"Version {NewVersion}";

    /// <summary>The version this update installs (see <see cref="AppUpdate.VersionWith"/>).</summary>
    public string NewVersion => Update.VersionWith(PlannedVersion);

    /// <summary>The version Windows Update offers this PC, from the plan found ahead of time or the update's own.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VersionText), nameof(NewVersion))]
    private string? _plannedVersion;

    /// <summary>Shows the version the plan being found ahead of time installs, once it is ready.</summary>
    public async Task ShowPlannedVersionAsync(InstallManager installs)
    {
        if (await installs.PlannedVersionAsync(Update.ProductId) is { } version) PlannedVersion = version;
    }
    public string SizeText => Update.DownloadSize > 0 ? Fmt.Size(Update.DownloadSize) : "";
    public string KindText => Update.IsWin32 ? "Desktop app" : "Store app";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy), nameof(ShowUpdate))]
    private InstallJob? _job;

    public bool IsBusy => Job is { IsUnderway: true };
    public bool ShowUpdate => !IsBusy;

    partial void OnJobChanged(InstallJob? oldValue, InstallJob? newValue)
    {
        if (oldValue is not null) oldValue.PropertyChanged -= OnJob;
        if (newValue is not null) newValue.PropertyChanged += OnJob;
        if (newValue?.Version is { } version) PlannedVersion = version;
    }

    private void OnJob(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InstallJob.Version) && Job?.Version is { } version) PlannedVersion = version;
        if (e.PropertyName != nameof(InstallJob.State)) return;
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(ShowUpdate));
    }
}

/// <summary>Every update under way as one line at the top of the page: "Updating 5 apps · 180 MB of 420 MB · 3 min left".</summary>
public sealed partial class UpdatesOverallViewModel : ObservableObject
{
    [ObservableProperty] private bool _isVisible;
    [ObservableProperty] private string _text = "";
    /// <summary>The line in words, for screen readers: "Updating 5 apps, 43 percent, 180 MB of 420 MB".</summary>
    [ObservableProperty] private string _spoken = "";
    [ObservableProperty] private double _fraction;
    [ObservableProperty] private bool _isIndeterminate;
    [ObservableProperty] private bool _canPause;
    [ObservableProperty] private bool _canResume;

    private int _count;

    public void Refresh(IReadOnlyCollection<InstallJob> updates)
    {
        var summary = ProgressSummary.Of(updates);
        IsVisible = summary.Active > 0 || summary.Paused > 0;
        if (!IsVisible) return;
        Text = summary.Active == 0 ? $"{summary.Text("Updating")} · paused" : summary.Text("Updating");
        Spoken = summary.Active == 0 ? $"{summary.Spoken("Updating")}, paused" : summary.Spoken("Updating");
        // Only forward while the same updates are under way.
        Fraction = summary.Count == _count ? Math.Max(Fraction, summary.Fraction) : summary.Fraction;
        _count = summary.Count;
        IsIndeterminate = summary.Active > 0 && !summary.IsKnown;
        CanPause = updates.Any(j => j.CanPause);
        CanResume = summary.Active == 0 && summary.Paused > 0;
    }
}

public sealed partial class UpdatesViewModel : PageViewModel
{
    public UpdatesViewModel(MainViewModel main) : base(main)
    {
        main.Services.State.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(InstalledState.IsCheckingUpdates) or nameof(InstalledState.LastChecked) or nameof(InstalledState.UpdateError))
            {
                OnPropertyChanged(nameof(IsChecking));
                OnPropertyChanged(nameof(StatusText));
                OnPropertyChanged(nameof(CheckError));
            }
        };
    }

    public override string Title => "Updates";
    public override NavItem Nav => NavItem.Updates;

    public ObservableCollection<UpdateItemViewModel> Items { get; } = [];
    public ObservableCollection<UpdateItemViewModel> Ignored { get; } = [];

    [ObservableProperty] private bool _showIgnored;

    public bool IsChecking => Services.State.IsCheckingUpdates;
    public string? CheckError => Services.State.UpdateError;
    public bool HasItems => Items.Count > 0;
    public bool HasIgnored => Ignored.Count > 0;
    /// <summary>Every source answered and nothing needs updating (never while one is still checking or didn't answer).</summary>
    public bool IsUpToDate => Items.Count == 0 && SourceUpdates.Count == 0 && Services.State.LastChecked is not null && !IsChecking && CheckError is null
        && !IsCheckingSources && Services.Sources?.Unanswered.Count is null or 0;
    public string IgnoredText => $"Skipped ({Ignored.Count})";
    public string UpdateAllText => Items.Count(i => !i.IsBusy) + SourceUpdatesWaiting is var n and > 0 ? $"Update all ({n})" : "Update all";
    public bool CanUpdateAll => Items.Any(i => !i.IsBusy) || SourceUpdatesWaiting > 0;

    public string StatusText => IsChecking ? "Checking for updates…"
        : Services.State.LastChecked is { } at ? $"Last checked {Fmt.Relative(at.ToUniversalTime())}"
        : "Not checked yet";

    public UpdatesOverallViewModel Overall { get; } = new();

    public override void OnActivated()
    {
        base.OnActivated();
        Rebuild();
        Services.State.Changed += Rebuild;
        Services.Installs.JobFinished += OnJobFinished;
        Services.Installs.Overall.PropertyChanged += OnOverallChanged;
        RefreshOverall();
        StartSourceChecks();
        // The update check already started finding their files; this catches any it hasn't.
        foreach (var item in UpdateOrder.Order(Items.Where(i => !i.IsBusy), i => i.Update)) Services.Installs.Prefetch(item.Update.ProductId);
    }

    public override void OnDeactivated()
    {
        Services.State.Changed -= Rebuild;
        Services.Installs.JobFinished -= OnJobFinished;
        Services.Installs.Overall.PropertyChanged -= OnOverallChanged;
        StopSourceChecks();
    }

    private void OnJobFinished(InstallJob job) => Rebuild();

    private void OnOverallChanged(object? sender, PropertyChangedEventArgs e) => RefreshOverall();

    private List<InstallJob> UpdateJobs => Services.Installs.Batch.Where(j => j.Kind == JobKind.Update).ToList();

    private void RefreshOverall() => Overall.Refresh(UpdateJobs);

    [RelayCommand]
    private void PauseAll()
    {
        foreach (var job in UpdateJobs) Services.Installs.Pause(job, "Pause all on the Updates page");
    }

    [RelayCommand]
    private void ResumeAll()
    {
        foreach (var job in UpdateJobs.Where(j => j.State == JobState.Paused)) Services.Installs.Resume(job);
    }

    [RelayCommand]
    private void CancelAll()
    {
        foreach (var job in UpdateJobs.Where(j => j.CanCancel)) Services.Installs.Cancel(job);
    }

    [RelayCommand]
    private void PauseOne(UpdateItemViewModel item)
    {
        // The row's Pause shows up where its Update (or Resume) button was: a Pause
        // just after a click on that button is a second click on it, and is ignored.
        if (item.Job is { } job) Services.Installs.PauseUnlessDoubleClick(job, "Pause on the Updates page");
    }

    [RelayCommand]
    private void ResumeOne(UpdateItemViewModel item)
    {
        if (item.Job is { } job) Services.Installs.ResumeClicked(job);
    }

    [RelayCommand]
    private void CancelOne(UpdateItemViewModel item)
    {
        if (item.Job is { } job) Services.Installs.Cancel(job);
    }

    protected override async Task LoadAsync()
    {
        if (Services.State.LastChecked is null) await Services.State.CheckUpdatesAsync();
    }

    private void Rebuild()
    {
        Items.Clear();
        Ignored.Clear();
        // In the order Update all takes them: frameworks, then the smallest.
        foreach (var update in UpdateOrder.Order(Services.State.Updates))
        {
            var icon = update.Installed.LogoPath;
            var item = new UpdateItemViewModel(update, icon) { Job = Services.Installs.FindActive(update.ProductId) };
            _ = item.ShowPlannedVersionAsync(Services.Installs);
            if (Services.State.IsIgnored(update)) Ignored.Add(item);
            else Items.Add(item);
        }
        foreach (var name in new[] { nameof(HasItems), nameof(HasIgnored), nameof(IsUpToDate), nameof(IgnoredText), nameof(UpdateAllText), nameof(CanUpdateAll), nameof(StatusText) })
        {
            OnPropertyChanged(name);
        }
    }

    [RelayCommand]
    private async Task Check()
    {
        if (Services.Sources is { } sources) _ = sources.RefreshAsync();
        await Services.State.CheckUpdatesAsync();
        Rebuild();
    }

    [RelayCommand]
    public void UpdateAll() => UpdateAll(includeOtherSources: true);

    /// <param name="includeOtherSources">
    /// The button takes everything. The automatic run takes the Store's apps,
    /// and other sources' only when the person turned that on: an update to
    /// Visual Studio or Docker shouldn't start unasked.
    /// </param>
    public void UpdateAll(bool includeOtherSources)
    {
        if (Items.Count == 0) Rebuild();
        // Frameworks first, then the smallest: most apps are done soonest. Each starts downloading as soon as its files are known.
        foreach (var item in UpdateOrder.Order(Items.Where(i => !i.IsBusy), i => i.Update)) Start(item);
        // Then everything the other sources have: one queue, one install at a time.
        if (includeOtherSources) UpdateAllFromSources();
        OnPropertyChanged(nameof(UpdateAllText));
        OnPropertyChanged(nameof(CanUpdateAll));
    }

    [RelayCommand]
    private void UpdateOne(UpdateItemViewModel item)
    {
        Start(item);
        // The row's Pause shows up where this button was (not so for Update all).
        item.Job?.NoteStartClick("Update");
        OnPropertyChanged(nameof(UpdateAllText));
        OnPropertyChanged(nameof(CanUpdateAll));
    }

    private void Start(UpdateItemViewModel item)
    {
        var u = item.Update;
        item.Job = Main.Install(u.ProductId, u.Title, u.Publisher, item.IconUrl, JobKind.Update);
    }

    [RelayCommand]
    private void Ignore(UpdateItemViewModel item)
    {
        Services.State.Ignore(item.Update);
        Rebuild();
        Main.Toast(ToastKind.Info, $"Skipping {item.Title} {item.Update.NewVersion}", "You'll hear about the next version.");
    }

    [RelayCommand]
    private void Unignore(UpdateItemViewModel item)
    {
        Services.Settings.IgnoredUpdates.RemoveAll(s => s.Equals($"{item.Update.ProductId}@{item.Update.NewVersion}", StringComparison.OrdinalIgnoreCase));
        Services.SaveSettings();
        Services.State.RecountUpdates();
        Rebuild();
    }

    [RelayCommand]
    private void OpenApp(UpdateItemViewModel item) => Main.OpenApp(item.Update.ProductId);
}
