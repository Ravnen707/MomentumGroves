using System.Text.Json;
using MomentumGroves.Mobile.Models;
using MomentumGroves.Mobile.Service.Supabase;

namespace MomentumGroves.Mobile.Data.Weight;

public class WeightStore
{
    private readonly SupabaseSessionService? _session;
    private readonly IFileSystem _files;
    private string? _account;

    public event Action? ContentChanged;
    private static readonly SemaphoreSlim LocalGate = new(1, 1);

    /// <summary>Uses the configured provider for the lifetime of this page.</summary>
    /// <param name="session">Authenticated gateway, absent only in standalone mode.</param>
    public WeightStore(SupabaseSessionService? session) : this(session, FileSystem.Current)
    {
    }

    /// <summary>Uses the supplied private file system for standalone weight history.</summary>
    /// <param name="session">Authenticated gateway, absent in standalone mode.</param>
    /// <param name="files">Private storage provided by the application host.</param>
    public WeightStore(SupabaseSessionService? session, IFileSystem files)
    {
        _session = session;
        _files = files;
    }

    /// <summary>Reads weight data and signals confirmed registration or milestone changes.</summary>
    /// <param name="operation">Weight operation selected by the form.</param>
    /// <param name="version">Last confirmed snapshot revision.</param>
    /// <param name="date">ISO calendar day for registration changes.</param>
    /// <param name="kg">Validated measurement or milestone.</param>
    /// <returns>Confirmed state for the original account.</returns>
    /// <exception cref="NutritionConflictException">The observed state has changed.</exception>
    public async Task<WeightSnapshot> ApplyAsync(string operation, string version, string date, double? kg)
    {
        var snapshot = _session == null
            ? await LocalAsync(operation, version, date, kg)
            : await CloudAsync(_session, operation, version, date, kg);
        if (operation != "read")
        {
            ContentChanged?.Invoke();
        }

        return snapshot;
    }

    /// <summary>Performs an authenticated weight operation for the original account.</summary>
    /// <param name="session">The active cloud session.</param>
    /// <param name="operation">Weight form operation.</param>
    /// <param name="version">Expected history version.</param>
    /// <param name="date">Selected local day key.</param>
    /// <param name="kg">Measurement or goal, if applicable.</param>
    /// <returns>The confirmed account snapshot.</returns>
    private async Task<WeightSnapshot> CloudAsync(SupabaseSessionService session, string operation, string version,
        string date, double? kg)
    {
        _account ??= (await session.GetImageSessionAsync()).Account;
        var arguments = new { operation, expected_version = version, day_key = date, kilograms = kg ?? 0 };
        return await session.CallNutritionAsync<WeightSnapshot>("mobile_weight_progress", arguments, "ok", default,
            _account);
    }

    /// <summary>Serializes private phone writes without consulting cloud storage.</summary>
    /// <param name="operation">Requested change or read.</param>
    /// <param name="version">Previously loaded revision.</param>
    /// <param name="date">Registration day.</param>
    /// <param name="kg">Measurement or milestone.</param>
    /// <returns>The last committed phone snapshot.</returns>
    /// <exception cref="NutritionConflictException">Another editor saved first.</exception>
    private async Task<WeightSnapshot> LocalAsync(string operation, string version, string date, double? kg)
    {
        var path = Path.Combine(_files.AppDataDirectory, "weight-progress.json");
        await LocalGate.WaitAsync();
        try
        {
            var state = File.Exists(path)
                ? JsonSerializer.Deserialize<WeightSnapshot>(await File.ReadAllTextAsync(path)) ??
                  throw new JsonException()
                : new WeightSnapshot();
            if (operation == "read")
            {
                return state;
            }

            if (state.Version != version)
            {
                throw new NutritionConflictException();
            }

            Change(state, operation, date, kg);
            state.Version = Guid.NewGuid().ToString("N");
            await File.WriteAllTextAsync(path + ".tmp", JsonSerializer.Serialize(state));
            File.Move(path + ".tmp", path, true);
            return state;
        }
        finally
        {
            LocalGate.Release();
        }
    }

    /// <summary>Applies only the selected field to local state.</summary>
    /// <param name="state">Private working snapshot.</param>
    /// <param name="operation">Validated form action.</param>
    /// <param name="date">ISO day.</param>
    /// <param name="kg">Optional measurement.</param>
    /// <exception cref="ArgumentException">The command is unknown.</exception>
    private static void Change(WeightSnapshot state, string operation, string date, double? kg)
    {
        switch (operation)
        {
            case "delete":
                state.History.Remove(date);
                break;
            case "skipped":
            case "weighed":
                state.History[date] = new WeightEntry(operation, kg);
                break;
            case "milestone":
                state.Goals = new WeightGoals("milestone", [kg!.Value]);
                break;
            case "enable":
            case "disable":
                state.Goals = state.Goals with { Mode = operation == "enable" ? "milestone" : "final" };
                break;
            default:
                throw new ArgumentException("Unknown weight operation.");
        }
    }
}
