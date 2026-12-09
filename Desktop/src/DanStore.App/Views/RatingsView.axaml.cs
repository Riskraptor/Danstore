using Avalonia.Controls;

namespace DanStore.App.Views;

/// <summary>An app's ratings and reviews, on its page.</summary>
public partial class RatingsView : UserControl
{
    /// <summary>Narrower than this, the breakdown goes above the reviews (see the styles in the .axaml).</summary>
    public const double NarrowWidth = 720;

    public RatingsView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Body.Classes.Set("narrow", e.NewSize.Width < NarrowWidth);
    }
}
