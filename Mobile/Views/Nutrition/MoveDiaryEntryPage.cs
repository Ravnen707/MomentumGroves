using MomentumGroves.Mobile.Data;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed class MoveDiaryEntryPage : ContentPage
{
    private readonly DatePicker _destination = new();
    private readonly Label _status = Text("", true);
    private readonly Func<DateOnly, Task> _move;
    private readonly Button _submit;
    private bool _busy;

    /// <summary>
    /// Builds an atomic date-change editor for the selected entry.
    /// </summary>
    /// <param name="name">The entry being moved.</param>
    /// <param name="date">Its current date.</param>
    /// <param name="move">The versioned date-change operation.</param>
    /// <param name="copy">Whether the operation retains the source entry.</param>
    public MoveDiaryEntryPage(string name, DateOnly date, Func<DateOnly, Task> move, bool copy = false)
    {
        _move = move;
        Title = copy ? "Copy diary entry" : "Move diary entry";
        _destination.MinimumDate = DateTime.MinValue;
        _destination.MaximumDate = DateTime.MaxValue.Date;
        _destination.Date = date.ToDateTime(TimeOnly.MinValue);
        SemanticProperties.SetDescription(_destination, "Destination date");
        _submit = Action(copy ? "Copy entry" : "Move entry", SaveAsync, true);
        var form = new VerticalStackLayout
        {
            Padding = 16, Spacing = 12,
            Children =
            {
                Text(name), Text($"Current date {date:d}", true), Text("Destination date"), _destination, _submit,
                _status
            }
        };
        Content = new ScrollView { Content = form };
    }

    /// <summary>
    /// Keeps the move screen attached while its operation is pending.
    /// </summary>
    /// <returns>Whether back navigation was handled.</returns>
    protected override bool OnBackButtonPressed()
    {
        return _busy || base.OnBackButtonPressed();
    }

    /// <summary>
    /// Requests the date change once and returns after confirmation or durable queuing.
    /// </summary>
    /// <returns>The move and navigation task.</returns>
    private async Task SaveAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        _submit.IsEnabled = _destination.IsEnabled = false;
        NavigationPage.SetHasBackButton(this, false);
        try
        {
            await _move(DateOnly.FromDateTime(_destination.Date));
            await Navigation.PopAsync();
        }
        catch (NutritionQueuedException)
        {
            await Navigation.PopAsync();
        }
        catch (Exception exception)
        {
            SetStatus(_status, Error(exception), "ErrorColor");
        }
        finally
        {
            _busy = false;
            _submit.IsEnabled = _destination.IsEnabled = true;
            NavigationPage.SetHasBackButton(this, true);
        }
    }
}
