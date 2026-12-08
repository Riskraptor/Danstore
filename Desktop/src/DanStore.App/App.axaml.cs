using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.App.Views;
using DanStore.Core.Settings;

namespace DanStore.App;

public partial class App : Application
{
    internal static string[] StartupArgs { get; set; } = [];
    internal static SingleInstance? Instance { get; set; }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = new AppServices(new AppPaths());
            ApplyTheme(services.Settings.Theme);
            var main = new MainViewModel(services);
            var window = new MainWindow { DataContext = main };
            desktop.MainWindow = window;
            desktop.Exit += (_, _) => services.Dispose();

            if (Instance is { } instance)
            {
                instance.Activated += args => Dispatcher.UIThread.Post(() => main.HandleActivation(args));
                instance.Listen();
            }
            window.Opened += async (_, _) => await main.StartAsync(StartupArgs);
        }
        base.OnFrameworkInitializationCompleted();
    }

    public static void ApplyTheme(ThemeChoice theme)
    {
        if (Current is { } app) app.RequestedThemeVariant = SettingsViewModel.VariantFor(theme);
    }
}
