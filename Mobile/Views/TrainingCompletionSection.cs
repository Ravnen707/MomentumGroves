using MomentumGroves.Core.Training;
using Microsoft.Maui.Layouts;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Supabase;
using static MomentumGroves.Mobile.DTO.TrainingData;

namespace MomentumGroves.Mobile.Views;

internal sealed class TrainingCompletionSection : VerticalStackLayout
{
    private readonly SupabaseTrainingStore _store;
    private readonly Label _week = new() { TextColor = Nutrition.NutritionLayout.Ink, FontSize = 14 };
    private readonly Label _status = new() { TextColor = Nutrition.NutritionLayout.Muted, FontSize = 13 };

    private readonly FlexLayout _boxes = new()
        { Wrap = FlexWrap.Wrap, AlignItems = FlexAlignItems.Stretch, IsEnabled = false };

    private CancellationTokenSource? _read;
    private Task? _readTask;
    private DateOnly _weekStart;
    private bool _visible, _saving, _refreshAfterSave;
    private bool _changeNeedsRetry;

    /// <summary>
    /// Creates the compact dashboard completion section for cloud training.
    /// </summary>
    /// <param name="store">The authenticated Supabase training store.</param>
    public TrainingCompletionSection(SupabaseTrainingStore store)
    {
        _store = store;
        Spacing = 6;
        Margin = new Thickness(0, 0, 0, 12);
        Children.Add(_week);
        Children.Add(_boxes);
        Children.Add(_status);
    }

    /// <summary>
    /// Shows the section and refreshes the current local week.
    /// </summary>
    /// <returns>The completion refresh task.</returns>
    public Task ShowAsync()
    {
        _visible = true;
        return RefreshAsync();
    }

    /// <summary>
    /// Clears the displayed account data and cancels any obsolete read.
    /// </summary>
    public void Hide()
    {
        _visible = false;
        _changeNeedsRetry = false;
        _boxes.IsEnabled = false;
        _read?.Cancel();
        _boxes.Children.Clear();
        SetStatus("");
    }

    /// <summary>
    /// Refreshes the section if the displayed week has rolled over.
    /// </summary>
    /// <returns>The refresh task if the local week changed.</returns>
    public Task RefreshIfWeekChangedAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        return TrainingWeek.Start(today) != _weekStart ? RefreshAsync() : Task.CompletedTask;
    }

    /// <summary>
    /// Loads the current dashboard programmes without reloading the training list.
    /// </summary>
    /// <param name="notice">An optional save outcome to display after reconciliation.</param>
    /// <returns>The active weekly read task, or a completed task when the refresh is deferred or hidden.</returns>
    public Task RefreshAsync(string? notice = null)
    {
        if (!_visible)
        {
            return Task.CompletedTask;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var start = TrainingWeek.Start(today);
        if (start != _weekStart)
        {
            _boxes.IsEnabled = false;
            _read?.Cancel();
            _weekStart = start;
            _week.Text = $"{start:ddd, d MMM} – {start.AddDays(6):ddd, d MMM}";
            _boxes.Children.Clear();
            SetStatus("");
        }

        if (_saving)
        {
            _refreshAfterSave = true;
            return Task.CompletedTask;
        }

        if (_read is { IsCancellationRequested: false } && _readTask is not null)
        {
            return _readTask;
        }

        _readTask = ReadWeekAsync(today, start, notice);
        return _readTask;
    }

    /// <summary>
    /// Loads and displays the requested week while the read owns the checkbox state.
    /// </summary>
    /// <param name="today">The local date sent to the completion RPC.</param>
    /// <param name="start">The Monday represented by the result.</param>
    /// <param name="notice">An optional save outcome to display after reconciliation.</param>
    /// <returns>The task that finishes after the read and its UI update.</returns>
    private async Task ReadWeekAsync(DateOnly today, DateOnly start, string? notice)
    {
        using var request = new CancellationTokenSource();
        _read = request;
        _boxes.IsEnabled = false;
        SetStatus(notice ?? "Loading weekly completion…");
        try
        {
            var result = await _store.ReadCompletionAsync(today, request.Token);
            if (request.IsCancellationRequested)
            {
                return;
            }

            _boxes.Children.Clear();
            foreach (var programme in result.Programmes!)
            {
                _boxes.Children.Add(CreateBox(programme, start));
            }

            SetStatus(notice ?? (_boxes.Children.Count == 0 ? "No programmes in the dashboard group." : ""));
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // A cancelled read must not replace the current completion state.
        }
        catch (Exception exception)
        {
            if (!request.IsCancellationRequested)
            {
                _boxes.Children.Clear();
                SetStatus(exception is DataStoreException
                    ? exception.Message
                    : "Couldn't load weekly completion. Refresh to try again.");
            }
        }
        finally
        {
            if (_read == request)
            {
                _read = null;
                _readTask = null;
                _boxes.IsEnabled = _visible && !_saving;
            }
        }
    }

    /// <summary>
    /// Builds a wrapping box with the confirmed completion state for one programme.
    /// </summary>
    /// <param name="programme">The dashboard programme and its confirmed state.</param>
    /// <param name="weekStart">The Monday this box represents.</param>
    /// <returns>The programme's completion box.</returns>
    private Border CreateBox(ProgrammeCompletion programme, DateOnly weekStart)
    {
        var confirmed = programme.Completed ??
                        throw new DataStoreException("Supabase did not return programme completion.");
        var checkBox = new CheckBox
            { IsChecked = confirmed, Color = Nutrition.NutritionLayout.Accent, VerticalOptions = LayoutOptions.Center };
        SemanticProperties.SetDescription(checkBox, $"Weekly completion for {programme.Title}");

        var label = new Label
        {
            Text = programme.Title, TextColor = Nutrition.NutritionLayout.Ink, FontSize = 14,
            VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.CharacterWrap
        };
        var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        row.Add(label, 0);
        row.Add(checkBox, 1);
        var box = new Border
        {
            BackgroundColor = Nutrition.NutritionLayout.Panel, Stroke = Nutrition.NutritionLayout.Line,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
            Padding = new Thickness(8, 0), Margin = new Thickness(0, 0, 6, 6), Content = row
        };
        checkBox.CheckedChanged += async (_, args) =>
        {
            if (args.Value != confirmed)
            {
                checkBox.IsChecked = confirmed;
                await SaveAsync(box, programme.ProgrammeId, weekStart, args.Value, value =>
                {
                    confirmed = value;
                    checkBox.IsChecked = value;
                });
            }
        };
        FlexLayout.SetBasis(box, new FlexBasis(0.47f, true));
        return box;
    }

    /// <summary>
    /// Saves a change and reconciles ambiguous results or a removed programme with the server.
    /// </summary>
    /// <param name="box">The originating programme box, which must still belong to the displayed snapshot.</param>
    /// <param name="programmeId">The stable dashboard programme ID.</param>
    /// <param name="weekStart">The Monday represented by the checkbox.</param>
    /// <param name="completed">The completion state requested by the user.</param>
    /// <param name="apply">Updates the originating checkbox after confirmation.</param>
    /// <returns>The save and any required refresh task.</returns>
    private async Task SaveAsync(Border box, string programmeId, DateOnly weekStart, bool completed, Action<bool> apply)
    {
        if (!_visible)
        {
            return;
        }

        if (_saving || _read is { IsCancellationRequested: false } || !_boxes.IsEnabled ||
            !_boxes.Children.Contains(box))
        {
            _changeNeedsRetry = true;
            SetStatus("");
            return;
        }

        _changeNeedsRetry = false;
        var today = DateOnly.FromDateTime(DateTime.Today);
        if (TrainingWeek.Start(today) != weekStart)
        {
            await RefreshAsync("The week changed. Try the change again for the current week.");
            return;
        }

        _saving = true;
        _boxes.IsEnabled = false;
        SetStatus("Saving completion…");
        string? notice = null;
        try
        {
            var result = await _store.SaveCompletionAsync(programmeId, today, completed);
            if (result.Status == "missing")
            {
                notice = "This programme is no longer in the dashboard group.";
            }
            else if (_visible && _boxes.Children.Contains(box))
            {
                apply(result.Completed ??
                      throw new DataStoreException("Supabase did not return the saved programme completion."));
                SetStatus("");
            }
        }
        catch (Exception)
        {
            notice = "Couldn't confirm the change. Showing the saved state.";
        }
        finally
        {
            _saving = false;
        }

        var refresh = _refreshAfterSave || notice is not null;
        _refreshAfterSave = false;
        if (refresh)
        {
            await RefreshAsync(notice);
        }
        else
        {
            _boxes.IsEnabled = _visible;
        }
    }

    /// <summary>
    /// Shows operation feedback and keeps a rejected change visible until the next accepted attempt.
    /// </summary>
    /// <param name="message">The completion status text.</param>
    private void SetStatus(string message)
    {
        if (_changeNeedsRetry)
        {
            const string retry = "Your change wasn't applied. Try again when the checkboxes are available.";
            message = message.Length == 0 ? retry : $"{message} {retry}";
        }

        _status.Text = message;
        _status.IsVisible = message.Length > 0;
    }
}
