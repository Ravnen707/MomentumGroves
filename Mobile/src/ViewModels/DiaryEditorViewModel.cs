using System.Text.Json.Nodes;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service.Supabase;

namespace MomentumGroves.Mobile.ViewModels;

internal sealed class DiaryEditorViewModel
{
    private readonly SupabaseNutritionStore _store;
    private readonly DateOnly _date;
    public JsonObject Original { get; private set; }
    public string? Version { get; private set; }
    public JsonObject? Unconfirmed { get; private set; }

    /// <summary>
    /// Captures the diary draft and version from the time editing begins.
    /// </summary>
    /// <param name="store">The authenticated nutrition store.</param>
    /// <param name="date">The selected date.</param>
    /// <param name="original">The original entry or new template.</param>
    /// <param name="version">The entry's observed version, if editing.</param>
    public DiaryEditorViewModel(SupabaseNutritionStore store, DateOnly date, JsonObject original, string? version)
    {
        _store = store;
        _date = date;
        Original = original;
        Version = version;
    }

    /// <summary>
    /// Submits one stable payload and retains it if confirmation is lost.
    /// </summary>
    /// <param name="entry">The complete intended entry.</param>
    /// <returns>The confirmed entry.</returns>
    public async Task<DiaryEntry> SaveAsync(JsonObject entry)
    {
        Unconfirmed = entry;
        var saved = await _store.SaveEntryAsync(_date, entry, Version);
        Unconfirmed = null;
        return saved;
    }

    /// <summary>
    /// Reads the latest entry for conflict review or lost-response reconciliation.
    /// </summary>
    /// <param name="token">Cancels obsolete requests.</param>
    /// <returns>The latest confirmed day and an entry matching this draft's ID, if present.</returns>
    public async Task<(DiaryDay Day, DiaryEntry? Entry)> ReviewAsync(CancellationToken token)
    {
        var day = await _store.ReadDayAsync(_date, token);
        var current = day.Entries.FirstOrDefault(item => item.Entry["id"]?.ToString() == Original["id"]?.ToString());
        return (day, current);
    }

    /// <summary>
    /// Applies a newer version only after the user explicitly accepts the reviewed entry.
    /// </summary>
    /// <param name="current">The entry reviewed by the user.</param>
    public void ReapplyAgainst(DiaryEntry current)
    {
        Original = current.Entry;
        Version = current.Version;
        Unconfirmed = null;
    }

    /// <summary>
    /// Acknowledges an explicit decision to retry an unconfirmed registration.
    /// </summary>
    public void RetryRegistration()
    {
        Unconfirmed = null;
    }
}
