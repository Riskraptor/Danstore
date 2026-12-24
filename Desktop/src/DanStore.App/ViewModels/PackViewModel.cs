using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DanStore.Core;

namespace DanStore.App.ViewModels;

/// <summary>A starter pack: a handful of apps, installed together.</summary>
public sealed partial class PackViewModel(MainViewModel main, StarterPack pack) : PageViewModel(main)
{
    public StarterPack Pack { get; } = pack;
    public override string Title => $"{Pack.Title} pack";
    public ObservableCollection<AppCardViewModel> Apps { get; } = [];

    [ObservableProperty] private string _installAllText = "Install all";
    [ObservableProperty] private bool _canInstallAll;

    public override void OnActivated()
    {
        base.OnActivated();
        Sync();
        Services.State.Changed += Sync;
        Services.Installs.JobFinished += OnJobFinished;
    }

    public override void OnDeactivated()
    {
        Services.State.Changed -= Sync;
        Services.Installs.JobFinished -= OnJobFinished;
    }

    private void OnJobFinished(Core.Jobs.InstallJob job) => Sync();

    private void Sync()
    {
        foreach (var app in Apps) app.Sync(Services);
        var missing = Apps.Count(a => !a.IsInstalled && !a.IsBusy && a.Card.IsFree);
        CanInstallAll = missing > 0;
        InstallAllText = missing == 0 ? (Apps.Count > 0 ? "All installed" : "Install all")
            : missing == Apps.Count ? $"Install all {missing}" : $"Install {missing} missing";
    }

    protected override async Task LoadAsync()
    {
        var tasks = Pack.ProductIds.Select(id => Services.Store.GetDetailsAsync(id, CancellationToken.None)).ToList();
        foreach (var task in tasks)
        {
            try
            {
                if (await task is { } details) Apps.Add(new AppCardViewModel(AppCardViewModel.FromDetails(details)));
            }
            catch (Exception ex)
            {
                Log.Warn($"Pack {Pack.Title}: {Log.Causes(ex)}");
            }
        }
        Sync();
    }

    [RelayCommand]
    private void InstallAll()
    {
        foreach (var app in Apps.Where(a => !a.IsInstalled && !a.IsBusy && a.Card.IsFree))
        {
            app.Job = Main.Install(app.Card);
        }
        Sync();
        Main.Toast(ToastKind.Info, $"Installing the {Pack.Title} pack", "Follow along in Downloads.", "Downloads", () => Main.Navigate(NavItem.Downloads));
    }
}
