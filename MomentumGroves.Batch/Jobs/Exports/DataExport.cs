using System.Globalization;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using MomentumGroves.Batch.Configuration;
using Npgsql;

namespace MomentumGroves.Batch.Jobs;

internal static class DataExport
{
    /// <summary>
    /// Requires an existing private root. Checks effective access without creating a test file.
    /// </summary>
    internal static string CheckDirectory(string checkout)
    {
        var settings = Store.Load(checkout);
        string path = settings.ExportRoot ?? "";
        if (!OperatingSystem.IsWindows() || !Path.IsPathFullyQualified(path) || path.Length < 4 ||
            path[1] != ':' || path[2] is not ('/' or '\\'))
        {
            throw new InvalidDataException();
        }
        path = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        var reserved = new List<string> { Store.Local, Path.TrimEndingDirectorySeparator(Path.GetFullPath(checkout)) };
        if (!string.IsNullOrWhiteSpace(settings.Root))
        {
            reserved.Add(Store.Category(checkout, false));
        }
        if (path.Length <= 3 || reserved.Any(p => Store.Within(path, p) || Store.Within(p, path)))
        {
            throw new InvalidDataException();
        }
        using var guard = new DirectoryGuard();
        guard.CheckAccess(path, true, true, true);
        RequirePrivate(path);
        if (new DriveInfo(Path.GetPathRoot(path)!).AvailableFreeSpace <= 0)
        {
            throw new IOException();
        }
        return path;
    }

    /// <summary>
    /// Rejects shared access including inherited grants that would expose newly created files.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void RequirePrivate(string path)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new UnauthorizedAccessException();
        var security = new DirectoryInfo(path).GetAccessControl();
        if (!user.Equals(security.GetOwner(typeof(SecurityIdentifier))))
        {
            throw new UnauthorizedAccessException();
        }
        bool granted = false;
        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType != AccessControlType.Allow)
            {
                continue;
            }
            var sid = (SecurityIdentifier)rule.IdentityReference;
            if (sid.Equals(user))
            {
                granted = true;
            }
            else if (!sid.IsWellKnown(WellKnownSidType.LocalSystemSid) &&
                     !sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) &&
                     !sid.IsWellKnown(WellKnownSidType.CreatorOwnerSid))
            {
                throw new UnauthorizedAccessException();
            }
        }
        if (!granted)
        {
            throw new UnauthorizedAccessException();
        }
    }

    /// <summary>
    /// Creates a fresh, owner-only staging directory with an explicit inheritable DACL.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void CreatePrivate(string staging)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var acl = new DirectorySecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new FileSystemAccessRule(identity.User ?? throw new UnauthorizedAccessException(),
            FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None, AccessControlType.Allow));
        if (Path.Exists(staging))
        {
            throw new IOException();
        }
        new DirectoryInfo(staging).Create(acl);
    }

    /// <summary>
    /// Writes and independently checks a consistent read before a single same-volume directory rename.
    /// No existing export is modified. Interrupted staging directories are never publication candidates.
    /// </summary>
    internal static async Task<string> PublishAsync(string checkout, string run, List<JobCheck> checks, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }
        string root = CheckDirectory(checkout);
        using var parent = new DirectoryGuard();
        parent.Pin(root, false);
        RequirePrivate(root);
        using var reservation = new FileStream(Path.Combine(root, ".export.lock"), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, 4096, FileOptions.DeleteOnClose);
        var stamp = DateTimeOffset.UtcNow;
        string folder = FormattableString.Invariant($"export-{stamp:yyyyMMddTHHmmssfffffffZ}-{run}");
        string staging = Path.Combine(root, ".partial-" + Guid.NewGuid().ToString("N"));
        CreatePrivate(staging);
        var owned = new List<string>();
        bool published = false;
        try
        {
            using (var guard = new DirectoryGuard())
            {
                guard.Pin(staging, false);
                RequirePrivate(staging);
                await WriteAsync(staging, stamp, owned, checks, token);
                if (Directory.GetFileSystemEntries(staging).Length != owned.Count)
                {
                    throw new InvalidDataException();
                }
            }
            token.ThrowIfCancellationRequested();
            Directory.Move(staging, Path.Combine(root, folder));
            published = true;
            checks.Add(new JobCheck("Published", "Passed", folder, LiveData.Portable.Length));
            return "Verified CSV export published in " + folder;
        }
        finally
        {
            if (!published)
            {
                using (var cleanup = new DirectoryGuard())
                {
                    cleanup.Pin(staging, false);
                    foreach (string file in owned)
                    {
                        File.Delete(file);
                    }
                }
                Directory.Delete(staging, false);
            }
        }
    }

    /// <summary>
    /// Streams allowlisted entities, then compares every CSV record to a fresh read of the same snapshot.
    /// </summary>
    private static async Task WriteAsync(string staging, DateTimeOffset stamp, List<string> owned,
        List<JobCheck> checks, CancellationToken token)
    {
        await using var source = Snapshot.Source();
        await using var snapshot = await LiveData.BeginAsync(source, token);
        var entities = new List<object>();
        foreach (var entity in LiveData.Portable)
        {
            token.ThrowIfCancellationRequested();
            string filename = entity.Table + ".csv";
            string path = Path.Combine(staging, filename);
            await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, true);
            owned.Add(path);
            long count = await TransferAsync(snapshot, entity, file, false, token);
            await file.FlushAsync(token);
            file.Position = 0;
            if (count != await TransferAsync(snapshot, entity, file, true, token) || file.Position != file.Length)
            {
                throw new InvalidDataException();
            }
            entities.Add(new { entity = entity.Table, filename, records = count });
            checks.Add(new JobCheck(entity.Table, "Passed", "CSV verified against source.", count));
        }
        await snapshot.RollbackAsync(token);
        byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(new
        {
            exportedUtc = stamp, entities, encoding = "UTF-8", nullField = "unquoted empty",
            textEscaping = "Remove one leading apostrophe from text fields that start with an apostrophe."
        }, new JsonSerializerOptions { WriteIndented = true });
        string manifestPath = Path.Combine(staging, "manifest.json");
        await using var output = new FileStream(manifestPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        owned.Add(manifestPath);
        await output.WriteAsync(manifest, token);
        await output.FlushAsync(token);
        output.Position = 0;
        var copy = new byte[manifest.Length];
        await output.ReadExactlyAsync(copy, token);
        if (!manifest.SequenceEqual(copy) || output.Position != output.Length)
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// Uses stable primary key order and byte-exact comparison, including embedded newlines.
    /// </summary>
    private static async Task<long> TransferAsync(NpgsqlTransaction snapshot, Entity entity, Stream file,
        bool verify, CancellationToken token)
    {
        string sql = $"SELECT {entity.Columns} FROM momentum_groves.{entity.Table} ORDER BY {entity.Key}";
        await using var command = new NpgsqlCommand(sql, snapshot.Connection, snapshot);
        await using var rows = await command.ExecuteReaderAsync(token);
        entity.CheckProjection(rows);
        long count = 0;
        string record = entity.Columns;
        do
        {
            byte[] expected = Encoding.UTF8.GetBytes(record + "\r\n");
            if (verify)
            {
                var actual = new byte[expected.Length];
                await file.ReadExactlyAsync(actual, token);
                if (!expected.SequenceEqual(actual))
                {
                    throw new InvalidDataException();
                }
            }
            else
            {
                await file.WriteAsync(expected, token);
            }
            if (!await rows.ReadAsync(token))
            {
                return count;
            }
            if (entity.Table == "mobilefoodimports" && (rows.IsDBNull(0) || !Guid.TryParseExact(rows.GetString(0), "D", out _)))
            {
                throw new InvalidDataException();
            }
            record = string.Join(",", Enumerable.Range(0, rows.FieldCount).Select(i => Field(rows.GetValue(i))));
            count++;
        } while (true);
    }

    /// <summary>
    /// Preserves round-trip floating point values and escapes spreadsheet formulas reversibly.
    /// </summary>
    private static string Field(object value)
    {
        if (value is string text)
        {
            if (text.StartsWith('\'') || text.StartsWith('\t') || text.StartsWith('\r') || text.StartsWith('\n') ||
                text.TrimStart() is ['=' or '+' or '-' or '@' or '\'', ..])
            {
                text = "'" + text;
            }
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }
        return value switch
        {
            DBNull => "",
            int number => number.ToString(CultureInfo.InvariantCulture),
            long number => number.ToString(CultureInfo.InvariantCulture),
            double number when double.IsFinite(number) => number.ToString("R", CultureInfo.InvariantCulture),
            _ => throw new InvalidDataException()
        };
    }
}
