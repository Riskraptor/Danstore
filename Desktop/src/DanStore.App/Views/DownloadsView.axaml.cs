using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DanStore.App.Services;
using DanStore.App.ViewModels;
using DanStore.Core.Jobs;

namespace DanStore.App.Views;

public partial class DownloadsView : UserControl
{
    public DownloadsView()
    {
        InitializeComponent();
        JobList.AddHandler(KeyDownEvent, OnJobListKeyDown);
    }

    private async void InstallFile(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DownloadsViewModel vm) return;
        var files = await Pickers.OpenFilesAsync("Choose app files to install", "App files",
            ["*.msix", "*.msixbundle", "*.appx", "*.appxbundle"], multiple: true);
        if (files.Count > 0) vm.InstallFiles(files);
    }

    /// <summary>
    /// Alt+Up, Alt+Down and Alt+Home move the waiting download whose line has
    /// the focus (on any of its buttons), and the focus moves with it.
    /// </summary>
    private void OnJobListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.KeyModifiers != KeyModifiers.Alt || DataContext is not DownloadsViewModel vm) return;
        QueueMove? move = e.Key switch
        {
            Key.Up => QueueMove.Up,
            Key.Down => QueueMove.Down,
            Key.Home => QueueMove.ToTop,
            _ => null,
        };
        if (move is null || RowOf(e.Source as Control) is not { DataContext: InstallJob { IsWaiting: true } job }) return;
        e.Handled = true;
        var focusedName = e.Source is Control focused ? AutomationProperties.GetName(focused) : null;
        if (vm.Move(job, move.Value)) FocusLineOf(job, focusedName);
    }

    private static Control? RowOf(Control? control) =>
        control?.GetSelfAndVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("row") && b.DataContext is InstallJob);

    /// <summary>A moved line can get a new row: the focus goes back to the same button on it.</summary>
    private void FocusLineOf(InstallJob job, string? name)
    {
        JobList.UpdateLayout();
        var row = JobList.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("row") && b.DataContext == job);
        var buttons = row?.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Focusable).ToList() ?? [];
        var target = buttons.FirstOrDefault(b => name is not null && AutomationProperties.GetName(b) == name) ?? buttons.FirstOrDefault();
        target?.Focus(NavigationMethod.Tab);
    }
}
