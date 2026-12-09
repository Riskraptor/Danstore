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
        // Whether there is more to show changes with the words, the width and the font.
        DescriptionText.PropertyChanged += (_, e) =>
        {
            if (e.Property == BoundsProperty || e.Property == TextBlock.TextProperty || e.Property == TextBlock.FontFamilyProperty
                || e.Property == TextBlock.FontSizeProperty || e.Property == TextBlock.FontWeightProperty)
            {
                UpdateShowMore();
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
        ApplyExpanded();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppDetailsViewModel.DescriptionExpanded)) ApplyExpanded();
    }

    private void ApplyExpanded() => DescriptionText.MaxLines = _vm?.DescriptionExpanded == true ? 0 : CollapsedLines;

    /// <summary>Show more (or less) only when the description is longer than its folded view.</summary>
    private void UpdateShowMore() => ShowMore.IsVisible = FullLineCount(DescriptionText) > CollapsedLines;

    /// <summary>
    /// How many lines <paramref name="text"/> takes in full at its current
    /// width, however many it is allowed to show; 0 before it has a width.
    /// </summary>
    internal static int FullLineCount(TextBlock text)
    {
        var width = text.Bounds.Width - text.Padding.Left - text.Padding.Right;
        // A line break at the very end isn't more to show.
        var words = text.Text?.TrimEnd();
        if (string.IsNullOrEmpty(words) || width <= 0) return 0;
        using var layout = new TextLayout(words, new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch),
            text.FontSize, null, text.TextAlignment, text.TextWrapping, TextTrimming.None, null, text.FlowDirection,
            width, double.PositiveInfinity, text.LineHeight, text.LetterSpacing, maxLines: 0);
        return layout.TextLines.Count;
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
