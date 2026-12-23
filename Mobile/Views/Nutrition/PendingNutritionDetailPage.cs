using System.Text.Json;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service.Supabase;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed class PendingNutritionDetailPage : ContentPage
{
    private readonly SupabaseNutritionStore _store;
    private readonly PendingNutritionChange _change;
    private readonly Label _status = Text("", true);
    private bool _busy;

    /// <summary>
    /// Displays retained draft values and explicit recovery actions.
    /// </summary>
    /// <param name="store">The account-scoped nutrition queue.</param>
    /// <param name="change">The original queued change.</param>
    public PendingNutritionDetailPage(SupabaseNutritionStore store, PendingNutritionChange change)
    {
        _store = store;
        _change = change;
        Title = "Review pending change";
        var layout = new VerticalStackLayout
        {
            Padding = 16, Spacing = 10,
            Children = { Text(change.Label), Text($"{change.Date} · {change.State}", true) }
        };
        if (change.State == "Conflict")
        {
            layout.Children.Add(Text(
                "Refresh the diary and review the current values before reapplying this draft. This change will stay here until you discard it."));
        }
        else if (change.State == "Review required")
        {
            layout.Children.Add(Text(
                "An earlier registration was not confirmed and was absent when the diary was checked. Retry only if you still want it logged."));
            layout.Children.Add(Action("Allow registration retry", () => ChangeAsync(true), true));
        }

        var values = change.Arguments["entry"] ?? change.Arguments["profile"] ?? change.Arguments;
        layout.Children.Add(new Editor
        {
            Text = values.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
            IsReadOnly = true, AutoSize = EditorAutoSizeOption.TextChanges
        });
        layout.Children.Add(Action("Discard pending change", () => ChangeAsync(false), destructive: true));
        layout.Children.Add(_status);
        Content = new ScrollView { Content = layout };
    }

    /// <summary>
    /// Applies a confirmed queue management decision to this one change.
    /// </summary>
    /// <param name="retry">Whether to allow an uncertain registration to retry.</param>
    /// <returns>The update and navigation task.</returns>
    private async Task ChangeAsync(bool retry)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        NavigationPage.SetHasBackButton(this, false);
        try
        {
            var prompt = retry ? "Retry this registration with the original ID?" : "Discard this unsynchronized draft?";
            if (!await DisplayAlert("Pending change", prompt, retry ? "Allow retry" : "Discard", "Cancel"))
            {
                return;
            }

            if (retry)
            {
                await _store.RetryRegistrationAsync(_change.Id);
            }
            else
            {
                await _store.DiscardPendingAsync(_change.Id);
            }

            await Navigation.PopAsync();
        }
        catch (Exception exception)
        {
            SetStatus(_status, Error(exception), "ErrorColor");
        }
        finally
        {
            _busy = false;
            NavigationPage.SetHasBackButton(this, true);
        }
    }
}