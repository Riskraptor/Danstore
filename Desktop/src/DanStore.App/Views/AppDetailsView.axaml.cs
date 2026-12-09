using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using DanStore.App.Services;
using DanStore.App.ViewModels;

namespace DanStore.App.Views;

public partial class AppDetailsView : UserControl
{
    /// <summary>Narrower than this, the page goes to one column (see the styles in the .axaml).</summary>
    public const double NarrowWidth = 1000;

    /// <summary>How many lines of the description show before Show more.</summary>
    public const int CollapsedLines = 10;

    private AppDetailsViewModel? _vm;

    public AppDetailsView()
    {
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            var narrow = e.NewSize.Width < NarrowWidth;
            Header.Classes.Set("narrow", narrow);
            Columns.Classes.Set("narrow", narrow);
        };
        // Where the fold falls changes with the width and the font (and the words: see OnVmChanged).
        DescriptionText.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty || e.Property == TextBlock.FontFamilyProperty
                || e.Property == TextBlock.FontSizeProperty || e.Property == TextBlock.FontWeightProperty)
            {
                UpdateDescription();
            }
        };
    }

    private AppDetailsViewModel? Vm => DataContext as AppDetailsViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PropertyChanged -= OnVmChanged;
        _vm = DataContext as AppDetailsViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnVmChanged;
        UpdateDescription();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppDetailsViewModel.DescriptionExpanded) or nameof(AppDetailsViewModel.Description)) UpdateDescription();
    }

    /// <summary>
    /// The description as shown: all of it, or folded, the words that fit in
    /// <see cref="CollapsedLines"/> lines followed by "…". Show more (or less)
    /// appears only when there is more to show.
    /// </summary>
    private void UpdateDescription()
    {
        var expanded = _vm?.DescriptionExpanded == true;
        DescriptionText.MaxLines = expanded ? 0 : CollapsedLines;
        var full = _vm?.Description?.TrimEnd() ?? "";
        var more = FullLineCount(DescriptionText, full) > CollapsedLines;
        ShowMore.IsVisible = more;
        var shown = more && !expanded ? Fold(DescriptionText, full, CollapsedLines) : full;
        if (DescriptionText.Text != shown) DescriptionText.Text = shown;
    }

    /// <summary>
    /// How many lines <paramref name="text"/> takes in full at its current
    /// width, however many it is allowed to show; 0 before it has a width.
    /// </summary>
    internal static int FullLineCount(TextBlock text) => FullLineCount(text, text.Text);

    private static int FullLineCount(TextBlock text, string? words)
    {
        // A line break at the very end isn't more to show.
        using var layout = Layout(text, words?.TrimEnd());
        return layout?.TextLines.Count ?? 0;
    }

    /// <summary>
    /// The words of <paramref name="words"/> that fit in <paramref name="lines"/>
    /// lines of <paramref name="text"/> with "…" after them. The text box's own
    /// trimming only adds "…" to a line cut mid-text: a fold that ends a
    /// paragraph would look like the whole description.
    /// </summary>
    internal static string Fold(TextBlock text, string words, int lines)
    {
        using var layout = Layout(text, words);
        if (layout is null || layout.TextLines.Count <= lines) return words;
        var last = layout.TextLines[lines - 1];
        var cut = words[..Math.Min(words.Length, last.FirstTextSourceIndex + last.Length)];
        while (true)
        {
            cut = cut.TrimEnd().TrimEnd('.', ',', ';', ':', '-', '–', '—').TrimEnd();
            var folded = cut + "…";
            using var check = Layout(text, folded);
            if (check is null || check.TextLines.Count <= lines) return folded;
            // The "…" doesn't fit after the last word: one word fewer.
            var space = cut.LastIndexOfAny([' ', '\n', '\t']);
            if (space <= 0) return folded; // one endless word: the text box trims it
            cut = cut[..space];
        }
    }

    private static TextLayout? Layout(TextBlock text, string? words)
    {
        var width = text.Bounds.Width - text.Padding.Left - text.Padding.Right;
        if (string.IsNullOrEmpty(words) || width <= 0) return null;
        return new TextLayout(words, new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch),
            text.FontSize, null, text.TextAlignment, text.TextWrapping, TextTrimming.None, null, text.FlowDirection,
            width, double.PositiveInfinity, text.LineHeight, text.LetterSpacing, maxLines: 0);
    }

    private async void DownloadFiles(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var folder = await Pickers.FolderAsync($"Save {vm.DisplayTitle}'s installer files to");
        if (folder is not null) vm.DownloadTo(folder);
    }

    private async void CopyLink(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        await Pickers.CopyAsync(vm.ShareLink);
        vm.Main.Toast(ToastKind.Success, "Link copied", vm.ShareLink);
    }

    private async void CopyId(object? sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        await Pickers.CopyAsync(vm.ProductId);
        vm.Main.Toast(ToastKind.Success, "Product ID copied", vm.ProductId);
    }

    private void ScrollBack(object? sender, RoutedEventArgs e) => HomeView.ScrollRow(sender, -1);
    private void ScrollForward(object? sender, RoutedEventArgs e) => HomeView.ScrollRow(sender, 1);
}
