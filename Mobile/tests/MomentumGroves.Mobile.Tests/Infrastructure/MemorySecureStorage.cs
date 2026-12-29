namespace MomentumGroves.Mobile.Tests.Infrastructure;

internal sealed class MemorySecureStorage : ISecureStorage
{
    private readonly Dictionary<string, string> _entries = [];

    public int Count => _entries.Count;
    public bool Locked { get; set; }

    /// <summary>Simulates a platform keystore that can become available after device unlock.</summary>
    /// <param name="key">The project-specific storage key.</param>
    /// <returns>The stored value, if present.</returns>
    /// <exception cref="IOException">The simulated keystore is locked.</exception>
    public Task<string?> GetAsync(string key)
    {
        if (Locked)
        {
            throw new IOException("Locked");
        }

        return Task.FromResult(_entries.GetValueOrDefault(key));
    }

    /// <summary>Stores an isolated synthetic value when the device is unlocked.</summary>
    /// <param name="key">The project key.</param>
    /// <param name="value">The value being persisted.</param>
    /// <returns>A completed storage operation.</returns>
    /// <exception cref="IOException">The simulated keystore is locked.</exception>
    public Task SetAsync(string key, string value)
    {
        if (Locked)
        {
            throw new IOException("Locked");
        }

        _entries[key] = value;
        return Task.CompletedTask;
    }

    /// <summary>Simulates secure removal with the same unlock requirement as reads and writes.</summary>
    /// <param name="key">The project key.</param>
    /// <returns>Whether a stored value was removed.</returns>
    /// <exception cref="IOException">The simulated keystore is locked.</exception>
    public bool Remove(string key)
    {
        if (Locked)
        {
            throw new IOException("Locked");
        }

        return _entries.Remove(key);
    }

    public void RemoveAll() => _entries.Clear();
}
