using MomentumGroves.Batch.Configuration;

namespace MomentumGroves.Batch.Jobs;

internal sealed class Retention(string folder, string registry, string run)
{
    internal string Staging => Path.Combine(folder, ".mg-staging");
    internal string Work => Path.Combine(Staging, run);
    internal string Temp => Path.Combine(Work, "snapshot.partial");
    internal string Record => Path.Combine(registry, run + ".created");
    internal string Seal => Path.Combine(registry, run + ".validated");
    internal bool Published { get; private set; }

    /// <summary>
    /// Recovers a rename completed before the registry commit. Never publishes a leftover temporary file.
    /// </summary>
    internal void Recover()
    {
        RecoverRetirements();
        RecoverPublications();
        QuarantineAbandonedWork();
    }

    /// <summary>
    /// Restores the publication record when retirement stopped before the snapshot was removed.
    /// </summary>
    /// <exception cref="InvalidDataException">A retiring record has an unsafe filename.</exception>
    private void RecoverRetirements()
    {
        foreach (string retiring in Directory.EnumerateFiles(registry, "*.published.retiring"))
        {
            string entry = Path.ChangeExtension(retiring, null);
            string name = Path.GetFileNameWithoutExtension(entry);
            if (!Store.ValidName(name))
            {
                throw new InvalidDataException();
            }
            try
            {
                _ = File.GetAttributes(Path.Combine(folder, name));
                File.Move(retiring, entry);
            }
            catch (FileNotFoundException)
            {
                File.Move(retiring, entry + ".retired");
            }
        }
    }

    /// <summary>
    /// Finalizes verified renames and marks missing pending snapshots as abandoned.
    /// </summary>
    /// <exception cref="InvalidDataException">A pending name or manifest is invalid.</exception>
    private void RecoverPublications()
    {
        foreach (string pending in Directory.EnumerateFiles(registry, "*.pending"))
        {
            string name = Path.GetFileNameWithoutExtension(pending);
            if (!Store.ValidName(name))
            {
                throw new InvalidDataException();
            }
            string path = Path.Combine(folder, name);
            try
            {
                Manifest.Verify(path, pending);
            }
            catch (FileNotFoundException) when (!File.Exists(path))
            {
                File.Move(pending, pending + ".abandoned");
                continue;
            }
            File.Move(pending, pending[..^8] + ".published");
        }
    }

    /// <summary>
    /// Quarantines registered staging directories without following links or deleting their contents.
    /// </summary>
    private void QuarantineAbandonedWork()
    {
        // Move only registered work directories. Never recurse into or purge their contents.
        foreach (string active in Directory.EnumerateFiles(registry, "*.active"))
        {
            string id = Path.GetFileNameWithoutExtension(active);
            if (!Guid.TryParseExact(id, "N", out _) || id == run)
            {
                throw new InvalidDataException();
            }
            string old = Path.Combine(Staging, id);
            if (Directory.Exists(old))
            {
                if (File.GetAttributes(old).HasFlag(FileAttributes.ReparsePoint))
                {
                    throw new InvalidDataException();
                }
                Directory.Move(old, old + ".quarantine");
            }
            File.Move(active, active + ".abandoned");
        }
    }

    /// <summary>
    /// Reserves a fresh isolated directory before allowing SQLite to create any sidecars.
    /// </summary>
    internal void Begin()
    {
        if (Directory.Exists(Work))
        {
            throw new InvalidDataException();
        }
        File.Open(Path.Combine(registry, run + ".active"), FileMode.CreateNew).Dispose();
        Directory.CreateDirectory(Work);
    }

    /// <summary>
    /// Removes only the empty working directory and its reservation after a clean publication.
    /// Unexpected contents remain isolated for the next recovery pass.
    /// </summary>
    internal void Finish()
    {
        if (File.GetAttributes(Work).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidDataException();
        }
        Directory.Delete(Work, false);
        File.Delete(Path.Combine(registry, run + ".active"));
    }

    /// <summary>
    /// Returns registry entries in generation order. Missing files must fail validation.
    /// </summary>
    private string[] Entries()
    {
        var entries = Directory.GetFiles(registry, "*.published").OrderDescending(StringComparer.Ordinal).ToArray();
        if (entries.Any(path => !Store.ValidName(Path.GetFileNameWithoutExtension(path))))
        {
            throw new InvalidDataException();
        }
        return entries;
    }

    /// <summary>
    /// Checks access to publication inputs without requiring an existing generation
    /// or advancing any interrupted registry transitions.
    /// </summary>
    internal void ProbePublishedInputs(CancellationToken token)
    {
        foreach (string entry in Entries())
        {
            token.ThrowIfCancellationRequested();
            Manifest.ProbeInput(Path.Combine(folder, Path.GetFileNameWithoutExtension(entry)), entry);
        }
    }

    /// <summary>
    /// Checks every registered generation and reports failures by newest-first position.
    /// </summary>
    internal string ValidateHistory()
    {
        string[] entries = Entries();
        if (entries.Length == 0)
        {
            return "No registered snapshots. Check the selected profile.";
        }
        var invalid = new List<int>();
        for (int i = 0; i < entries.Length; i++)
        {
            try
            {
                Manifest.Verify(Path.Combine(folder, Path.GetFileNameWithoutExtension(entries[i])), entries[i]);
            }
            catch (Exception)
            {
                invalid.Add(i + 1);
            }
        }
        return invalid.Count == 0 ? "" : "Check missing or damaged generations " + string.Join(", ", invalid);
    }

    /// <summary>
    /// Commits with a same-volume rename and a recoverable registry transition.
    /// Retention begins only after the new generation and all predecessors verify.
    /// </summary>
    internal void Publish(CancellationToken token)
    {
        var older = Entries();
        string name = FormattableString.Invariant($"mg-{DateTime.UtcNow:yyyyMMddHHmmssfffffff}-{run}.mgbackup.sqlite");
        string target = Path.Combine(folder, name);
        string record = Path.Combine(registry, name);
        if (File.Exists(target) || older.Any(entry => string.CompareOrdinal(entry, record) >= 0))
        {
            throw new IOException();
        }
        Manifest.Verify(Temp, Seal);
        token.ThrowIfCancellationRequested();
        File.Move(Seal, record + ".pending");
        File.Move(Temp, target);
        using var latest = File.OpenRead(target);
        Manifest.Verify(target, record + ".pending");
        File.Move(record + ".pending", record + ".published");
        Published = true;
        using var previous = older.Length == 0 ? null :
            File.OpenRead(Path.Combine(folder, Path.GetFileNameWithoutExtension(older[0])));
        var verified = older.Select(entry =>
        {
            string path = Path.Combine(folder, Path.GetFileNameWithoutExtension(entry));
            return (Entry: entry, Path: path, Owner: Manifest.Verify(path, entry));
        }).ToArray();
        foreach (var old in verified.Skip(1))
        {
            token.ThrowIfCancellationRequested();
            File.Move(old.Entry, old.Entry + ".retiring");
            try
            {
                old.Owner.DeleteOwned(old.Path);
            }
            catch
            {
                File.Move(old.Entry + ".retiring", old.Entry);
                throw;
            }
            File.Move(old.Entry + ".retiring", old.Entry + ".retired");
        }
    }
}
