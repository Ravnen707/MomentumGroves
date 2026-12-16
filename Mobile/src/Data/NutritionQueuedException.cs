namespace MomentumGroves.Mobile.Data;

/// <summary>
/// Signals that a nutrition change was stored locally for later synchronization.
/// </summary>
public class NutritionQueuedException : Exception
{
    /// <summary>
    /// Indicates that the change is safely stored for later synchronization.
    /// </summary>
    public NutritionQueuedException() : base("Saved on this phone. Pending Supabase synchronization.")
    {
    }
}