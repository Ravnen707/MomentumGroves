namespace MomentumGroves.Mobile.Configuration;

public sealed record DataProvider(bool IsCloud)
{
    internal const string ProjectUrlKey = "data.supabase.url";
    internal const string PublishableKey = "data.supabase.publishable";
    internal const string CloudEnabledKey = "data.supabase.enabled";

    internal int AccountRevision { get; set; }

    public string Name => IsCloud ? "Supabase" : "Standalone (local JSON)";
    public string FoodSuffix => IsCloud ? "" : "  • Pending sync";

    public string TrainingSaved => IsCloud
        ? "Weight saved to Supabase."
        : "Weight saved on this phone. Open Settings > PC Settings to send it.";
}