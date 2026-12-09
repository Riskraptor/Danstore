using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using DanStore.App.ViewModels;
using DanStore.Core.Jobs;
using DanStore.Core.Platform;

namespace DanStore.App.Views;

public partial class MainWindow : Window
{
    private bool _confirmedClose;

    public MainWindow()
    {
        InitializeComponent();
        TitleBar.PointerPressed += OnTitleBarPressed;
        AddHandler(PointerPressedEvent, OnAnyPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(DragDrop.DragEnterEvent, OnDragEnter);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropOverlay.IsVisible = false);
        AddHandler(DragDrop.DropEvent, OnDrop);
        SearchBox.GotFocus += (_, _) => SearchHint.IsVisible = false;
        SearchBox.LostFocus += (_, _) => SearchHint.IsVisible = string.IsNullOrEmpty(SearchBox.Text);
        SearchBox.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBox.TextProperty) return;
            if (!SearchBox.IsFocused) SearchHint.IsVisible = string.IsNullOrEmpty(SearchBox.Text);
            // Only typing asks for suggestions, not the box being filled in by a page.
            else Vm?.Suggestions.TextChanged(SearchBox.Text);
        };
        // Ahead of the box itself, so the arrows move through the list instead of the caret.
        SearchBox.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
        SearchBox.LostFocus += (_, _) => Vm?.Suggestions.Close();
        Deactivated += (_, _) => Vm?.Suggestions.Close();
        Opened += (_, _) => UseBackdropFallbackIfNeeded();
        Activated += (_, _) => Vm?.SetWindowAway(false);
        Deactivated += (_, _) => Vm?.SetWindowAway(true);
        ToastList.ContainerPrepared += (_, e) => HoldWhileInUse(e.Container);
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    /// <summary>The tray, keeping awake, taskbar progress and notifications (null in some tests).</summary>
    internal Services.BackgroundMode? BackgroundMode { get; set; }

    /// <summary>A note under the pointer or holding the focus doesn't vanish while it's being read.</summary>
    private static void HoldWhileInUse(Control container)
    {
        var pointer = false;
        var focus = false;
        void Update()
        {
            if (container.DataContext is ToastViewModel toast) toast.SetHeld(pointer || focus);
        }
        container.PointerEntered += (_, _) => { pointer = true; Update(); };
        container.PointerExited += (_, _) => { pointer = false; Update(); };
        container.GotFocus += (_, _) => { focus = true; Update(); };
        container.LostFocus += (_, _) => { focus = container.IsKeyboardFocusWithin; Update(); };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Vm is { } vm)
        {
            vm.FocusSearchRequested += () =>
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
            };
            vm.ActivateRequested += BringToFront;
        }
    }

    /// <summary>Mica needs Windows 11; elsewhere paint the window's own background.</summary>
    private void UseBackdropFallbackIfNeeded()
    {
        var level = ActualTransparencyLevel;
        var translucent = level == WindowTransparencyLevel.Mica || level == WindowTransparencyLevel.AcrylicBlur;
        Backdrop.IsVisible = !translucent;
    }

    private void BringToFront()
    {
        if (!IsVisible)
        {
            // Hidden in the tray (or started hidden at sign-in).
            if (BackgroundMode is { } mode) mode.ShowWindow();
            else Show();
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
    }

    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        // Only the empty parts of the bar move the window.
        if (e.Source is Control source && source != TitleBar && source.FindAncestorOfType<Button>() is not null) return;
        if (e.Source is TextBox || (e.Source as Control)?.FindAncestorOfType<TextBox>() is not null) return;
        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            return;
        }
        BeginMoveDrag(e);
    }

    /// <summary>
    /// Keys in the search box: the suggestions take the arrows, Enter and
    /// Escape while they are open; otherwise Enter runs the search.
    /// </summary>
    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (Vm is not { } vm || e.KeyModifiers != KeyModifiers.None) return;
        if (vm.Suggestions.HandleKey(e.Key))
        {
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            vm.SearchCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnAnyPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // A click anywhere but the box closes its suggestions (clicks in the list don't come here).
        if (Vm?.Suggestions.IsOpen == true && e.Source is Visual clicked && !clicked.GetSelfAndVisualAncestors().Contains(SearchBox))
            Vm.Suggestions.Close();
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsXButton1Pressed)
        {
            Vm?.GoBackCommand.Execute(null);
            e.Handled = true;
        }
    }

    // ── Drop package files to install them ─────────────────────────────

    private static IEnumerable<string> DroppedPaths(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>() ?? [];

    private static bool IsAcceptable(string path) =>
        MainViewModel.IsPackageFile(path) || path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        var ok = DroppedPaths(e).Any(IsAcceptable);
        e.DragEffects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        DropOverlay.IsVisible = ok;
    }

    private void OnDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = DroppedPaths(e).Any(IsAcceptable) ? DragDropEffects.Copy : DragDropEffects.None;

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        DropOverlay.IsVisible = false;
        if (Vm is not { } vm) return;
        var paths = DroppedPaths(e).ToList();
        var packages = paths.Where(MainViewModel.IsPackageFile).ToList();
        if (packages.Count > 0) vm.Downloads.InstallFiles(packages);
        foreach (var list in paths.Where(p => p.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                await vm.Library.ImportListAsync(await File.ReadAllTextAsync(list));
            }
            catch (IOException ex)
            {
                vm.Toast(ToastKind.Error, "Couldn't read that file", ex.Message);
            }
        }
    }

    // ── Closing with work in progress ──────────────────────────────────

    internal static CloseKind KindOf(WindowCloseReason reason) => reason switch
    {
        WindowCloseReason.OSShutdown => CloseKind.WindowsShutdown,
        WindowCloseReason.ApplicationShutdown or WindowCloseReason.OwnerWindowClosing => CloseKind.AppShutdown,
        _ => CloseKind.User,
    };

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (Vm is not { } vm) return;
        var kind = KindOf(e.CloseReason);
        // Windows is shutting down or signing out: never hold it up. The
        // downloads pause quickly and carry on next time.
        if (kind == CloseKind.WindowsShutdown) vm.Services.WindowsIsShuttingDown = true;
        if (_confirmedClose) return;
        var working = vm.Services.Installs.Jobs.Count(BackgroundWork.IsWorking);
        var action = CloseDecision.Decide(kind, working, vm.Services.Settings.KeepRunningInTray);
        if (action == CloseAction.Close) return;
        e.Cancel = true;
        if (action == CloseAction.HideToTray && BackgroundMode is { } mode)
        {
            mode.HideToTray();
            return;
        }
        var quit = await vm.ConfirmAsync("Quit DanStore?",
            $"{working} download{(working == 1 ? " is" : "s are")} still running. Downloads pick up where they left off next time; an install that's already running will finish on its own.",
            "Quit", "Keep going");
        if (!quit) return;
        _confirmedClose = true;
        Close();
    }
}

internal static class ControlExtensions
{
    public static T? FindAncestorOfType<T>(this Control control) where T : class
    {
        for (var c = control.Parent; c is not null; c = c.Parent)
        {
            if (c is T match) return match;
        }
        return null;
    }
}
