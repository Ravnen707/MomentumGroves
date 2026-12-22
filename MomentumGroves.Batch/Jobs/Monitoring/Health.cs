using System.Text.Json;
using MomentumGroves.Batch.Configuration;
using Npgsql;

namespace MomentumGroves.Batch.Jobs;

internal static class Health
{
    /// <summary>
    /// Checks independent infrastructure targets even when another service is down.
    /// Only the optional public catalogue lookups are advisory.
    /// </summary>
    internal static async Task InspectAsync(string checkout, List<JobCheck> checks, CancellationToken token)
    {
        var settings = Store.Load(checkout);
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(15)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MomentumGroves/1.0 (service health)");
        await CheckAsync(checks, "PostgreSQL", "Check Supabase credentials, TLS, server and network.", async () =>
        {
            await using var connection = Snapshot.Source();
            await connection.OpenAsync(token);
            await using var ping = new NpgsqlCommand("SELECT 1", connection);
            if (!Equals(await ping.ExecuteScalarAsync(token), 1))
            {
                throw new InvalidDataException();
            }
        }, token);

        await CheckAsync(checks, "Training image storage", "Check TrainingImages settings, server key and private bucket.",
            () => StorageAsync(client, token), token);
        string catalogue = settings.FridaPath ?? Path.Combine(checkout, "Web", "src", "Data", "frida.db");
        await CheckAsync(checks, "FRIDA catalogue", "Check FridaPath and read permissions.", () =>
        {
            string path = catalogue;
            if (!Path.IsPathFullyQualified(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException();
            }
            using var guard = new DirectoryGuard();
            guard.Pin(Path.GetDirectoryName(Path.GetFullPath(path))!, false);
            using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Span<byte> header = stackalloc byte[16];
            file.ReadExactly(header);
            if (!header.SequenceEqual("SQLite format 3\0"u8))
            {
                throw new InvalidDataException();
            }
            return Task.CompletedTask;
        }, token);

        await CheckAsync(checks, "FRIDA fiber supplement", "Check the optional frida-fiber.json beside the catalogue.", () =>
        {
            if (!Path.IsPathFullyQualified(catalogue))
            {
                throw new InvalidDataException();
            }
            string folder = Path.GetDirectoryName(Path.GetFullPath(catalogue))!;
            using var guard = new DirectoryGuard();
            guard.Pin(folder, false);
            string file = Path.Combine(folder, "frida-fiber.json");
            if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
            {
                throw new InvalidDataException();
            }
            using var input = File.OpenRead(file);
            _ = JsonSerializer.Deserialize<Dictionary<string, double>>(input) ?? throw new InvalidDataException();
            return Task.CompletedTask;
        }, token, true);
        await CheckAsync(checks, "Backup storage", "Check Root, NTFS permissions and disk capacity.", () =>
        {
            string path = Store.Category(checkout, false);
            using var guard = new DirectoryGuard();
            guard.CheckAccess(path, false, true, true);
            guard.CheckAccess(Path.Combine(path, ".mg-staging"), false, true, true);
            Capacity(path, "Backups", checks);
            return Task.CompletedTask;
        }, token);
        await CheckAsync(checks, "Publication registry", "Check user registry directory permissions and space.", () =>
        {
            string path = Store.Registry(Store.Category(checkout, false), false);
            using var guard = new DirectoryGuard();
            guard.CheckAccess(path, false, true);
            Capacity(path, "Registry", checks);
            return Task.CompletedTask;
        }, token);
        await CheckAsync(checks, "CSV storage", "Configure a private ExportRoot on a fixed NTFS drive.", () =>
        {
            Capacity(DataExport.CheckDirectory(checkout), "Exports", checks);
            return Task.CompletedTask;
        }, token);

        await CheckAsync(checks, "Open Food Facts", "External drink search unavailable.",
            () => PublicServiceAsync(client, "https://search.openfoodfacts.org/search?q=water&page_size=1", token), token, true);
        await CheckAsync(checks, "Figshare", "FRIDA update service unavailable.",
            () => PublicServiceAsync(client, "https://api.figshare.com/v2/articles?page_size=1", token), token, true);
    }

    /// <summary>
    /// Converts provider errors to bounded findings while preserving caller cancellation.
    /// </summary>
    private static async Task CheckAsync(List<JobCheck> checks, string name, string hint, Func<Task> probe,
        CancellationToken token, bool optional = false)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            await probe();
            checks.Add(new JobCheck(name, "Passed", "Available."));
        }
        catch (PostgresException error) when (!token.IsCancellationRequested &&
            error.SqlState is "40001" or "40P01" or "57P03")
        {
            checks.Add(new JobCheck(name, "Incomplete", "Transient database conflict. Retry the assessment."));
            throw;
        }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            checks.Add(new JobCheck(name, optional ? "Warning" : "Failed", hint));
        }
    }

    /// <summary>
    /// Reports actual available capacity with a one GiB advisory threshold.
    /// </summary>
    private static void Capacity(string path, string name, List<JobCheck> checks)
    {
        var drive = new DriveInfo(Path.GetPathRoot(path)!);
        long free = drive.AvailableFreeSpace;
        long total = drive.TotalSize;
        if (free <= 0 || total <= 0)
        {
            throw new IOException();
        }
        const long gibibyte = 1L << 30;
        string capacity = FormattableString.Invariant(
            $"{drive.Name} {free / (double)gibibyte:F2} GiB available to this user ({free} bytes), {total / (double)gibibyte:F2} GiB total.");
        checks.Add(new JobCheck(name + " space", free < gibibyte ? "Warning" : "Passed",
            free < gibibyte ? capacity + " Less than 1 GiB available." : capacity));
    }

    /// <summary>
    /// Requests only the configured private bucket metadata. Never follows redirects with credentials.
    /// </summary>
    private static async Task StorageAsync(HttpClient client, CancellationToken token)
    {
        var key = Snapshot.UserSetting("TrainingImages:ServerKey");
        if (!Uri.TryCreate(Snapshot.UserSetting("TrainingImages:SupabaseUrl"), UriKind.Absolute, out var url) ||
            url.Scheme != "https" || !url.IsDefaultPort || url.UserInfo.Length != 0 || url.PathAndQuery != "/" ||
            url.Fragment.Length != 0 || !url.Host.EndsWith(".supabase.co", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidDataException();
        }
        const string bucket = "momentum-training-images";
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(url, "/storage/v1/bucket/" + bucket));
        request.Headers.Add("apikey", key);
        if (!key.StartsWith("sb_secret_", StringComparison.Ordinal))
        {
            request.Headers.Authorization = new("Bearer", key);
        }
        using var response = await client.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        using var metadata = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        if (metadata.RootElement.GetProperty("id").GetString() != bucket || metadata.RootElement.GetProperty("public").GetBoolean())
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// Checks an optional public HTTP dependency without transferring the catalogue.
    /// </summary>
    private static async Task PublicServiceAsync(HttpClient client, string url, CancellationToken token)
    {
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
    }
}
