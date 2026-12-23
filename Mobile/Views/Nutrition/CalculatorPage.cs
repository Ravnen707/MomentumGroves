using System.Globalization;
using System.Text.Json;
using MomentumGroves.Core.Dates;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Core.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed class CalculatorPage : ContentPage
{
    private readonly CalculatorViewModel _model;
    private readonly DateOnly _date;
    private readonly Action<NutritionSettings> _confirmed;
    private NutritionSettings? _reviewed;
    private CancellationTokenSource? _refresh;
    private bool _visible;
    private bool _submitting;
    private bool _busy;
    private bool _example;
    private readonly VerticalStackLayout _form = new() { Padding = 12, Spacing = 6 };
    private readonly ScrollView _scroll = new();
    private readonly Label _status = Text("", true);
    private readonly VerticalStackLayout _result = new() { Spacing = 8 };
    private readonly Label _effective = Text("", true);
    private readonly Picker _sex = new() { Title = "Sex", ItemsSource = new[] { "Male", "Female" } };
    private readonly Switch _training = new();
    private readonly Switch _bmi = new();

    private readonly Entry[] _numbers =
    [
        Field("Current weight (kg)", Keyboard.Numeric), Field("Target weight (kg)", Keyboard.Numeric),
        Field("Height (cm)", Keyboard.Numeric), Field("Age (18–110)", Keyboard.Numeric),
        Field("Training days (0–7)", Keyboard.Numeric),
        Field("Calorie deficit (kcal/day)", Keyboard.Numeric), Field("Protein factor (0.8–2.5)", Keyboard.Numeric),
        Field("Fat percentage (15–45)", Keyboard.Numeric), Field("Body fat percentage (optional)", Keyboard.Numeric)
    ];

    private readonly Button _save;
    private readonly Button _reapply;
    private readonly Button _review;

    /// <summary>
    /// Builds a dated calculator using the already observed effective profile.
    /// </summary>
    /// <param name="store">The nutrition store.</param>
    /// <param name="date">The date the calculator applies to.</param>
    /// <param name="settings">The confirmed initial settings.</param>
    /// <param name="confirmed">The callback for confirmed settings.</param>
    public CalculatorPage(SupabaseNutritionStore store, DateOnly date, NutritionSettings settings,
        Action<NutritionSettings> confirmed)
    {
        _model = new(store, date, settings);
        _date = date;
        _confirmed = confirmed;
        Title = "Nutrition calculator";
        _form.Children.Add(NutritionLayout.Heading($"Targets for {date:d}"));
        _form.Children.Add(_effective);
        _form.Children.Add(NutritionLayout.Section(NutritionLayout.IconHeading("Your details", NutritionSymbol.Health),
            NutritionLayout.Row(NutritionLayout.Input("Current weight", _numbers[0], "kg"),
                NutritionLayout.Input("Target weight", _numbers[1], "kg")),
            NutritionLayout.Row(NutritionLayout.Input("Height", _numbers[2], "cm"),
                NutritionLayout.Input("Age (18\u2013110)", _numbers[3], "yr")),
            NutritionLayout.Input("Sex", _sex),
            NutritionLayout.Input("Body fat (optional)", _numbers[8], "%"),
            ToggleRow("Include BMI", _bmi)));
        _form.Children.Add(NutritionLayout.Section(
            NutritionLayout.IconHeading("Activity and targets", NutritionSymbol.Calculator),
            ToggleRow("Include training", _training),
            NutritionLayout.Row(NutritionLayout.Input("Training days (0\u20137)", _numbers[4]),
                NutritionLayout.Input("Daily deficit", _numbers[5], "kcal")),
            NutritionLayout.Row(NutritionLayout.Input("Protein factor", _numbers[6], "g/kg"),
                NutritionLayout.Input("Fat percentage", _numbers[7], "%"))));
        _form.Children.Add(Action("Calculate preview", PreviewAsync));
        _form.Children.Add(_result);
        _save = Action("Save dated targets", SaveAsync, true);
        _form.Children.Add(_save);
        _form.Children.Add(NutritionLayout.Row(Action("Reload settings", RefreshFormAsync),
            Action("Try example", ExampleAsync)));
        _reapply = Action("Use reviewed version with my inputs", ReapplyAsync);
        _reapply.IsVisible = false;
        _form.Children.Add(_reapply);
        _review = Action("Refresh and review save", ReviewAsync);
        _review.IsVisible = false;
        _form.Children.Add(_review);
        _form.Children.Add(_status);
        _scroll.Content = _form;
        Content = _scroll;
        ApplySettings(settings);
        Fill(settings.Target?.Profile ?? (settings.Profile.Count > 0
            ? settings.Profile.Deserialize<NutritionProfile>(SupabaseNutritionStore.Json)
            : null));
    }

    /// <summary>
    /// Pairs a settings switch with its visible and accessible label.
    /// </summary>
    /// <param name="label">The toggle label.</param>
    /// <param name="toggle">The existing switch.</param>
    /// <returns>The labeled row.</returns>
    private static View ToggleRow(string label, Switch toggle)
    {
        SemanticProperties.SetDescription(toggle, label);
        var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        var caption = Text(label);
        caption.VerticalOptions = LayoutOptions.Center;
        row.Add(caption, 0);
        row.Add(toggle, 1);
        return row;
    }

    /// <summary>
    /// Enables feedback while the calculator is visible.
    /// </summary>
    protected override void OnAppearing()
    {
        base.OnAppearing();
        _visible = true;
    }

    /// <summary>
    /// Keeps the form attached while a submitted write awaits confirmation.
    /// </summary>
    /// <returns>Whether back navigation was handled.</returns>
    protected override bool OnBackButtonPressed()
    {
        return _submitting || base.OnBackButtonPressed();
    }

    /// <summary>
    /// Cancels an obsolete settings read while allowing writes to finish.
    /// </summary>
    protected override void OnDisappearing()
    {
        _visible = false;
        _refresh?.Cancel();
        base.OnDisappearing();
    }

    /// <summary>
    /// Populates the form from a confirmed or example profile.
    /// </summary>
    /// <param name="profile">The source profile, if present.</param>
    private void Fill(NutritionProfile? profile)
    {
        double?[] values = profile is null
            ? [null, null, null, null, 0, 0, null, null, null]
            :
            [
                profile.Weight, profile.TargetWeight, profile.Height, profile.Age, profile.TrainingDays,
                profile.Deficit,
                profile.ProteinFactor, profile.FatPercent, profile.BodyFatPercent
            ];
        for (var index = 0; index < _numbers.Length; index++)
        {
            _numbers[index].Text = values[index]?.ToString(CultureInfo.CurrentCulture);
        }

        _sex.SelectedIndex = profile?.Sex switch { "male" => 0, "female" => 1, _ => -1 };
        _training.IsToggled = profile?.IncludeTraining ?? false;
        _bmi.IsToggled = profile?.IncludeBmi ?? false;
    }

    /// <summary>
    /// Reads calculator input and checks integer-only values.
    /// </summary>
    /// <returns>The profile represented by the form.</returns>
    private NutritionProfile ReadProfile()
    {
        var age = ReadNumber(_numbers[3])!.Value;
        var days = ReadNumber(_numbers[4])!.Value;
        if (age != Math.Truncate(age) || days != Math.Truncate(days) || age is < 18 or > 110 || days is < 0 or > 7 ||
            _sex.SelectedIndex < 0)
        {
            throw new DataStoreException("Choose sex, an age from 18 to 110 and whole training days from 0 to 7.");
        }

        return new(ReadNumber(_numbers[0])!.Value, ReadNumber(_numbers[1])!.Value, ReadNumber(_numbers[2])!.Value,
            (int)age, _sex.SelectedIndex == 0 ? "male" : "female", _bmi.IsToggled, _training.IsToggled, (int)days,
            ReadNumber(_numbers[5])!.Value, ReadNumber(_numbers[8], true), ReadNumber(_numbers[6])!.Value,
            ReadNumber(_numbers[7])!.Value);
    }

    /// <summary>
    /// Calculates a preview locally without saving or changing historical data.
    /// </summary>
    /// <returns>The preview and scrolling task.</returns>
    private async Task PreviewAsync()
    {
        try
        {
            RenderCalculation(NutritionCalculator.Calculate(ReadProfile()));
            SetStatus(_status, _example ? "Example preview. Reload saved settings to leave example mode." : "Preview");
            await _scroll.ScrollToAsync(_result, ScrollToPosition.Start, true);
        }
        catch (Exception exception)
        {
            SetStatus(_status, Error(exception), "ErrorColor");
        }
    }

    /// <summary>
    /// Renders the calculated targets, ranges and statistics.
    /// </summary>
    /// <param name="value">The preview or confirmed calculation.</param>
    private void RenderCalculation(NutritionCalculation value)
    {
        var bands = NutritionCalculator.Bands(value.Target, null);
        _result.Children.Clear();
        _result.Children.Add(NutritionLayout.Heading("Results"));
        _result.Children.Add(NutritionLayout.TargetMetric(bands[0]));
        _result.Children.Add(NutritionLayout.Row(
            NutritionLayout.Section("BMR", Text($"{value.Bmr:0} kcal")),
            NutritionLayout.Section("Maintenance", Text($"{value.Maintenance:0} kcal"))));
        _result.Children.Add(NutritionLayout.Row(NutritionLayout.TargetMetric(bands[1]),
            NutritionLayout.TargetMetric(bands[2])));
        _result.Children.Add(NutritionLayout.Row(NutritionLayout.TargetMetric(bands[3]),
            NutritionLayout.TargetMetric(bands[4])));

        var statistics = new VerticalStackLayout { Spacing = 6 };
        statistics.Children.Add(Text(
            $"Protein {value.MacroShares[0]:0}%  \u00b7  Carbs {value.MacroShares[1]:0}%  \u00b7  Fat {value.MacroShares[2]:0}%"));
        if (value.Bmi is double bmi)
        {
            statistics.Children.Add(Text($"BMI {bmi:0.00} \u00b7 {value.BmiCategory}"));
        }

        if (value.WeeklyLoss is double loss)
        {
            statistics.Children.Add(Text($"Estimated weekly weight loss {loss:0.00} kg"));
        }

        _result.Children.Add(NutritionLayout.Section("Energy shares", statistics));
    }

    /// <summary>
    /// Opens a local example with saving disabled.
    /// </summary>
    /// <returns>The preview task.</returns>
    private Task ExampleAsync()
    {
        _example = true;
        _save.IsEnabled = false;
        _reapply.IsVisible = false;
        _review.IsVisible = false;
        Fill(new(80, 75, 180, 35, "male", true, true, 3, 300, null, 1.6, 30));
        return PreviewAsync();
    }

    /// <summary>
    /// Updates the confirmed target without replacing draft fields.
    /// </summary>
    /// <param name="settings">The confirmed settings.</param>
    private void ApplySettings(NutritionSettings settings)
    {
        _model.Apply(settings);
        _effective.Text = NutritionLayout.EffectiveTarget(settings, "Saved target effective");
        if (settings.Target is { } target)
        {
            RenderCalculation(NutritionCalculator.Describe(target));
        }
        else
        {
            _result.Children.Clear();
        }
    }

    /// <summary>
    /// Reloads the form from the server after asking before replacing current inputs.
    /// </summary>
    /// <returns>The refresh task.</returns>
    private async Task RefreshFormAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            if (!await DisplayAlert("Reload calculator?", "Replace the inputs with the saved profile for this date?",
                    "Reload", "Keep inputs"))
            {
                return;
            }

            var settings = await ReadLatestAsync();
            if (settings is not null)
            {
                ApplySettings(settings);
                _confirmed(settings);
                Fill(settings.Target?.Profile ?? (settings.Profile.Count > 0
                    ? settings.Profile.Deserialize<NutritionProfile>(SupabaseNutritionStore.Json)
                    : null));
                _example = false;
                _reviewed = null;
                _reapply.IsVisible = false;
                SetStatus(_status, "");
            }
        }
        catch (Exception exception)
        {
            if (_visible)
            {
                SetStatus(_status, Error(exception), "ErrorColor");
            }
        }
        finally
        {
            _busy = false;
            UpdateSaveActions();
        }
    }

    /// <summary>
    /// Reads the latest settings while this calculator remains visible.
    /// </summary>
    /// <returns>The confirmed settings, or null if the read was cancelled.</returns>
    private async Task<NutritionSettings?> ReadLatestAsync()
    {
        if (!_visible)
        {
            return null;
        }

        using var request = new CancellationTokenSource();
        _refresh = request;
        try
        {
            var settings = await _model.ReadAsync(request.Token);
            return request.IsCancellationRequested || !_visible ? null : settings;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            _refresh = null;
        }
    }

    /// <summary>
    /// Saves the entered profile against the originally observed version.
    /// </summary>
    /// <returns>The save and any reconciliation task.</returns>
    private async Task SaveAsync()
    {
        if (_busy || _example || _reviewed is not null || _model.Unconfirmed is not null)
        {
            return;
        }

        NutritionProfile profile;
        try
        {
            profile = ReadProfile();
            NutritionCalculator.Calculate(profile);
        }
        catch (Exception exception)
        {
            SetStatus(_status, Error(exception), "ErrorColor");
            return;
        }

        _busy = true;
        _form.IsEnabled = false;
        _submitting = true;
        NavigationPage.SetHasBackButton(this, false);
        SetStatus(_status, "Saving targets…");
        try
        {
            var saved = await _model.SaveAsync(profile);
            ApplySettings(saved);
            _confirmed(saved);
            SetStatus(_status, "Dated targets saved.");
        }
        catch (NutritionQueuedException exception)
        {
            SetStatus(_status, exception.Message, "ErrorColor");
            if (_visible)
            {
                await Navigation.PopAsync();
            }
        }
        catch (Exception exception)
        {
            if (_visible)
            {
                await ReviewFailureAsync(profile, exception);
            }
        }
        finally
        {
            _submitting = false;
            NavigationPage.SetHasBackButton(this, true);
            _busy = false;
            _form.IsEnabled = true;
            UpdateSaveActions();
        }
    }

    /// <summary>
    /// Reconciles an unconfirmed save and presents a newer saved target for explicit review.
    /// </summary>
    /// <param name="profile">The intended profile.</param>
    /// <param name="failure">The save failure.</param>
    /// <returns>The reconciliation task.</returns>
    private async Task ReviewFailureAsync(NutritionProfile profile, Exception failure)
    {
        SetStatus(_status, Error(failure), "ErrorColor");
        try
        {
            var latest = await ReadLatestAsync();
            if (latest is null)
            {
                return;
            }

            _confirmed(latest);
            if (latest.EffectiveDate == CalendarDate.ToKey(_date) && latest.Target?.Profile == profile)
            {
                ApplySettings(latest);
                SetStatus(_status, "The saved target was confirmed on refresh.");
            }
            else if (latest.Version != _model.Confirmed.Version)
            {
                _reviewed = latest;
                _reapply.IsVisible = true;
                var profileText = latest.Target?.Profile ??
                                  latest.Profile.Deserialize<NutritionProfile>(SupabaseNutritionStore.Json);
                SetStatus(_status, $"{Error(failure)}\nSaved profile: {profileText}", "ErrorColor");
                if (latest.Target is { } target)
                {
                    RenderCalculation(NutritionCalculator.Describe(target));
                }
                else
                {
                    _result.Children.Clear();
                    _result.Children.Add(Text("No saved target for this date.", true));
                }
            }
            else
            {
                _model.Apply(latest);
                SetStatus(_status,
                    "The refreshed target did not change. Your inputs are still here. Tap Save dated targets to retry.",
                    NutritionLayout.Warning);
            }
        }
        catch (Exception refreshError)
        {
            SetStatus(_status, $"{Error(failure)} Refresh failed. {Error(refreshError)}", "ErrorColor");
        }
    }

    /// <summary>
    /// Enables the actions appropriate for the current save and review state.
    /// </summary>
    private void UpdateSaveActions()
    {
        _save.IsEnabled = !_example && _model.Unconfirmed is null && _reviewed is null;
        _reapply.IsVisible = !_example && _reviewed is not null;
        _review.IsVisible = !_example && _model.Unconfirmed is not null && _reviewed is null;
    }

    /// <summary>
    /// Retries reconciliation without discarding the user's calculator inputs.
    /// </summary>
    /// <returns>The reconciliation task.</returns>
    private async Task ReviewAsync()
    {
        if (_busy || _model.Unconfirmed is not { } profile)
        {
            return;
        }

        _busy = true;
        try
        {
            await ReviewFailureAsync(profile, new DataStoreException("The previous save has not been confirmed."));
        }
        finally
        {
            _busy = false;
            UpdateSaveActions();
        }
    }

    /// <summary>
    /// Uses the reviewed version only after the user explicitly accepts it.
    /// </summary>
    /// <returns>A completed task after enabling a new save attempt.</returns>
    private Task ReapplyAsync()
    {
        if (!_busy && !_example && _reviewed is { } reviewed)
        {
            _model.Apply(reviewed);
            _reviewed = null;
            _reapply.IsVisible = false;
            _save.IsEnabled = true;
            SetStatus(_status, "Your inputs were kept. Tap Save dated targets to reapply them.");
        }

        return Task.CompletedTask;
    }
}