using System.IO;
using System.Windows;

namespace MomentumGroves.BatchManager;

public partial class App : Application
{
    private static readonly string Preference = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MomentumGroves", "BatchManager", "theme.txt");

    internal bool IsDark { get; private set; }

    /// <summary>
    /// Restores the user's palette before the dashboard is created. Light is the default.
    /// </summary>
    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            if (File.Exists(Preference) && File.ReadAllText(Preference).Trim() == "Dark")
            {
                ApplyTheme(true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // An inaccessible preference must not prevent startup.
        }
        base.OnStartup(e);
    }

    /// <summary>
    /// Replaces only the palette so dynamic resources update without recreating the dashboard.
    /// </summary>
    private void ApplyTheme(bool dark)
    {
        string name = dark ? "Dark" : "Light";
        Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/MomentumGroves.BatchManager;component/Themes/{name}.xaml")
        };
        IsDark = dark;
    }

    /// <summary>
    /// Applies the change immediately and reports whether it could be saved for future launches.
    /// </summary>
    internal bool ToggleTheme()
    {
        ApplyTheme(!IsDark);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Preference)!);
            File.WriteAllText(Preference, IsDark ? "Dark" : "Light");
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
