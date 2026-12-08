namespace MomentumGroves.Mobile.Data;

internal sealed class NutritionConnectionException : Exception
{
    /// <summary>
    /// Indicates that the shared service could not confirm a nutrition request.
    /// </summary>
    public NutritionConnectionException() : base("Supabase could not be reached. Check the connection.")
    {
    }
}
