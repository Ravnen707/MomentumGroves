using MomentumGroves.Infrastructure.Serialization;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using MomentumGroves.Core.Dates;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;

namespace MomentumGroves.Mobile.Service.Supabase;

internal sealed partial class SupabaseNutritionStore
{
    private const string SendingState = "Sending";
    private const string DiaryRpc = "mobile_food_diary";
    private const string CalendarCache = "nutrition-breaks.json";
    private const string EntryKey = "entry";

    private const string QueueName = "pending.json";
    private readonly IConnectivity _connectivity;
    private readonly NutritionOfflineStorage _offline;
    private readonly SemaphoreSlim _queueGate = new(1, 1);
    private readonly SemaphoreSlim _replayGate = new(1, 1);
    private int _started;
    private long _syncRevision;
    public long SyncRevision => Interlocked.Read(ref _syncRevision);
    public bool IsOffline => _connectivity.NetworkAccess is NetworkAccess.None or NetworkAccess.Local;
    public event EventHandler? QueueChanged;

    /// <summary>
    /// Starts account-scoped replay when the app opens or reconnects.
    /// </summary>
    public void StartSynchronization()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0)
        {
            _connectivity.ConnectivityChanged += ConnectivityChanged;
        }

        _ = Task.Run(() => SynchronizeAsync(CancellationToken.None));
    }

    /// <summary>
    /// Restarts replay when Android reports internet availability.
    /// </summary>
    /// <param name="sender">The connectivity publisher.</param>
    /// <param name="args">The detected network state.</param>
    private void ConnectivityChanged(object? sender, ConnectivityChangedEventArgs args)
    {
        if (args.NetworkAccess == NetworkAccess.Internet)
        {
            StartSynchronization();
        }
    }

    /// <summary>
    /// Reads an online date snapshot and caches it for offline use by the same account.
    /// </summary>
    /// <typeparam name="T">The diary or settings response type.</typeparam>
    /// <param name="rpc">The dated read RPC.</param>
    /// <param name="date">The selected date.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The confirmed live response or the offline snapshot.</returns>
    private async Task<T> ReadCachedAsync<T>(string rpc, DateOnly date, CancellationToken token) where T : class
    {
        var name = $"{rpc}-{CalendarDate.ToKey(date)}.json";
        return await ReadWithCacheAsync(name,
                account => _session.CallNutritionAsync<T>(rpc, new { selected_date = CalendarDate.ToKey(date) }, "ok",
                    token, account), token,
                value => value switch
                {
                    DiaryDay day => (T)(object)(day with { IsCached = true }),
                    NutritionSettings settings => (T)(object)(settings with { IsCached = true }),
                    _ => value
                })
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Uses an account-scoped cached response when the network is unavailable.
    /// </summary>
    /// <typeparam name="T">The confirmed response shape.</typeparam>
    /// <param name="name">The internal cache document name.</param>
    /// <param name="fetch">The authenticated request.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <param name="markCached">An optional marker for a cached response.</param>
    /// <param name="missing">Optional empty result for supplementary card data absent from the account cache.</param>
    /// <returns>The live or last confirmed cached response.</returns>
    /// <exception cref="DataStoreException">The account changed or no offline copy is available.</exception>
    private async Task<T> ReadWithCacheAsync<T>(string name, Func<string?, Task<T>> fetch, CancellationToken token,
        Func<T, T>? markCached = null, Func<T>? missing = null) where T : class
    {
        var account = await _offline.AccountAsync().ConfigureAwait(false);
        if (!IsOffline)
        {
            try
            {
                var response = await fetch(account).ConfigureAwait(false);
                if (account is not null)
                {
                    await WriteOptionalCacheAsync(account, name, response).ConfigureAwait(false);
                    if (response is DiaryDay diary)
                    {
                        await WriteOptionalCacheAsync(account, CalendarCache,
                            diary.BreakDates ?? MomentumGroves.Core.Nutrition.NutritionCalendar.Defaults.ToArray()).ConfigureAwait(false);
                    }
                }

                if (account is not null && account != await _offline.AccountAsync().ConfigureAwait(false))
                {
                    throw new DataStoreException("Account changed. Reopen Nutrition.");
                }

                return response;
            }
            catch (NutritionConnectionException) when (account is not null)
            {
                // Transport failures may use an existing account-owned snapshot.
            }
        }

        if (account is not null &&
            await _offline.ReadAsync<T>(account, name, token).ConfigureAwait(false) is { } cached &&
            account == await _offline.AccountAsync().ConfigureAwait(false))
        {
            if (cached is DiaryDay day)
            {
                cached = (T)(object)await RestoreCalendarAsync(account, day, token).ConfigureAwait(false);
            }
            return markCached is null ? cached : markCached(cached);
        }

        token.ThrowIfCancellationRequested();
        if (missing != null && account != null && account == await _offline.AccountAsync().ConfigureAwait(false))
        {
            var empty = missing();
            return markCached is null ? empty : markCached(empty);
        }

        throw new DataStoreException("No offline copy is available for this request. Open this data online first.");
    }

    /// <summary>Uses the most recent account-wide exclusions across cached diary dates.</summary>
    /// <param name="account">Original signed-in account.</param>
    /// <param name="day">Cached day including its own last confirmed settings.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The day with the latest known exclusions.</returns>
    /// <exception cref="DataStoreException">The account changed during the read.</exception>
    private async Task<DiaryDay> RestoreCalendarAsync(string account, DiaryDay day, CancellationToken token)
    {
        string[]? dates = null;
        try
        {
            dates = await _offline.ReadAsync<string[]>(account, CalendarCache, token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or JsonException or System.Security.Cryptography.CryptographicException)
        {
            Debug.WriteLine($"Nutrition calendar cache: {error.GetType().Name}");
        }
        if (account != await _offline.AccountAsync().ConfigureAwait(false))
        {
            throw new DataStoreException("Account changed. Reopen Nutrition.");
        }
        return dates == null ? day : day with { BreakDates = dates };
    }

    /// <summary>
    /// Stores confirmed data without turning an optional cache failure into a failed server read.
    /// </summary>
    /// <typeparam name="T">The cached response type.</typeparam>
    /// <param name="account">The account that received the response.</param>
    /// <param name="rpc">The response's dated read RPC.</param>
    /// <param name="date">The selected date key.</param>
    /// <param name="result">The confirmed response.</param>
    /// <returns>The cache write task.</returns>
    private async Task CacheConfirmedAsync<T>(string account, string rpc, string date, T result) where T : class
    {
        await WriteOptionalCacheAsync(account, $"{rpc}-{date}.json", result).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes a confirmed cache document without affecting the confirmed server operation.
    /// </summary>
    /// <typeparam name="T">The cached response type.</typeparam>
    /// <param name="account">The account that received the response.</param>
    /// <param name="name">The internal cache document name.</param>
    /// <param name="result">The confirmed response.</param>
    /// <returns>The optional cache write task.</returns>
    private async Task WriteOptionalCacheAsync<T>(string account, string name, T result) where T : class
    {
        try
        {
            await _offline.WriteAsync(account, name, result).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Nutrition cache: {exception.GetType().Name}");
        }
    }

    /// <summary>
    /// Lists pending, conflicted and uncertain changes for the current local account.
    /// </summary>
    /// <returns>The persisted queue, or an empty list when signed out.</returns>
    public async Task<List<PendingNutritionChange>> PendingAsync()
    {
        var account = await _offline.AccountAsync().ConfigureAwait(false);
        if (account is null)
        {
            return [];
        }

        var queue = await _offline.ReadAsync<List<PendingNutritionChange>>(account, QueueName).ConfigureAwait(false) ??
                    [];
        return account == await _offline.AccountAsync().ConfigureAwait(false) ? queue : [];
    }

    /// <summary>
    /// Discards an explicitly selected pending operation without changing confirmed data.
    /// </summary>
    /// <param name="id">The local queue operation identifier.</param>
    /// <returns>The durable queue update task.</returns>
    public Task DiscardPendingAsync(Guid id)
    {
        return ChangeQueueAsync(id, retry: false);
    }

    /// <summary>
    /// Explicitly allows an absent, unconfirmed registration to retry with its original ID.
    /// </summary>
    /// <param name="id">The operation identifier selected for retry.</param>
    /// <returns>The durable update and scheduled replay task.</returns>
    public async Task RetryRegistrationAsync(Guid id)
    {
        await ChangeQueueAsync(id, retry: true).ConfigureAwait(false);
        StartSynchronization();
    }

    /// <summary>
    /// Changes one queued record after an explicit user decision.
    /// </summary>
    /// <param name="id">The queue operation identifier.</param>
    /// <param name="retry">Whether to retry an unconfirmed registration.</param>
    /// <returns>The durable queue update task.</returns>
    private async Task ChangeQueueAsync(Guid id, bool retry)
    {
        await _queueGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var account = await _offline.AccountAsync().ConfigureAwait(false);
            if (account is null)
            {
                return;
            }

            var queue =
                await _offline.ReadAsync<List<PendingNutritionChange>>(account, QueueName).ConfigureAwait(false) ?? [];
            var index = queue.FindIndex(item => item.Id == id);
            if (index < 0)
            {
                return;
            }

            if (!retry)
            {
                queue.RemoveAt(index);
            }
            else if (queue[index].State == "Review required" && IsCreate(queue[index]))
            {
                queue[index] = queue[index] with { State = "Pending" };
            }

            await _offline.WriteAsync(account, QueueName, queue).ConfigureAwait(false);
        }
        finally
        {
            _queueGate.Release();
        }

        QueueChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Applies a live mutation or places an offline mutation into the encrypted durable queue.
    /// </summary>
    /// <typeparam name="T">The expected confirmation shape.</typeparam>
    /// <param name="rpc">The single-resource mutation RPC.</param>
    /// <param name="resource">The local resource key used to prevent conflicting queued writes.</param>
    /// <param name="date">The relevant date.</param>
    /// <param name="label">The description visible in the queue.</param>
    /// <param name="arguments">The original payload and concurrency token.</param>
    /// <returns>The confirmed response when online.</returns>
    private async Task<T> WriteAsync<T>(string rpc, string resource, DateOnly date, string label, JsonObject arguments) where T : class
    {
        var account = await _offline.AccountAsync().ConfigureAwait(false)
                      ?? throw new DataStoreException("Sign in online before saving nutrition changes.");
        var queueChanged = false;
        await _queueGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (account != await _offline.AccountAsync().ConfigureAwait(false))
            {
                throw new DataStoreException("The Supabase account changed. Reopen Nutrition.");
            }

            var queue =
                await _offline.ReadAsync<List<PendingNutritionChange>>(account, QueueName).ConfigureAwait(false) ?? [];
            if (queue.Any(item => item.Resource == resource))
            {
                throw new DataStoreException("This item already has a pending change. Review it in Pending changes.");
            }

            var offline = IsOffline;
            var operation = new PendingNutritionChange(Guid.NewGuid(), rpc, resource, CalendarDate.ToKey(date), label,
                arguments,
                offline ? "Pending" : SendingState);
            queue.Add(operation);
            await _offline.WriteAsync(account, QueueName, queue).ConfigureAwait(false);
#if ANDROID
            NutritionSyncJob.Schedule();
#endif
            if (offline)
            {
                queueChanged = true;
                throw new NutritionQueuedException();
            }

            JsonObject result;
            T confirmation;
            try
            {
                result = await SendMutationAsync(account, operation).ConfigureAwait(false);
                confirmation = result.Deserialize<T>(Json) ?? throw new JsonException("Missing mutation confirmation.");
            }
            catch (NutritionConnectionException)
            {
                queueChanged = true;
                throw new NutritionQueuedException();
            }
            catch (Exception exception) when (exception is NutritionConflictException or DataStoreException)
            {
                queue.Remove(operation);
                await _offline.WriteAsync(account, QueueName, queue).ConfigureAwait(false);
                throw;
            }
            catch (Exception exception)
            {
                Debug.WriteLine($"Nutrition request awaiting confirmation: {exception.GetType().Name}");
                queueChanged = true;
                throw new NutritionQueuedException();
            }

            queue.Remove(operation);
            await _offline.WriteAsync(account, QueueName, queue).ConfigureAwait(false);
            await UpdateCachedMutationAsync(account, operation, result).ConfigureAwait(false);
            return confirmation;
        }
        finally
        {
            _queueGate.Release();
            if (queueChanged)
            {
                QueueChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    /// Replays the queue on behalf of Android's connectivity-constrained background job.
    /// </summary>
    /// <param name="token">Signals that Android has stopped the job.</param>
    /// <returns>The synchronization task.</returns>
    internal Task RunScheduledSyncAsync(CancellationToken token)
    {
        return SynchronizeAsync(token);
    }

    /// <summary>
    /// Restores idle sessions on startup and reconnect. Queued operations renew through their own account checks.
    /// </summary>
    /// <param name="token">Cancels queue acquisition and reads, then stops between operations so acknowledgements can be persisted.</param>
    /// <returns>The synchronization task.</returns>
    private async Task SynchronizeAsync(CancellationToken token)
    {
        if (!await TryStartReplayAsync(token).ConfigureAwait(false))
        {
            return;
        }

        var changed = false;
        var queueLocked = false;
        try
        {
            await _queueGate.WaitAsync(token).ConfigureAwait(false);
            queueLocked = true;
            var (account, queue) = await LoadReplayQueueAsync(token).ConfigureAwait(false);
            if (account == null)
            {
                return;
            }

            foreach (var operation in queue.ToArray())
            {
                if (IsOffline || account != await _offline.AccountAsync().ConfigureAwait(false) ||
                    token.IsCancellationRequested)
                {
                    break;
                }

                if (operation.State is not ("Pending" or SendingState))
                {
                    continue;
                }

                changed = true;
                if (!await TryReplayAsync(account, queue, operation).ConfigureAwait(false))
                {
                    break;
                }

                await _offline.WriteAsync(account, QueueName, queue).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !changed)
        {
            return;
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Nutrition queue unavailable: {exception.GetType().Name}");
        }
        finally
        {
            FinishReplay(queueLocked, changed);
        }
    }

    /// <summary>Restores an idle account when no queued operation will request a fresh token.</summary>
    /// <param name="token">Cancels obsolete queue reads before renewal.</param>
    /// <returns>The original owner and pending changes, or an empty queue when signed out.</returns>
    /// <exception cref="DataStoreException">The session is invalid or secure storage is unavailable.</exception>
    /// <exception cref="OperationCanceledException">The scheduled synchronization stopped.</exception>
    private async Task<(string? Account, List<PendingNutritionChange> Queue)> LoadReplayQueueAsync(CancellationToken token)
    {
        var account = await _offline.AccountAsync().ConfigureAwait(false);
        if (account == null)
        {
            return (null, []);
        }

        var queue = await _offline.ReadAsync<List<PendingNutritionChange>>(account, QueueName, token)
            .ConfigureAwait(false) ?? [];
        if (!queue.Any(operation => operation.State is "Pending" or SendingState))
        {
            token.ThrowIfCancellationRequested();
            await _session.AccountAsync().ConfigureAwait(false);
        }

        return (account, queue);
    }

    /// <summary>
    /// Attempts to reserve the replay gate without waiting for another synchronization.
    /// </summary>
    /// <param name="token">Cancels acquisition if Android stops the job.</param>
    /// <returns>True only when the caller owns the replay gate and must release it.</returns>
    private async Task<bool> TryStartReplayAsync(CancellationToken token)
    {
        if (token.IsCancellationRequested || IsOffline)
        {
            return false;
        }

        try
        {
            return await _replayGate.WaitAsync(0, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>
    /// Releases acquired replay locks before notifying observers of queue changes.
    /// </summary>
    /// <param name="queueLocked">Whether this replay acquired the queue gate.</param>
    /// <param name="changed">Whether a queued operation was attempted.</param>
    private void FinishReplay(bool queueLocked, bool changed)
    {
        if (queueLocked)
        {
            _queueGate.Release();
        }

        _replayGate.Release();
        if (changed)
        {
            QueueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Reconciles an uncertain create or sends one queued change while the queue gate is held.
    /// </summary>
    /// <param name="account">The authenticated queue owner.</param>
    /// <param name="queue">The pending changes for this account.</param>
    /// <param name="operation">The change to replay.</param>
    /// <returns>True when the updated queue can be persisted, or false to defer further replay.</returns>
    private async Task<bool> TryReplayAsync(string account, List<PendingNutritionChange> queue,
        PendingNutritionChange operation)
    {
        var index = queue.FindIndex(item => item.Id == operation.Id);
        try
        {
            if (operation.State == SendingState && IsCreate(operation))
            {
                await ReconcileCreateAsync(account, queue, operation, index).ConfigureAwait(false);
            }
            else
            {
                await SendPendingAsync(account, queue, operation, index).ConfigureAwait(false);
            }
        }
        catch (NutritionConflictException)
        {
            queue[index] = operation with { State = "Conflict" };
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Nutrition replay deferred: {exception.GetType().Name}");
            return false;
        }

        return true;
    }

    /// <summary>
    /// Checks an uncertain creation against the server before retrying or marking a conflict.
    /// </summary>
    /// <param name="account">The authenticated queue owner.</param>
    /// <param name="queue">The queue held under the storage gate.</param>
    /// <param name="operation">The change being replayed.</param>
    /// <param name="index">The matching queue position.</param>
    /// <returns>The reconciliation and cache update task.</returns>
    private async Task ReconcileCreateAsync(string account, List<PendingNutritionChange> queue,
        PendingNutritionChange operation, int index)
    {
        var day = await _session.CallNutritionAsync<DiaryDay>(DiaryRpc,
                new { selected_date = operation.Date }, "ok", default, account)
            .ConfigureAwait(false);
        var created = day.Entries.FirstOrDefault(entry =>
            entry.Entry["id"]?.ToString() == operation.Arguments[EntryKey]?["id"]?.ToString());
        if (created is null)
        {
            queue[index] = operation with { State = "Review required" };
        }
        else if (JsonNode.DeepEquals(created.Entry, operation.Arguments[EntryKey]))
        {
            queue.RemoveAt(index);
            Interlocked.Increment(ref _syncRevision);
        }
        else
        {
            queue[index] = operation with { State = "Conflict" };
        }

        await CacheConfirmedAsync(account, DiaryRpc, operation.Date, day)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Persists the sending state before dispatch and applies the acknowledged mutation.
    /// </summary>
    /// <param name="account">The authenticated queue owner.</param>
    /// <param name="queue">The queue held under the storage gate.</param>
    /// <param name="operation">The change being replayed.</param>
    /// <param name="index">The matching queue position.</param>
    /// <returns>The server request and cache update task.</returns>
    private async Task SendPendingAsync(string account, List<PendingNutritionChange> queue,
        PendingNutritionChange operation, int index)
    {
        queue[index] = operation with { State = SendingState };
        await _offline.WriteAsync(account, QueueName, queue).ConfigureAwait(false);
        var result = await SendMutationAsync(account, operation).ConfigureAwait(false);
        queue.RemoveAt(index);
        await UpdateCachedMutationAsync(account, operation, result).ConfigureAwait(false);
        Interlocked.Increment(ref _syncRevision);
    }

    /// <summary>Confirms the requested resource before retiring either a live or replayed journal entry.</summary>
    /// <param name="account">Original signed-in account.</param>
    /// <param name="operation">Durable request with the observed version and intended change.</param>
    /// <returns>The confirmed server snapshot.</returns>
    /// <exception cref="JsonException">A success response cannot be matched to the pending operation.</exception>
    private async Task<JsonObject> SendMutationAsync(string account, PendingNutritionChange operation)
    {
        var status = operation.Rpc switch
        {
            "mobile_delete_food_diary_entry" => "deleted",
            "mobile_move_food_diary_entry" => "moved",
            _ => "saved"
        };
        var result = await _session.CallNutritionAsync<JsonObject>(operation.Rpc,
                RpcArguments(operation.Arguments), status, default, account)
            .ConfigureAwait(false);
        var arguments = operation.Arguments;
        var confirmed = operation.Rpc switch
        {
            "mobile_delete_food_diary_entry" => result["id"] is null || JsonNode.DeepEquals(result["id"], arguments["entry_id"]),
            "mobile_save_nutrition_day_flags" => JsonNode.DeepEquals(result["sickDay"], arguments["sick_day"]) &&
                JsonNode.DeepEquals(result["cheatDay"], arguments["cheat_day"]),
            "mobile_save_nutrition_settings" => result["profile"] is JsonObject && result["date"]?.GetValue<string>() == operation.Date &&
                !string.IsNullOrWhiteSpace(result["version"]?.GetValue<string>()),
            _ => result[EntryKey] is JsonObject entry && entry["id"] != null &&
                entry["id"]!.ToString() == (arguments["entry_id"] ?? arguments[EntryKey]?["id"])?.ToString() &&
                entry["date"]?.GetValue<string>() == (arguments["destination_date"]?.GetValue<string>() ?? operation.Date) &&
                !string.IsNullOrWhiteSpace(result["version"]?.GetValue<string>())
        };
        if (!confirmed)
        {
            throw new JsonException("Supabase did not confirm the requested nutrition change.");
        }

        return result;
    }

    /// <summary>
    /// Applies a confirmed edit to the source date in the offline diary.
    /// </summary>
    /// <param name="day">The cached source day.</param>
    /// <param name="operation">The acknowledged mutation.</param>
    /// <param name="result">The server response.</param>
    /// <returns>The source day with updated flags or entries.</returns>
    private static DiaryDay ApplyDiaryMutation(DiaryDay day, PendingNutritionChange operation, JsonObject result)
    {
        var entries = day.Entries;
        var entryId = operation.Arguments["entry_id"]?.ToString() ?? result[EntryKey]?["id"]?.ToString();
        var index = entries.FindIndex(entry => entry.Entry["id"]?.ToString() == entryId);
        if (operation.Rpc == "mobile_save_nutrition_day_flags")
        {
            day = day with
            {
                SickDay = result["sickDay"]!.GetValue<bool>(),
                CheatDay = result["cheatDay"]!.GetValue<bool>()
            };
        }
        else if (operation.Rpc is "mobile_delete_food_diary_entry" or "mobile_move_food_diary_entry")
        {
            if (index >= 0)
            {
                entries.RemoveAt(index);
            }
        }
        else if (result[EntryKey] is JsonObject entry && result["version"]?.ToString() is { } version)
        {
            if (index >= 0)
            {
                entries[index] = new(entry, version);
            }
            else
            {
                entries.Add(new(entry, version));
            }
        }

        return day;
    }

    /// <summary>
    /// Updates the offline view from an acknowledged mutation without downloading an entire diary.
    /// </summary>
    /// <param name="account">The original account.</param>
    /// <param name="operation">The acknowledged operation.</param>
    /// <param name="result">The server confirmation.</param>
    /// <returns>The optional cache update task.</returns>
    private async Task UpdateCachedMutationAsync(string account, PendingNutritionChange operation, JsonObject result)
    {
        try
        {
            if (operation.Rpc == "mobile_save_nutrition_settings")
            {
                await CacheConfirmedAsync(account, "mobile_nutrition_settings", operation.Date, result)
                    .ConfigureAwait(false);
                return;
            }

            var date = operation.Date;
            var day = await _offline.ReadAsync<DiaryDay>(account, $"mobile_food_diary-{date}.json")
                .ConfigureAwait(false);
            if (day is not null)
            {
                day = ApplyDiaryMutation(day, operation, result);
                await CacheConfirmedAsync(account, DiaryRpc, date, day).ConfigureAwait(false);
            }

            if (operation.Rpc == "mobile_move_food_diary_entry" &&
                operation.Arguments["destination_date"]?.ToString() is { } destination &&
                result[EntryKey] is JsonObject moved && result["version"]?.ToString() is { } movedVersion &&
                await _offline.ReadAsync<DiaryDay>(account, $"mobile_food_diary-{destination}.json")
                    .ConfigureAwait(false) is { } targetDay)
            {
                targetDay.Entries.RemoveAll(entry => entry.Entry["id"]?.ToString() == moved["id"]?.ToString());
                targetDay.Entries.Add(new(moved, movedVersion));
                await CacheConfirmedAsync(account, DiaryRpc, destination, targetDay).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Nutrition cache update: {exception.GetType().Name}");
        }
    }

    /// <summary>
    /// Identifies registrations whose lost responses require reconciliation before a retry.
    /// </summary>
    /// <param name="operation">The queued operation.</param>
    /// <returns>Whether the operation creates a new entry.</returns>
    private static bool IsCreate(PendingNutritionChange operation)
    {
        return operation.Rpc == "mobile_save_food_diary_entry" && operation.Arguments["expected_version"] is null;
    }

    /// <summary>
    /// Converts the stored JSON payload to the SDK's named RPC arguments.
    /// </summary>
    /// <param name="arguments">The original payload.</param>
    /// <returns>The RPC arguments.</returns>
    private static object RpcArguments(JsonObject arguments)
    {
        return SupabaseJson.ToRpcValue(JsonSerializer.SerializeToElement(arguments))!;
    }
}
