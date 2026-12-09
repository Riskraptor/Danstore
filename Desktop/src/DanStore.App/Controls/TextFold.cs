using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace DanStore.App.Controls;

/// <summary>
/// Words that wrap to at most a text box's <see cref="TextBlock.MaxLines"/>
/// lines and, when that cuts them short, always end in "…":
/// <c>&lt;TextBlock ctl:TextFold.Text="{Binding Title}" TextWrapping="Wrap" MaxLines="2" /&gt;</c>.
/// The text box's own trimming adds "…" only to a line cut mid-text, so a long
/// name cut where a line breaks between words would just stop, looking whole.
/// </summary>
public static class TextFold
{
    public static readonly AttachedProperty<string?> TextProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, string?>("Text", typeof(TextFold));

    public static string? GetText(TextBlock text) => text.GetValue(TextProperty);
    public static void SetText(TextBlock text, string? value) => text.SetValue(TextProperty, value);

    static TextFold()
    {
        TextProperty.Changed.AddClassHandler<TextBlock>((text, _) =>
        {
            text.PropertyChanged -= OnPropertyChanged;
            text.PropertyChanged += OnPropertyChanged;
            Update(text);
        });
    }

    // Where the fold falls changes with the width and the font.
    private static void OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (sender is TextBlock text && (e.Property == Visual.BoundsProperty || e.Property == TextBlock.FontFamilyProperty
            || e.Property == TextBlock.FontSizeProperty || e.Property == TextBlock.FontWeightProperty))
        {
            Update(text);
        }
    }

    private static void Update(TextBlock text)
    {
        var words = GetText(text)?.Trim() ?? "";
        var shown = Fold(text, words, text.MaxLines);
        if (text.Text != shown) text.Text = shown;
    }

    /// <summary>
    /// How many lines <paramref name="words"/> take in full at <paramref name="text"/>'s
    /// current width, however many it is allowed to show; 0 before it has a width.
    /// </summary>
    public static int LineCount(TextBlock text, string? words)
    {
        // A line break at the very end isn't more to show.
        using var layout = Layout(text, words?.TrimEnd());
        return layout?.TextLines.Count ?? 0;
    }

    /// <summary>
    /// The words of <paramref name="words"/> that fit in <paramref name="lines"/>
    /// lines of <paramref name="text"/> with "…" after them, or all of them when they fit.
    /// </summary>
    public static string Fold(TextBlock text, string words, int lines)
    {
        if (lines <= 0) return words;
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
}
