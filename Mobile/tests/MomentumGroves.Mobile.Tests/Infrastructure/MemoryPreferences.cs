namespace MomentumGroves.Mobile.Tests.Infrastructure;

/// <summary>Isolates PC settings and legacy keys from the device preferences.</summary>
public class MemoryPreferences : IPreferences
{
    private readonly Dictionary<(string? Scope, string Key), object?> _values = [];

    /// <summary>Checks for a saved preference.</summary>
    /// <param name="key">Preference name.</param>
    /// <param name="sharedName">Optional settings scope.</param>
    /// <returns>Whether the preference exists in this scope.</returns>
    public bool ContainsKey(string key, string? sharedName = null)
    {
        return _values.ContainsKey((sharedName, key));
    }

    /// <summary>Deletes a preference.</summary>
    /// <param name="key">Preference name.</param>
    /// <param name="sharedName">Optional settings scope.</param>
    public void Remove(string key, string? sharedName = null)
    {
        _values.Remove((sharedName, key));
    }

    /// <summary>Deletes the settings in one scope.</summary>
    /// <param name="sharedName">Optional settings scope.</param>
    public void Clear(string? sharedName = null)
    {
        foreach (var entry in _values.Keys.Where(entry => entry.Scope == sharedName).ToArray())
        {
            _values.Remove(entry);
        }
    }

    /// <summary>Stores a typed preference.</summary>
    /// <typeparam name="TValue">Preference type.</typeparam>
    /// <param name="key">Preference name.</param>
    /// <param name="value">New value.</param>
    /// <param name="sharedName">Optional settings scope.</param>
    public void Set<TValue>(string key, TValue value, string? sharedName = null)
    {
        _values[(sharedName, key)] = value;
    }

    /// <summary>Retrieves a typed preference.</summary>
    /// <typeparam name="TValue">Preference type.</typeparam>
    /// <param name="key">Preference name.</param>
    /// <param name="defaultValue">Value returned for an absent preference.</param>
    /// <param name="sharedName">Optional settings scope.</param>
    /// <returns>The stored value or the supplied default.</returns>
    public TValue Get<TValue>(string key, TValue defaultValue, string? sharedName = null)
    {
        return _values.TryGetValue((sharedName, key), out var value) ? (TValue)value! : defaultValue;
    }
}
