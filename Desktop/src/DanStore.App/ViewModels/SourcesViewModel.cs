using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.App.Services;
using DanStore.Core.Sources;

namespace DanStore.App.ViewModels;

/// <summary>One source in Settings: what it is, whether it's on this computer, and on or off.</summary>
public sealed partial class SourceRowViewModel(IPackageSource source, SourceStatus status, bool on, Action<SourceRowViewModel> changed, Action<string> open) : ObservableObject
{
    public string Id => source.Id;
    public string Name => source.Name;
    public string About => source.About;
    public bool IsFound => status.Found;
    public bool IsDeveloperTool => DefaultSources.DeveloperTools.Contains(source.Id);
    public string StatusText => status.Found
        ? status.Version is { } version ? $"Ready · version {version}" : "Ready"
        : status.Problem ?? $"{source.Name} isn't on this computer.";
    public bool CanGetIt => !status.Found && status.GetItUrl is not null;
    public string GetItName => $"How to get {source.Name}";

    [ObservableProperty] private bool _isOn = on;

    partial void OnIsOnChanged(bool value) => changed(this);

    [RelayCommand]
    private void GetIt()
    {
        if (status.GetItUrl is { } url) open(url);
    }
}

/// <summary>
/// Settings > Where apps come from: every source for this OS, whether its
/// tool is here, and which ones DanStore searches and updates.
/// </summary>
public sealed partial class SourcesViewModel(MainViewModel main) : PageViewModel(main)
{
    public override string Title => "Where apps come from";
    public override NavItem Nav => NavItem.Settings;

    public ObservableCollection<SourceRowViewModel> Rows { get; } = [];

    /// <summary>Also install other sources' updates when "Install updates automatically" runs.</summary>
    public bool UpdateOtherSourcesAutomatically
    {
        get => Services.Settings.UpdateOtherSourcesAutomatically;
        set
        {
            if (Services.Settings.UpdateOtherSourcesAutomatically == value) return;
            Services.Settings.UpdateOtherSourcesAutomatically = value;
            Services.SaveSettings();
            OnPropertyChanged();
        }
    }

    protected override async Task LoadAsync()
    {
        if (Services.Sources is not { } sources) return;
        // The person may have just installed Scoop or Python: look again.
        sources.Hub.Registry.RecheckAll();
        var statuses = await sources.Hub.Registry.StatusesAsync(CancellationToken.None);
        Rows.Clear();
        foreach (var (source, status) in statuses)
            Rows.Add(new SourceRowViewModel(source, status, DefaultSources.IsOn(source.Id, Services.Settings.Sources), Changed, Services.Platform.OpenUri));
    }

    private void Changed(SourceRowViewModel row)
    {
        // Only a choice that differs from the default is kept, so a later default change still reaches everyone else.
        if (row.IsOn == DefaultSources.IsOnByDefault(row.Id)) Services.Settings.Sources.Remove(row.Id);
        else Services.Settings.Sources[row.Id] = row.IsOn;
        Services.SaveSettings();
        _ = Services.Sources?.RefreshAsync();
        var said = !row.IsOn ? "Its apps no longer show in searches and updates."
            : row.IsFound ? "Its apps show in searches and updates."
            : $"Its apps will show once {row.Name} is installed on this computer.";
        Main.Toast(ToastKind.Info, row.IsOn ? $"{row.Name} is on" : $"{row.Name} is off", said);
    }
}
