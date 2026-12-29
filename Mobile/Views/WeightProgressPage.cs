using System.Globalization;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Models;
using MomentumGroves.Mobile.ViewModels;
using MomentumGroves.Mobile.Views.Nutrition;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionLayout;

namespace MomentumGroves.Mobile.Views;

public class WeightProgressPage : ContentPage
{
    private readonly WeightProgressViewModel _model;
    private readonly ScrollView _scroll = new();
    private readonly VerticalStackLayout _body = new() { Spacing = 10, IsVisible = false };
    private readonly Label _message = Text();
    private readonly Label _latest = Text();
    private readonly Label _final = Text();
    private readonly Label _remaining = Text();
    private readonly CheckBox _enabled = new();
    private readonly Entry _milestone = Field("Milestone (kg)", Keyboard.Numeric);

    private readonly DatePicker _date = new()
    {
        MinimumDate = DateTime.MinValue, MaximumDate = DateTime.MaxValue.Date, Date = DateTime.Today,
        Format = "dd MMM yyyy"
    };

    private readonly RadioButton _weighed = new() { Content = "Weighed", IsChecked = true };
    private readonly RadioButton _skipped = new() { Content = "Not weighed" };
    private readonly Entry _weight = Field("Weight (kg)", Keyboard.Numeric);
    private readonly Label _registration = Text("", true);
    private readonly Button _delete;
    private readonly View _log;
    private readonly WeightGraph _gauge = new();
    private readonly Label _category = Text();
    private readonly Label _reference = Text("WHO reference");

    private readonly Label _explanation =
        Text("Adult BMI is a screening estimate, not a diagnosis or direct measure of body fat.", true);

    private readonly WeightGraph _chart = new();
    private readonly Label _range = Text();
    private readonly Label _target = Text();
    private readonly Label _detail = Text();
    private readonly Button _next;
    private readonly Button _today;
    private readonly Button _reload;
    private int _offset;
    private bool _binding;
    private bool _busy;
    private bool _dirty;
    private bool _goalDirty;
    private bool _historyOpen;

    /// <summary>Builds the Training section editor and its two responsive charts.</summary>
    /// <param name="model">Provider-scoped registration and goal state.</param>
    public WeightProgressPage(WeightProgressViewModel model)
    {
        _model = model;
        Title = "Weight Progress";
        SetDynamicResource(BackgroundColorProperty, "CanvasColor");
        _delete = Action("Delete selected date", DeleteAsync, destructive: true);
        _next = Action("Next", () => PeriodAsync(_offset + 1));
        _today = Action("Today", () => PeriodAsync(0));
        _reload = Action("Reload saved values", ReloadAsync);
        _weighed.GroupName = _skipped.GroupName = Guid.NewGuid().ToString("N");
        _log = Section("Log weight", Row(_date, _registration), Row(WeightOption(_weighed), WeightOption(_skipped)),
            _weight,
            Row(Action("Save entry", () => ApplyAsync(_skipped.IsChecked ? "skipped" : "weighed"), true), _delete));
        BuildContent();
        BindEditor();
    }

    /// <summary>Frames a native radio control with the current day’s selection colours.</summary>
    /// <param name="option">Registration choice whose checked state drives the styling.</param>
    /// <returns>A rounded, full-width touch target.</returns>
    private static View WeightOption(RadioButton option)
    {
        option.BackgroundColor = Colors.Transparent;
        option.MinimumHeightRequest = 48;
        option.FontSize = 13;
        var frame = Surface(option, padding: 0);
        StyleWeightOption(frame, option);
        option.CheckedChanged += (_, _) => StyleWeightOption(frame, option);
        return frame;
    }

    /// <summary>Updates the selection outline and tint without replacing the control.</summary>
    /// <param name="frame">The option’s rounded surface.</param>
    /// <param name="option">The current radio selection.</param>
    private static void StyleWeightOption(Border frame, RadioButton option)
    {
        frame.SetDynamicResource(BackgroundColorProperty, option.IsChecked ? "HighlightColor" : "ButtonColor");
        frame.SetDynamicResource(Border.StrokeProperty, option.IsChecked ? "AccentBrush" : "LineBrush");
        option.SetDynamicResource(RadioButton.TextColorProperty, option.IsChecked ? "CheckColor" : Ink);
    }

    /// <summary>Places the overview, editor, graphics and history action in one scrolling column.</summary>
    private void BuildContent()
    {
        _body.Children.Add(Row(Section("Latest weigh-in", _latest), Section("Final goal", _final)));
        _body.Children.Add(Section("Milestone", new HorizontalStackLayout
            {
                Spacing = 6, Children = { _enabled, Text("Use milestone") }
            },
            Row(_milestone, Action("Save milestone", () => ApplyAsync("milestone"))), _remaining));
        _body.Children.Add(_log);
        _reference.TextDecorations = TextDecorations.Underline;
        var open = new TapGestureRecognizer();
        open.Tapped += async (_, _) => await OpenReferenceAsync();
        _reference.GestureRecognizers.Add(open);
        _body.Children.Add(Section("Body mass index (BMI)", _gauge, _category, _explanation, _reference));
        _body.Children.Add(Section("Weight chart", _range,
            Row(Action("Previous", () => PeriodAsync(_offset - 1)), _today, _next),
            _target, _chart, _detail));
        _body.Children.Add(Action("Log Entries", HistoryAsync));
        _scroll.Content = new VerticalStackLayout
        {
            Padding = 14, Spacing = 8, Children = { _message, _reload, _body }
        };
        Content = _scroll;
    }

    /// <summary>Tracks user edits separately from state restored after a provider read.</summary>
    private void BindEditor()
    {
        _date.DateSelected += (_, _) => LoadDay();
        _skipped.CheckedChanged += (_, args) =>
        {
            _weight.IsVisible = !args.Value;
            _dirty |= !_binding;
        };
        _weight.TextChanged += (_, _) => _dirty |= !_binding;
        _milestone.TextChanged += (_, _) => _goalDirty |= !_binding;
        _enabled.CheckedChanged += async (_, args) =>
        {
            if (!_binding && !_busy)
            {
                await ApplyAsync(args.Value ? "enable" : "disable");
            }
        };
        _chart.Selected += point =>
            _detail.Text = $"{point.Date:d MMM yyyy} · Measured {Kg(point.Kg)} · Estimated trend {Kg(point.Trend)}";
        _chart.RangeChanged += (start, end) =>
        {
            _range.Text = $"{start:d MMM yyyy} – {end:d MMM yyyy}";
            _today.IsEnabled = _offset != 0 || start != end.AddMonths(-1);
            _detail.Text = "Blue · Measured   Orange · Estimated trend\nPinch to zoom. Tap a point for details.";
        };
    }

    /// <summary>Refreshes clean views without rebasing unsaved edits onto a newer revision.</summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!_historyOpen && !_dirty && !_goalDirty && _model.Current)
        {
            await ApplyAsync("read");
        }
    }

    /// <summary>Gets the selected local day without UTC conversion.</summary>
    private DateOnly Day => DateOnly.FromDateTime(_date.Date);

    /// <summary>Confirms replacement of an outstanding draft.</summary>
    /// <returns>Completion of the requested refresh.</returns>
    private async Task ReloadAsync()
    {
        if ((_dirty || _goalDirty) && !await DisplayAlert("Reload", "Discard unsaved edits?", "Reload", "Cancel"))
        {
            return;
        }

        await ApplyAsync("read");
    }

    /// <summary>Confirms deletion of the displayed registration.</summary>
    /// <returns>Completion of the conditional delete.</returns>
    private async Task DeleteAsync()
    {
        var day = Day;
        if (await DisplayAlert("Delete entry", $"Delete entry for {day:d MMM yyyy}?", "Delete", "Cancel") && day == Day)
        {
            await ApplyAsync("delete");
        }
    }

    /// <summary>Serializes actions and retains the draft and revision on failure.</summary>
    /// <param name="operation">Weight or goal action.</param>
    /// <returns>Completion of state and feedback updates.</returns>
    private async Task ApplyAsync(string operation)
    {
        if (_busy || !_model.Current)
        {
            return;
        }

        _busy = true;
        _body.IsEnabled = _reload.IsEnabled = false;
        _reload.IsVisible = false;
        _message.IsVisible = true;
        SetStatus(_message, operation == "read" ? "Loading weight progress…" : "Saving…");
        try
        {
            var kg = operation switch
            {
                "weighed" => ReadNumber(_weight),
                "milestone" => ReadNumber(_milestone),
                _ => null
            };
            await _model.ApplyAsync(operation, Day, kg);
            if (_model.Current)
            {
                Render(operation);
            }
        }
        catch (Exception error)
        {
            _binding = true;
            _enabled.IsChecked = _model.Enabled;
            _binding = false;
            _message.IsVisible = _reload.IsVisible = true;
            SetStatus(_message,
                error is NutritionConflictException ? "Data changed elsewhere. Reload before saving." : Error(error),
                Warning);
            await _scroll.ScrollToAsync(0, 0, false);
        }
        finally
        {
            _body.IsEnabled = _reload.IsEnabled = true;
            _busy = false;
        }
    }

    /// <summary>Refreshes all dependent panels without discarding unrelated edits.</summary>
    /// <param name="operation">Confirmed change.</param>
    private void Render(string operation)
    {
        _body.IsVisible = true;
        SetStatus(_message, _model.Cloud ? "Saved to Supabase." : "On this phone only.");
        _message.IsVisible = !_model.Cloud || operation != "read";
        if (operation is "read" or "weighed" or "skipped" or "delete")
        {
            LoadDay();
        }

        _binding = true;
        _enabled.IsChecked = _model.Enabled;
        if (!_goalDirty || operation is "read" or "milestone")
        {
            var goals = _model.Goals;
            var value = double.IsFinite(goals.Next) ? goals.Next : goals.Lowest;
            _milestone.Text = double.IsFinite(value) ? value.ToString(CultureInfo.CurrentCulture) : "";
            _goalDirty = false;
        }

        _binding = false;
        RenderOverview();
        RenderBmi();
        DrawMonth();
    }

    /// <summary>Loads the stored status for the date, keeping absent days distinct.</summary>
    private void LoadDay()
    {
        _binding = true;
        var entry = _model.EntryFor(Day);
        _skipped.IsChecked = entry?.Status == "skipped";
        _weighed.IsChecked = !_skipped.IsChecked;
        _registration.Text = entry == null ? "No registration" : Description(entry);
        _weight.Text = entry is { Status: "weighed", Weight: { } kg } ? kg.ToString(CultureInfo.CurrentCulture) : "";
        _weight.IsVisible = !_skipped.IsChecked;
        _delete.IsEnabled = entry != null;
        _dirty = _binding = false;
    }

    /// <summary>Formats the latest measurement and the active milestone or calculator goal.</summary>
    private void RenderOverview()
    {
        var latest = _model.Latest;
        _latest.Text = latest == null ? "No weigh-ins yet" : $"{Kg(latest.Kg)}\n{latest.Date:d MMM yyyy}";
        var goals = _model.Goals;
        var tracking = _model.Enabled && double.IsFinite(goals.Next);
        _final.Text = double.IsFinite(goals.Final) ? Kg(goals.Final) : "Not set";
        if (latest != null && double.IsFinite(goals.Final))
        {
            _final.Text += $"\n{Kg(Math.Max(0, latest.Kg - goals.Final))} remaining to goal";
        }

        var forecast = _model.Forecast;
        if (double.IsFinite(goals.Target))
        {
            _latest.Text += "\n" + (forecast.Status switch
            {
                "estimated" => $"Estimated goal {forecast.Date:MMMM yyyy} · {NutritionPrecision.Field(forecast.WeeklyRate):0.##} kg/week",
                "reached" => "Goal reached",
                "stalled" => "No clear weight loss trend",
                _ => "Cannot estimate yet"
            });
        }

        if (tracking)
        {
            _remaining.Text = $"{Kg(Math.Max(0, (latest?.Kg ?? goals.Next) - goals.Next))} remaining to milestone";
            return;
        }

        _remaining.Text = !double.IsFinite(goals.Lowest) ? "Set a milestone" :
            double.IsFinite(goals.Next) ? "Enable to track your milestone" : "Milestone reached";
    }

    /// <summary>Shows the calculator fallback only when no weigh-in exists.</summary>
    private void RenderBmi()
    {
        _gauge.Gauge(_model.Bmi);
        _reference.IsVisible = _explanation.IsVisible = _model.Bmi.HasValue;
        if (!_model.Bmi.HasValue)
        {
            _category.Text = !_model.Cloud ? "Calculator profile unavailable in standalone mode." :
                _model.ShowBmi ? "Enter a valid calculator weight and height." :
                "Enable Include BMI in the Health & Nutrition Calculator.";
            return;
        }

        var source = _model.Latest is { } latest
            ? $"Latest weigh-in: {latest.Date:d MMM yyyy}"
            : "Saved calculator weight (no weigh-ins yet)";
        _category.Text = $"{NutritionCalculator.BmiCategory(_model.Bmi)} · {source}";
    }

    /// <summary>Opens the same screening reference as the browser gauge.</summary>
    /// <returns>Completion of the browser request.</returns>
    private async Task OpenReferenceAsync()
    {
        try
        {
            await Browser.Default.OpenAsync("https://www.who.int/news-room/fact-sheets/detail/obesity-and-overweight");
        }
        catch (Exception)
        {
            await DisplayAlert("BMI", "Could not open the WHO reference.", "Close");
        }
    }

    /// <summary>Changes the visible period independently of the editor date.</summary>
    /// <param name="offset">Month relative to today.</param>
    /// <returns>Completed rendering action.</returns>
    private Task PeriodAsync(int offset)
    {
        _offset = Math.Min(0, offset);
        DrawMonth();
        return Task.CompletedTask;
    }

    /// <summary>Draws the trailing month or a period ending on a previous month end.</summary>
    private void DrawMonth()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var end = _offset == 0 ? today : new DateOnly(today.Year, today.Month, 1).AddMonths(_offset + 1).AddDays(-1);
        _range.Text = $"{end.AddMonths(-1):d MMM yyyy} – {end:d MMM yyyy}";
        _next.IsEnabled = _today.IsEnabled = _offset < 0;
        var target = _model.Goals.Target;
        var outside = _chart.Plot(_model.Points, end, target);
        _target.Text = double.IsFinite(target)
            ? $"Target: {Kg(target)}" + (outside ? " · outside chart range" : "")
            : "";
        _target.IsVisible = double.IsFinite(target);
        _detail.Text = _chart.IsVisible
            ? "Blue · Measured   Orange · Estimated trend\nPinch to zoom. Tap a point for details."
            : "No weigh-ins in the selected month.";
    }

    /// <summary>Opens a paged history over the existing Training stack.</summary>
    /// <returns>Completion of modal presentation.</returns>
    private async Task HistoryAsync()
    {
        if (_historyOpen || !_model.Current)
        {
            return;
        }

        _historyOpen = true;
        try
        {
            var history = new WeightHistoryPage(_model, EditAsync);
            history.Disappearing += (_, _) => _historyOpen = false;
            await Navigation.PushModalAsync(history);
        }
        catch (Exception error)
        {
            _historyOpen = false;
            await DisplayAlert("Log Entries", Error(error), "Close");
        }
    }

    /// <summary>Returns to the existing editor and focuses the selected registration.</summary>
    /// <param name="day">History date.</param>
    /// <returns>Completion of dismissal and scrolling.</returns>
    private async Task EditAsync(DateOnly day)
    {
        if (_dirty && Navigation.ModalStack.LastOrDefault() is Page modal &&
            !await modal.DisplayAlert("Edit registration", "Discard unsaved weight changes?", "Edit", "Cancel"))
        {
            return;
        }

        await Navigation.PopModalAsync();
        _date.Date = day.ToDateTime(TimeOnly.MinValue);
        LoadDay();
        await _scroll.ScrollToAsync(_log, ScrollToPosition.Start, true);
    }

    /// <summary>Formats measurements with at most two decimal places.</summary>
    /// <param name="value">Kilograms.</param>
    /// <returns>Display value with unit.</returns>
    public static string Kg(double value)
    {
        return value.ToString("0.##", CultureInfo.InvariantCulture) + " kg";
    }

    /// <summary>Formats one stored registration for the log and editor.</summary>
    /// <param name="entry">Saved day.</param>
    /// <returns>Weight or explicit skipped status.</returns>
    public static string Description(WeightEntry entry)
    {
        return entry is { Status: "weighed", Weight: { } kg } ? Kg(kg) : "Not weighed";
    }
}
