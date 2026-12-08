namespace MomentumGroves.Mobile.Data;

internal sealed class NutritionQueuedException : Exception
{
    /// <summary>
    /// Indicates that the change is safely stored for later synchronization.
    /// </summary>
    public NutritionQueuedException() : base("Saved on this phone. Pending Supabase synchronization.")
    {
    }
}
