namespace MomentumGroves.Core.Training;

public static class TrainingWeek
{
    /// <summary>
    /// Finds the Monday of the selected training week.
    /// </summary>
    /// <param name="date">The selected local calendar date.</param>
    /// <returns>The Monday of that week.</returns>
    public static DateOnly Start(DateOnly date)
    {
        return date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
    }
}
