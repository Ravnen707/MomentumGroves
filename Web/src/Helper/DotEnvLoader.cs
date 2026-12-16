namespace MomentumGroves.Helper;

/// <summary>
/// Loads local environment settings before ASP.NET Core configuration is created.
/// Values in the .env file take precedence over existing process environment variables.
/// </summary>
public static class DotEnvLoader
{
    /// <summary>
    /// Loads environment variables from the supplied dotenv file.
    /// </summary>
    /// <param name="path">The path to the file to process.</param>
    public static void Load(string path)
    {
        if (!File.Exists(path))
        {
            return;
        }

        foreach (var (name, value) in ReadSettings(File.ReadLines(path)))
        {
            Environment.SetEnvironmentVariable(name, value);
        }
    }

    /// <summary>
    /// Parses dotenv assignments in file order without changing the process environment.
    /// </summary>
    /// <param name="lines">The lines of the dotenv file.</param>
    /// <returns>Setting names and unquoted values, including repeated assignments.</returns>
    public static IEnumerable<KeyValuePair<string, string>> ReadSettings(IEnumerable<string> lines)
    {
        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith("export ", StringComparison.Ordinal))
            {
                line = line[7..].TrimStart();
            }

            var separator = line.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var name = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (value.Length >= 2 && ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
            {
                value = value[1..^1];
            }

            yield return new KeyValuePair<string, string>(name, value);
        }
    }
}