using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Win32.SafeHandles;
using MomentumGroves.Repositories;

namespace MomentumGroves.Batch.Jobs;

internal sealed record Manifest(string Id, string Hash, string Schema, Dictionary<string, long> Counts)
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoNative
    {
        internal uint Attributes, CreatedLow, CreatedHigh, AccessLow, AccessHigh, WrittenLow, WrittenHigh;
        internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    /// <summary>
    /// Reads the stable volume and file index from the already opened NTFS object.
    /// </summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInfoNative info);

    /// <summary>
    /// Opens a candidate for exclusive read and disposition without following reparse points.
    /// </summary>
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share,
        IntPtr security, FileMode mode, uint flags, IntPtr template);

    /// <summary>
    /// Applies FileDispositionInfo to the verified object instead of resolving its name again.
    /// </summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int type, ref int value, uint size);

    /// <summary>
    /// Binds an independently stored manifest to one NTFS object and rejects hard links.
    /// </summary>
    private static string Identity(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandle(handle, out var info) || info.Links != 1 ||
            (info.Attributes & (uint)FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException();
        }
        return $"{info.Volume:X8}{info.IndexHigh:X8}{info.IndexLow:X8}{info.CreatedHigh:X8}{info.CreatedLow:X8}";
    }

    /// <summary>
    /// Deletes the exact object checked under an exclusive handle, without reopening by name.
    /// </summary>
    internal void DeleteOwned(string path)
    {
        using var handle = CreateFile(path, 0x80010000, FileShare.None, IntPtr.Zero,
            FileMode.Open, 0x00200000, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            throw new IOException();
        }
        using var stream = new FileStream(handle, FileAccess.Read);
        Check(stream);
        int delete = 1;
        if (!SetFileInformationByHandle(handle, 4, ref delete, sizeof(int)))
        {
            throw new IOException();
        }
    }

    /// <summary>
    /// Fingerprints SQLite's complete DDL, including keys, types, checks and indexes.
    /// </summary>
    private static string Fingerprint(SqliteConnection db)
    {
        using var command = db.CreateCommand();
        command.CommandText = "SELECT type,name,sql FROM sqlite_schema ORDER BY type,name";
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read())
        {
            rows.Add(JsonSerializer.Serialize(new[] { reader[0], reader[1], reader[2] }));
        }
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(rows)));
    }

    /// <summary>
    /// Builds the expected DDL from the repository definition independently of the snapshot.
    /// </summary>
    private static string Expected()
    {
        using var db = Snapshot.Open(":memory:", SqliteOpenMode.Memory);
        using var command = db.CreateCommand();
        command.CommandText = SupabaseBackupRepository.BackupSchema;
        command.ExecuteNonQuery();
        return Fingerprint(db);
    }

    /// <summary>
    /// Saves the original counts and checksum before the validation job starts.
    /// </summary>
    internal static void Capture(string path, string destination, Dictionary<string, long> counts)
    {
        using var input = File.OpenRead(path);
        var record = new Manifest(Identity(input.SafeFileHandle), Convert.ToHexString(SHA256.HashData(input)),
            Expected(), counts);
        using var output = File.Open(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(output, record);
        output.Flush(true);
    }

    /// <summary>
    /// Checks identity and bytes while the file remains locked against modification.
    /// </summary>
    private void Check(FileStream input)
    {
        if (Identity(input.SafeFileHandle) != Id || Convert.ToHexString(SHA256.HashData(input)) != Hash)
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// Checks the registered input and format without restoring or scanning the saved data.
    /// Full checksum and row verification belong to the separate integrity action.
    /// </summary>
    internal static void ProbeInput(string path, string record)
    {
        CheckPaths(path, record);
        using var input = File.OpenRead(path);
        var manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(record)) ?? throw new InvalidDataException();
        Span<byte> header = stackalloc byte[100];
        input.ReadExactly(header);
        if (Identity(input.SafeFileHandle) != manifest.Id || !header[..16].SequenceEqual("SQLite format 3\0"u8) ||
            manifest.Schema != Expected() || manifest.Hash is not { Length: 64 } ||
            manifest.Counts == null || manifest.Counts.Count != SupabaseBackupRepository.Tables.Count ||
            SupabaseBackupRepository.Tables.Any(table => !manifest.Counts.TryGetValue(table, out long count) || count < 0))
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// Verifies the independently recorded source counts, expected schema and SQLite invariants.
    /// </summary>
    internal static Manifest Verify(string path, string record, Action<string>? checking = null)
    {
        CheckPaths(path, record);
        using var input = File.OpenRead(path);
        var manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(record)) ?? throw new InvalidDataException();
        manifest.Check(input);
        using var db = Snapshot.Open(path, SqliteOpenMode.ReadOnly);
        manifest.VerifyDatabase(db, checking);
        return manifest;
    }

    /// <summary>
    /// Rejects reparse points and unexpected SQLite sidecars before opening either file.
    /// </summary>
    private static void CheckPaths(string path, string record)
    {
        if ((File.GetAttributes(path) | File.GetAttributes(record)).HasFlag(FileAttributes.ReparsePoint) ||
            File.Exists(path + "-wal") || File.Exists(path + "-journal") || File.Exists(path + "-shm"))
        {
            throw new InvalidDataException();
        }
    }

    /// <summary>
    /// Checks either the original or the independently restored database against publication metadata.
    /// </summary>
    internal void VerifyDatabase(SqliteConnection db, Action<string>? checking = null)
    {
        checking?.Invoke("Check schema compatibility and table definitions.");
        if (Schema != Expected() || Fingerprint(db) != Schema ||
            Counts.Count != SupabaseBackupRepository.Tables.Count)
        {
            throw new InvalidDataException();
        }
        using var command = db.CreateCommand();
        checking?.Invoke("Check SQLite integrity and constraints.");
        command.CommandText = "PRAGMA integrity_check";
        if (!Equals(command.ExecuteScalar(), "ok"))
        {
            throw new InvalidDataException();
        }
        checking?.Invoke("Check foreign key relationships.");
        command.CommandText = "PRAGMA foreign_key_check";
        if (command.ExecuteScalar() != null)
        {
            throw new InvalidDataException();
        }
        foreach (string table in SupabaseBackupRepository.Tables)
        {
            checking?.Invoke($"Check published count for {table}.");
            command.CommandText = $"SELECT COUNT(*) FROM [{table}]";
            if (!Counts.TryGetValue(table, out long count) || !Equals(command.ExecuteScalar(), count))
            {
                throw new InvalidDataException();
            }
        }
    }
}
