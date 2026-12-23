using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MomentumGroves.Core.Dates;
using MomentumGroves.Core.Training;
using MomentumGroves.Models;

namespace MomentumGroves.Service;

public sealed partial class MomentumDataService
{
    private static readonly Regex CompletionDatePrefix = new(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}:");

    /// <summary>
    /// Refreshes the training page's completion and history maps.
    /// </summary>
    /// <param name="token">The token used to cancel the read.</param>
    /// <returns>The current stored training completion snapshot.</returns>
    public Task<TrainingCompletionSnapshot> ReadTrainingCompletionAsync(CancellationToken token)
    {
        return _repository.ReadTrainingCompletionAsync(token);
    }

    /// <summary>
    /// Sets a programme's weekly completion and maintains its corresponding history entries.
    /// </summary>
    /// <param name="change">The stored programme ID, selected calendar date and desired state.</param>
    /// <param name="token">The token used to cancel the update.</param>
    /// <returns>The resulting completion and history maps.</returns>
    /// <exception cref="ArgumentException">The request is incomplete or the programme is outside the saved dashboard group.</exception>
    public Task<TrainingCompletionSnapshot> SetTrainingCompletionAsync(TrainingCompletionChange? change,
        CancellationToken token)
    {
        if (change?.ProgrammeId is not { } id || string.IsNullOrWhiteSpace(id) ||
            change.Date is not { } date || change.Completed is not { } completed)
        {
            throw new ArgumentException("A programme, date and completion state are required.");
        }

        var dateText = CalendarDate.ToKey(date);
        var monday = TrainingWeek.Start(date);
        var sunday = DateOnly.FromDayNumber(Math.Min(monday.DayNumber + 6, DateOnly.MaxValue.DayNumber));
        var start = CalendarDate.ToKey(monday);
        var end = CalendarDate.ToKey(sunday);

        return _repository.UpdateTrainingCompletionAsync((current, legacy, snapshot) =>
        {
            var training = NormalizeTraining(current, legacy);
            var dashboardGroupId = training["dashboardGroupId"];
            var dashboardGroup = dashboardGroupId is null
                ? null
                : ((JsonArray)training["groups"]!).OfType<JsonObject>()
                .FirstOrDefault(group => JsonNode.DeepEquals(group["id"], dashboardGroupId));
            var programme = (dashboardGroup?["programmes"] as JsonArray)?.OfType<JsonObject>()
                .FirstOrDefault(candidate => ProgrammeCompletionId(candidate["id"]) == id);
            if (programme is null)
            {
                throw new ArgumentException(
                    "The programme is unavailable in the saved dashboard group. Reload and try again.");
            }

            var keys = snapshot.Done.Where(entry => IsCompletionTruthy(entry.Value) &&
                                                    CompletionDatePrefix.IsMatch(entry.Key) &&
                                                    entry.Key.AsSpan(11).SequenceEqual(id.AsSpan()) &&
                                                    entry.Key.AsSpan(0, 10).SequenceCompareTo(start.AsSpan()) >= 0 &&
                                                    entry.Key.AsSpan(0, 10).SequenceCompareTo(end.AsSpan()) <= 0)
                .Select(entry => entry.Key).ToArray();
            if (completed == (keys.Length > 0))
            {
                return false;
            }

            if (completed)
            {
                var key = $"{dateText}:{id}";
                var history = CompletionHistory(programme, dateText);
                snapshot.Done[key] = true;
                snapshot.History[key] = history;
            }
            else
            {
                foreach (var key in keys)
                {
                    snapshot.Done.Remove(key);
                    snapshot.History.Remove(key);
                }
            }

            return true;
        }, token);
    }

    /// <summary>
    /// Copies programme details into completion history without image references.
    /// </summary>
    /// <param name="programme">The selected programme.</param>
    /// <param name="dateText">The calendar key of the completion.</param>
    /// <returns>An independent snapshot for history.</returns>
    private static JsonObject CompletionHistory(JsonObject programme, string dateText)
    {
        var exercises = new JsonArray();
        foreach (var exercise in (programme["exercises"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var copy = (JsonObject)exercise.DeepClone();
            copy.Remove("image");
            copy.Remove("imageKey");
            exercises.Add(copy);
        }

        return new JsonObject
        {
            ["date"] = dateText,
            ["boxId"] = programme["id"]!.DeepClone(),
            ["title"] = IsCompletionTruthy(programme["title"])
                ? programme["title"]!.DeepClone()
                : JsonValue.Create(""),
            ["exercises"] = exercises
        };
    }

    /// <summary>
    /// Reads the completion key identifier for a supported stored programme ID.
    /// </summary>
    /// <param name="id">The identifier in the training document.</param>
    /// <returns>The nonblank text or nonzero numeric identifier, or null for unsupported values.</returns>
    private static string? ProgrammeCompletionId(JsonNode? id)
    {
        return id?.GetValueKind() switch
        {
            JsonValueKind.String when !string.IsNullOrWhiteSpace(id.GetValue<string>()) => id.GetValue<string>(),
            JsonValueKind.Number when id.GetValue<double>() != 0 => id.GetValue<double>()
                .ToString(CultureInfo.InvariantCulture),
            _ => null
        };
    }

    /// <summary>
    /// Interprets stored values using the browser's completion check.
    /// </summary>
    /// <param name="value">The value associated with a completion key.</param>
    /// <returns>True when the stored value is truthy in JavaScript.</returns>
    private static bool IsCompletionTruthy(JsonNode? value)
    {
        return value?.GetValueKind() switch
        {
            null or JsonValueKind.Null or JsonValueKind.False => false,
            JsonValueKind.String => value.GetValue<string>().Length != 0,
            JsonValueKind.Number => value.GetValue<double>() != 0,
            _ => true
        };
    }
}