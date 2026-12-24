using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using DanStore.App.Services;
using DanStore.App.ViewModels;

namespace DanStore.App.Views;

/// <summary>
/// A package's page. Behind its header, the app's own artwork softened (its
/// first screenshot, else its icon), like the Store's app pages.
/// </summary>
public partial class PackageDetailsView : UserControl
{
    private PackageDetailsViewModel? _vm;
    private string? _backdropUrl;
    private Bitmap? _backdrop;

    public PackageDetailsView() => InitializeComponent();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PropertyChanged -= OnChanged;
        _vm = DataContext as PackageDetailsViewModel;
        if (_vm is not null) _vm.PropertyChanged += OnChanged;
        ShowBackdrop();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ShowBackdrop();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        BackdropImage.Source = null;
        _backdrop?.Dispose();
        (_backdrop, _backdropUrl) = (null, null);
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PackageDetailsViewModel.HasScreenshots) or nameof(PackageDetailsViewModel.IconUrl)) ShowBackdrop();
    }

    /// <summary>The artwork behind the header, blurred once, away from the UI thread.</summary>
    private async void ShowBackdrop()
    {
        var url = _vm is not null && VisualRoot is not null ? _vm.Screenshots.FirstOrDefault() ?? _vm.IconUrl : null;
        if (url == _backdropUrl || AppServices.CurrentOrNull is not { } services) return;
        _backdropUrl = url;
        BackdropImage.Opacity = 0;
        BackdropImage.Source = null;
        _backdrop?.Dispose();
        _backdrop = null;
        if (url is null) return;
        try
        {
            if (await services.Images.LoadAsync(url, 480) is not { } picture || url != _backdropUrl) return;
            var blurred = await Task.Run(() => HeroBackdrop.Render(picture));
            if (blurred is null || url != _backdropUrl)
            {
                blurred?.Dispose();
                return;
            }
            _backdrop = blurred;
            BackdropImage.Source = blurred;
            BackdropImage.Opacity = 0.5;
        }
        catch (Exception ex)
        {
            Core.Log.Info($"No backdrop from {url}: {Core.Log.Causes(ex)}");
        }
    }
}
