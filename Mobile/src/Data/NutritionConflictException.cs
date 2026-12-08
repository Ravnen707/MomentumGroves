namespace MomentumGroves.Mobile.Data;

internal sealed class NutritionConflictException : Exception
{
    /// <summary>
    /// Signals that the server rejected an obsolete nutrition version.
    /// </summary>
    public NutritionConflictException() : base("This data changed elsewhere. Review the refreshed values before reapplying your changes.")
    {
    }
}
