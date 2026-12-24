using MomentumGroves.Mobile.ViewModels;
using MomentumGroves.Mobile.Views.Nutrition;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views;

public class WeightHistoryPage : ContentPage
{
    private readonly WeightProgressViewModel _model;
    private readonly Func<DateOnly, Task> _edit;
    private readonly VerticalStackLayout _rows = new() { Spacing = 8 };
    private readonly Button _more;
    private int _count;
    private bool _closing;

    /// <summary>Shows the loaded registration snapshot seven days at a time.</summary>
    /// <param name="model">Parent editor's confirmed history.</param>
    /// <param name="edit">Returns the requested day to the parent form.</param>
    public WeightHistoryPage(WeightProgressViewModel model, Func<DateOnly, Task> edit)
    {
        Title = "Log Entries";
        _model = model;
        _edit = edit;
        SetDynamicResource(BackgroundColorProperty, "CanvasColor");
        _more = Action("Older entries", AppendAsync);
        var list = new VerticalStackLayout
            { Padding = 14, Spacing = 10, Children = { NutritionLayout.Heading(Title), _rows, _more } };
        var grid = new Grid
            { RowDefinitions = { new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) } };
        grid.Add(new ScrollView { Content = list });
        grid.Add(Action("Close", () => CloseAsync(null)), 0, 1);
        Content = grid;
        Append();
    }

    /// <summary>Serializes dismissal and prevents accidental replacement of an outstanding draft.</summary>
    /// <param name="day">Date to edit, or null to dismiss.</param>
    /// <returns>Completion of the modal transition.</returns>
    private async Task CloseAsync(DateOnly? day)
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        try
        {
            if (day.HasValue && _model.Current)
            {
                await _edit(day.Value);
            }
            else
            {
                await Navigation.PopModalAsync();
            }
        }
        catch (Exception error)
        {
            if (Window != null)
            {
                await DisplayAlert("Log Entries", Error(error), "Close");
            }
        }
        finally
        {
            _closing = false;
        }
    }

    /// <summary>Loads the next group without rebuilding earlier rows.</summary>
    /// <returns>Completed display action.</returns>
    private Task AppendAsync()
    {
        Append();
        return Task.CompletedTask;
    }

    /// <summary>Appends older registrations and hides the action at the end.</summary>
    private void Append()
    {
        if (_model.Days.Length == 0)
        {
            _rows.Children.Add(Text("No entries yet."));
        }

        foreach (var date in _model.Days.Skip(_count).Take(7))
        {
            var description = WeightProgressPage.Description(_model.EntryFor(date)!);
            var label = Text($"{date:d MMM yyyy}\n{description}");
            _rows.Children.Add(
                NutritionLayout.Surface(NutritionLayout.Row(label, Action("Edit", () => CloseAsync(date)))));
            _count++;
        }

        _more.IsVisible = _count < _model.Days.Length;
    }
}