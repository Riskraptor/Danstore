using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DanStore.App.Services;
using DanStore.App.ViewModels;

namespace DanStore.App.Views;

/// <summary>
/// One of Settings' pages: its rows are the template named after its section
/// (see the .axaml). A row "Find a setting" chose is brought into view, gets
/// the focus and is picked out for a moment.
/// </summary>
public partial class SettingsSectionView : UserControl
{
    /// <summary>How long a row "Find a setting" opened stays picked out.</summary>
    public static readonly TimeSpan FoundFor = TimeSpan.FromSeconds(1.6);

    private SettingsSectionViewModel? _page;

    public SettingsSectionView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_page is not null) _page.PropertyChanged -= OnPageChanged;
        _page = DataContext as SettingsSectionViewModel;
        if (_page is null)
        {
            // Let go by the page host: nothing left bound.
            Rows.Content = null;
            return;
        }
        // The rows come with the page, in the same layout pass: nothing pops in after.
        Rows.ContentTemplate = this.FindResource(_page.Section.ToString()) as IDataTemplate;
        Rows.Content = _page.Settings;
        _page.PropertyChanged += OnPageChanged;
        if (_page.Reveal is not null) RevealSoon();
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsSectionViewModel.Reveal) && _page?.Reveal is not null) RevealSoon();
    }

    /// <summary>The rows on this page, by their keys in SettingsIndex.</summary>
    internal IEnumerable<Border> SettingRows =>
        Rows.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("setting") && AutomationProperties.GetAutomationId(b) is { Length: > 0 });

    internal Border? RowOf(string key) => SettingRows.FirstOrDefault(b => AutomationProperties.GetAutomationId(b) == key);

    /// <summary>
    /// Once the page is laid out, and after the window has put the focus on its
    /// heading (which it does as a page comes in), shows the row asked for.
    /// </summary>
    private void RevealSoon(int tries = 20) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (_page?.Reveal is not { } key) return;
            if (RowOf(key) is { Bounds.Height: > 0 } row && ReferenceEquals(_page.Main.CurrentPage, _page))
            {
                _page.Reveal = null;
                Reveal(_page, key, row);
            }
            else if (tries > 1) RevealSoon(tries - 1);
            else _page.Reveal = null;
        }, DispatcherPriority.Background);

    private static void Reveal(SettingsSectionViewModel page, string key, Border row)
    {
        row.BringIntoView();
        // The row's own control: a switch, a slider, a list, its first button (or the theme chosen).
        var controls = row.GetVisualDescendants().OfType<InputElement>()
            .Where(c => c.Focusable && KeyboardNavigation.GetIsTabStop(c) && c.IsEffectivelyVisible && c.IsEffectivelyEnabled && c is not TextBox)
            .ToList();
        var target = controls.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true) ?? controls.FirstOrDefault();
        if (target is not null) target.Focus(NavigationMethod.Tab);
        else
        {
            // Nothing in it can be used just now: say why (its switch waits on another), or how things are.
            var caption = row.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Classes.Contains("caption") && t.IsEffectivelyVisible)?.Text;
            page.Main.Announce(page.Settings.NothingToChangeSays(key, caption));
        }
        row.Classes.Add("found");
        DispatcherTimer.RunOnce(() => row.Classes.Remove("found"), FoundFor);
    }

    private async void ChangeFolder(object? sender, RoutedEventArgs e)
    {
        if (_page?.Settings is not { } settings) return;
        var folder = await Pickers.FolderAsync("Choose where DanStore saves downloads");
        if (folder is not null) settings.SetDownloadFolder(folder);
    }
}
