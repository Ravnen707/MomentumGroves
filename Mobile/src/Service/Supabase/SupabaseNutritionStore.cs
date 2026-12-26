using MomentumGroves.Infrastructure.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MomentumGroves.Core.Dates;
using MomentumGroves.Core.Models.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;

namespace MomentumGroves.Mobile.Service.Supabase;

internal sealed partial class SupabaseNutritionStore
{
    private const string SelectedDateKey = "selected_date";
    private const string ExpectedVersionKey = "expected_version";

    internal static readonly JsonSerializerOptions Json = SupabaseJson.Options;
    private readonly SupabaseSessionService _session;

    /// <summary>
    /// Uses the app's existing authenticated Supabase session for nutrition operations.
    /// </summary>
    /// <param name="session">The shared session service.</param>
    /// <param name="offline">The account-scoped cached data and queue storage.</param>
    public SupabaseNutritionStore(SupabaseSessionService session, NutritionOfflineStorage offline)
    {
        _session = session;
        _offline = offline;
    }

    /// <summary>
    /// Reads the diary for one local calendar date.
    /// </summary>
    /// <param name="date">The selected date.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The ordered entries and day flags.</returns>
    public Task<DiaryDay> ReadDayAsync(DateOnly date, CancellationToken token)
    {
        return ReadCachedAsync<DiaryDay>("mobile_food_diary", date, token);
    }

    /// <summary>
    /// Reads the latest profile and the target effective on the selected date.
    /// </summary>
    /// <param name="date">The selected date.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The effective target and settings version.</returns>
    public Task<NutritionSettings> ReadSettingsAsync(DateOnly date, CancellationToken token)
    {
        return ReadCachedAsync<NutritionSettings>("mobile_nutrition_settings", date, token);
    }

    /// <summary>
    /// Saves the profile and a target effective from the selected date.
    /// </summary>
    /// <param name="date">The date that receives the new snapshot.</param>
    /// <param name="profile">The calculator profile.</param>
    /// <param name="version">The settings version observed when editing began.</param>
    /// <returns>The confirmed settings and authoritative targets.</returns>
    public Task<NutritionSettings> SaveSettingsAsync(DateOnly date, NutritionProfile profile, string version)
    {
        return WriteAsync<NutritionSettings>("mobile_save_nutrition_settings", "settings", date, "Save targets",
            new()
            {
                [SelectedDateKey] = CalendarDate.ToKey(date),
                ["profile"] = JsonSerializer.SerializeToNode(profile, Json), [ExpectedVersionKey] = version
            }, "saved");
    }

    /// <summary>
    /// Creates or replaces one diary entry.
    /// </summary>
    /// <param name="date">The entry's date.</param>
    /// <param name="entry">The complete diary entry, including optional web fields.</param>
    /// <param name="version">The original version, or null for a new entry.</param>
    /// <returns>The confirmed entry and its new version.</returns>
    /// <exception cref="DataStoreException">The entry has invalid nutrition or quantity data.</exception>
    public async Task<DiaryEntry> SaveEntryAsync(DateOnly date, JsonObject entry, string? version)
    {
        DiaryPortions.ValidateTotals(entry);
        var result = await WriteAsync<DiaryMutation>("mobile_save_food_diary_entry", $"entry:{entry["id"]}", date,
            $"Save {entry["name"]}", new()
            {
                [SelectedDateKey] = CalendarDate.ToKey(date), ["entry"] = entry.DeepClone(),
                [ExpectedVersionKey] = version
            }, "saved").ConfigureAwait(false);
        return new(result.Entry ?? throw new DataStoreException("Supabase did not return the saved entry."),
            result.Version ?? throw new DataStoreException("Supabase did not return the entry version."));
    }

    /// <summary>
    /// Deletes one diary entry using its observed version.
    /// </summary>
    /// <param name="date">The entry's date.</param>
    /// <param name="entry">The entry selected for deletion.</param>
    /// <returns>A task that completes after confirmation.</returns>
    public async Task DeleteEntryAsync(DateOnly date, DiaryEntry entry)
    {
        await WriteAsync<JsonObject>("mobile_delete_food_diary_entry", $"entry:{entry.Entry["id"]}", date,
            $"Delete {entry.Entry["name"]}", new()
            {
                [SelectedDateKey] = CalendarDate.ToKey(date), ["entry_id"] = entry.Entry["id"]?.ToString(),
                [ExpectedVersionKey] = entry.Version
            }, "deleted").ConfigureAwait(false);
    }

    /// <summary>
    /// Atomically changes an entry's date while preserving its original ID and saved nutrition.
    /// </summary>
    /// <param name="date">The entry's original date.</param>
    /// <param name="destination">The new diary date.</param>
    /// <param name="entry">The original entry and version.</param>
    /// <returns>The moved entry confirmed by Supabase.</returns>
    public async Task<DiaryEntry> MoveEntryAsync(DateOnly date, DateOnly destination, DiaryEntry entry)
    {
        if (date == destination)
        {
            throw new DataStoreException("Choose a different destination date.");
        }

        var result = await WriteAsync<DiaryMutation>("mobile_move_food_diary_entry", $"entry:{entry.Entry["id"]}", date,
            $"Move {entry.Entry["name"]} to {CalendarDate.ToKey(destination)}", new()
            {
                ["source_date"] = CalendarDate.ToKey(date), ["destination_date"] = CalendarDate.ToKey(destination),
                ["entry_id"] = entry.Entry["id"]?.ToString(), [ExpectedVersionKey] = entry.Version
            }, "moved").ConfigureAwait(false);
        return new(result.Entry ?? throw new DataStoreException("Supabase did not return the moved entry."),
            result.Version ?? throw new DataStoreException("Supabase did not return the moved version."));
    }

    /// <summary>
    /// Changes only the selected date's flags using both flags originally observed.
    /// </summary>
    /// <param name="date">The selected date.</param>
    /// <param name="day">The observed day flags.</param>
    /// <param name="sick">The requested Sick Day flag.</param>
    /// <param name="cheat">The requested Cheat Day flag.</param>
    /// <returns>The server-confirmed flag values.</returns>
    public Task<NutritionDayFlags> SaveFlagsAsync(DateOnly date, DiaryDay day, bool sick, bool cheat)
    {
        return WriteAsync<NutritionDayFlags>("mobile_save_nutrition_day_flags", $"flags:{CalendarDate.ToKey(date)}",
            date,
            $"Day flags: Sick Day {(sick ? "on" : "off")}, Cheat Day {(cheat ? "on" : "off")}", new()
            {
                [SelectedDateKey] = CalendarDate.ToKey(date), ["sick_day"] = sick, ["cheat_day"] = cheat,
                ["expected_sick_day"] = day.SickDay, ["expected_cheat_day"] = day.CheatDay
            }, "saved");
    }

    /// <summary>
    /// Searches an entire library on Supabase while returning only one page of matches.
    /// </summary>
    /// <param name="kind">The selected library.</param>
    /// <param name="query">The search text.</param>
    /// <param name="cursor">The last match ID.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The matching page.</returns>
    public Task<LibraryPage<NutritionSearchHit>> SearchAsync(NutritionLibraryKind kind, string query, long? cursor,
        CancellationToken token)
    {
        var queryHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(query)));
        return ReadWithCacheAsync($"search-{kind}-{queryHash}-{cursor ?? 0}.json",
            account => _session.CallNutritionAsync<LibraryPage<NutritionSearchHit>>("mobile_search_nutrition_library",
                new
                {
                    library = kind.ToString().ToLowerInvariant(), search_text = query, after_id = cursor ?? 0,
                    page_size = 25
                }, "ok", token, account),
            token, page => page with { IsCached = true });
    }

    /// <summary>
    /// Reads one food library page using the existing cursor contract.
    /// </summary>
    /// <param name="cursor">The last food ID, if any.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <param name="cached">Optional notification when only cached rows were available.</param>
    /// <returns>The food page in cursor order.</returns>
    public Task<List<NutritionFood>> ReadFoodsAsync(long? cursor, CancellationToken token, Action? cached = null)
    {
        return ReadWithCacheAsync($"foods-{cursor ?? 0}.json", async account =>
        {
            var json = await _session.RpcJsonAsync("mobile_foods", new { after_id = cursor }, token, account)
                .ConfigureAwait(false);
            return SupabaseJson.ReadNutrition<List<NutritionFood>>(json);
        }, token, rows =>
        {
            cached?.Invoke();
            return rows;
        });
    }

    /// <summary>
    /// Reads a recipe page or an exact recipe with ingredients.
    /// </summary>
    /// <param name="id">An exact recipe ID, when requested.</param>
    /// <param name="cursor">The previous page's cursor.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The recipe page and next cursor.</returns>
    public Task<LibraryPage<NutritionRecipe>> ReadRecipesAsync(long? id, long? cursor, CancellationToken token)
    {
        return ReadWithCacheAsync($"recipes-{id}-{cursor ?? 0}.json",
            account => _session.CallNutritionAsync<LibraryPage<NutritionRecipe>>("mobile_recipes",
                new { recipe_id = id, after_id = cursor ?? 0, page_size = 25 }, "ok", token, account), token,
            page => page with { IsCached = true });
    }

    /// <summary>
    /// Reads a serving page or an exact serving with nutrition.
    /// </summary>
    /// <param name="id">An exact serving ID, when requested.</param>
    /// <param name="cursor">The previous page's cursor.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The serving page and next cursor.</returns>
    public Task<LibraryPage<NutritionServing>> ReadServingsAsync(long? id, long? cursor, CancellationToken token)
    {
        return ReadWithCacheAsync($"servings-{id}-{cursor ?? 0}.json",
            account => _session.CallNutritionAsync<LibraryPage<NutritionServing>>("mobile_servings",
                new { serving_id = id, after_id = cursor ?? 0, page_size = 25 }, "ok", token, account), token,
            page => page with { IsCached = true });
    }
}
