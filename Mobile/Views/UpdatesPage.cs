using MomentumGroves.Mobile.ViewModels;
using MomentumGroves.Mobile.Views.Nutrition;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views;

internal sealed class UpdatesPage : ContentPage
{
    private readonly UpdateViewModel _model;
    private readonly Label _details = Text();
    private readonly Label _status = Text();
    private readonly Label _amount = Text("", true);
    private readonly ProgressBar _progress = new() { ProgressColor = NutritionLayout.Accent, HeightRequest = 8 };
    private readonly Button _check;
    private readonly Button _install;

    /// <summary>Builds the shared Settings and mandatory update screen.</summary>
    /// <param name="model">Shared update state.</param>
    public UpdatesPage(UpdateViewModel model)
    {
        _model = model;
        Title = "Application Updates";
        BackgroundColor = NutritionLayout.Canvas;
        _check = Action("Check for updates", model.CheckAsync);
        _install = Action("Download and install update", () => model.InstallAsync(ConfirmAsync), true);
        _status.TextColor = NutritionLayout.Accent;
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 24, Spacing = 14,
                Children =
                {
                    NutritionLayout.Surface(new VerticalStackLayout
                    {
                        Spacing = 12, Children = { _details, _status, _progress, _amount }
                    }, padding: 16),
                    _check, _install
                }
            }
        };
        Appearing += (_, _) =>
        {
            model.Changed += Render;
            Render();
        };
        Disappearing += (_, _) => model.Changed -= Render;
    }

    /// <summary>Prevents Back from leaving a required update.</summary>
    /// <returns>True when the update is required or the base page handles Back.</returns>
    protected override bool OnBackButtonPressed()
    {
        return _model.Required || base.OnBackButtonPressed();
    }

    /// <summary>Confirms installer handoff without allowing cancellation to unlock the app.</summary>
    /// <returns>Whether to proceed.</returns>
    private Task<bool> ConfirmAsync()
    {
        return DisplayAlert("Ready to install", "Android may close Momentum Groves during installation. Continue?", "Install", "Cancel");
    }

    /// <summary>Shows the update requirement, version information, actions and byte progress.</summary>
    private void Render()
    {
        Title = _model.Required ? "Update required" : "Application Updates";
        var release = _model.Latest;
        var latest = release == null ? "Unknown" : $"{release.Version} ({release.Build})";
        var size = release == null ? "—" : $"{release.Size / 1048576d:N2} MiB";
        _details.Text = $"Installed   {_model.Installed}\nLatest   {latest}\nLast check   {_model.LastCheck}\nDownload size   {size}";
        _status.Text = _model.Status;
        _check.IsEnabled = _install.IsEnabled = !_model.Blocked;
        _install.IsVisible = _model.Available;
        _install.Text = _model.Ready ? "Install update" : "Download and install update";
        _progress.IsVisible = _amount.IsVisible = _model.Downloaded.HasValue;
        if (_model.Downloaded is long bytes && release != null)
        {
            _progress.Progress = (double)bytes / release.Size;
            _amount.Text = $"{_progress.Progress:P0}   ·   {bytes / 1048576d:N2} / {size}";
        }
    }
}
