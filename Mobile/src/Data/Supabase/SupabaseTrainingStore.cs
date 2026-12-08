using System.Globalization;
using MomentumGroves.Mobile.Service.Supabase;
using static MomentumGroves.Mobile.DTO.TrainingData;

namespace MomentumGroves.Mobile.Data.Supabase;

internal sealed class SupabaseTrainingStore(SupabaseSessionService session, SupabaseTrainingImageCache? images = null) : ITrainingStore
{
    private sealed record WeightOutcome(string Status, decimal? Kg);

    public async Task<TrainingState> ReadAsync(CancellationToken token = default) =>
        new(await session.RpcAsync<Programmes>("mobile_training", new { }, token).ConfigureAwait(false), []);

    public Task<string?> GetImageAsync(string reference, CancellationToken token) =>
        images?.GetAsync(reference, token) ?? Task.FromResult<string?>(null);

    public async Task<WeightSave> SaveWeightAsync(string exerciseId, decimal kg, decimal baseline)
    {
        var outcome = await session.RpcAsync<WeightOutcome>("mobile_save_weight",
            new { exercise_id = exerciseId, expected_kg = baseline, requested_kg = kg });
        if (outcome.Status != "saved")
            throw new DataStoreException(outcome.Status switch
            {
                "conflict" => $"The current shared weight is {outcome.Kg} kg. Refresh and review before saving again.",
                "missing" => "This exercise is unavailable. Refresh the programme.",
                _ => "Enter a valid weight and try again."
            });
        return new(outcome.Kg ?? throw new DataStoreException("Supabase did not return the saved weight."));
    }

    public Task<IReadOnlyList<WeightEdit>> DiscardConflictsAsync() => Task.FromResult<IReadOnlyList<WeightEdit>>([]);

    /// <summary>
    /// Reads the ordered dashboard programmes and their completion for the selected local week.
    /// </summary>
    /// <param name="selectedDate">A local calendar date within the requested week.</param>
    /// <param name="token">Cancels an obsolete read.</param>
    /// <returns>The confirmed weekly completion snapshot.</returns>
    public async Task<WeeklyCompletion> ReadCompletionAsync(DateOnly selectedDate, CancellationToken token)
    {
        var result = await session.RpcAsync<WeeklyCompletion>("mobile_training_completion",
            new { selected_date = DateKey(selectedDate) }, token).ConfigureAwait(false);
        if (result.Status != "ok" || result.WeekStart != DateKey(WeekStart(selectedDate)) || result.Programmes is null ||
            result.Programmes.Any(programme => programme is null || string.IsNullOrWhiteSpace(programme.ProgrammeId) ||
                programme.Title is null || programme.Completed is null))
        {
            throw new DataStoreException("Supabase did not return this week's programme completion.");
        }

        return result;
    }

    /// <summary>
    /// Saves a programme's completion using its stable dashboard ID.
    /// </summary>
    /// <param name="programmeId">The ID returned by the dashboard RPC.</param>
    /// <param name="selectedDate">The local date of the change.</param>
    /// <param name="completed">Whether the programme should be checked for the week.</param>
    /// <returns>The confirmed save or the response indicating that the programme was removed.</returns>
    public async Task<CompletionSave> SaveCompletionAsync(string programmeId, DateOnly selectedDate, bool completed)
    {
        var result = await session.RpcAsync<CompletionSave>("mobile_save_training_completion",
            new { programme_id = programmeId, selected_date = DateKey(selectedDate), completed }).ConfigureAwait(false);
        if (result.Status == "missing" || (result.Status == "saved" && result.ProgrammeId == programmeId &&
            result.WeekStart == DateKey(WeekStart(selectedDate)) && result.Completed == completed))
        {
            return result;
        }

        throw new DataStoreException("Supabase did not confirm the programme completion change.");
    }

    /// <summary>
    /// Finds the Monday of the selected calendar week.
    /// </summary>
    /// <param name="date">A local calendar date.</param>
    /// <returns>The Monday of that week.</returns>
    public static DateOnly WeekStart(DateOnly date)
    {
        return date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
    }

    /// <summary>
    /// Formats a calendar date for the completion RPC contract.
    /// </summary>
    /// <param name="date">The date to transmit.</param>
    /// <returns>The ISO calendar date.</returns>
    private static string DateKey(DateOnly date)
    {
        return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
