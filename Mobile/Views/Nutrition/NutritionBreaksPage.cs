using MomentumGroves.Core.Dates;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service.Supabase;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

public class NutritionBreaksPage : ContentPage
{
    private readonly SupabaseNutritionStore _store;
    private readonly DataProvider _provider;
    private readonly int _revision;
    private readonly DatePicker _date = new() { Format = "dd MMM yyyy", MaximumDate = DateTime.MaxValue.Date };
    private readonly CheckBox _yearly = new();
    private readonly VerticalStackLayout _rows = new() { Spacing = 8 };
    private readonly Label _status = Text();
    private readonly Button _add;
    private readonly Button _reload;
    private NutritionBreaks? _snapshot;
    private bool _busy;

    /// <summary>Builds the account's list of one-time and recurring exclusions.</summary>
    /// <param name="store">Existing authenticated nutrition provider.</param>
    /// <param name="provider">Account generation for this editor.</param>
    internal NutritionBreaksPage(SupabaseNutritionStore store, DataProvider provider)
    {
        _store = store;
        _provider = provider;
        _revision = provider.AccountRevision;
        Title = "Nutrition days off";
        SetDynamicResource(BackgroundColorProperty, "CanvasColor");
        _add = Action("Add date", AddAsync, true);
        _reload = Action("Reload dates", () => UpdateAsync(null));
        var repeat = new HorizontalStackLayout { Spacing = 6, Children = { _yearly, Text("Every year") } };
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 14, Spacing = 10, Children =
                {
                    Text("Log meals if you like. These days skip assessment and contribute neither intake nor targets to the weekly balance."),
                    NutritionLayout.Section("Exclude a date", _date, repeat, _add), _status, _reload, _rows
                }
            }
        };
    }

    /// <summary>Refreshes the current account's dates when entering Settings.</summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await UpdateAsync(null);
    }

    /// <summary>Adds the selected date, optionally independent of its year.</summary>
    /// <returns>Completion of a save or duplicate notice.</returns>
    private Task AddAsync()
    {
        var key = CalendarDate.ToKey(DateOnly.FromDateTime(_date.Date));
        var date = _yearly.IsChecked ? key[5..] : key;
        if (Dates.Contains(date))
        {
            SetStatus(_status, "Already listed.");
            return Task.CompletedTask;
        }
        return UpdateAsync([.. Dates, date]);
    }

    private IReadOnlyList<string> Dates => _snapshot?.Dates ?? NutritionCalendar.Defaults;

    /// <summary>Applies confirmed settings only and leaves conflicts for explicit reload.</summary>
    /// <param name="dates">Replacement dates or null for a read.</param>
    /// <returns>Completion of the account-scoped request.</returns>
    private async Task UpdateAsync(string[]? dates)
    {
        if (_busy || _revision != _provider.AccountRevision)
        {
            return;
        }
        _busy = true;
        _rows.IsEnabled = _add.IsEnabled = _reload.IsVisible = false;
        SetStatus(_status, dates == null ? "Loading…" : "Saving…");
        try
        {
            _snapshot = await _store.BreaksAsync(dates == null ? "" : _snapshot!.Version, dates ?? []);
            if (_revision != _provider.AccountRevision)
            {
                return;
            }
            RenderDates();
            _rows.IsEnabled = _add.IsEnabled = true;
            SetStatus(_status, Dates.Count == 0 ? "No days excluded." : "Excluded dates");
        }
        catch (Exception error)
        {
            _reload.IsVisible = true;
            SetStatus(_status, error is NutritionConflictException ? "Dates changed elsewhere. Reload before editing." : Error(error), NutritionLayout.Warning);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Renders each confirmed rule with an independent remove action.</summary>
    private void RenderDates()
    {
        _rows.Children.Clear();
        foreach (var date in Dates)
        {
            var label = date;
            if (date.Length == 5)
            {
                var day = DateOnly.ParseExact("2000-" + date, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                label = $"{day:d MMM} · Every year";
            }
            var remove = Action("Remove", () => UpdateAsync(Dates.Where(key => key != date).ToArray()));
            _rows.Children.Add(NutritionLayout.Surface(NutritionLayout.Row(Text(label), remove)));
        }
    }
}
