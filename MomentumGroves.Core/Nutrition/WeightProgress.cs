namespace MomentumGroves.Core.Nutrition;

public static class WeightProgress
{
    /// <summary>Projects the active goal from up to sixty days of chronological trend measurements.</summary>
    /// <param name="points">Measured days with their full-history smoothed weights.</param>
    /// <param name="target">Active goal in kilograms.</param>
    /// <returns>Projection status, estimated arrival and weekly slope when available.</returns>
    public static (string Status, DateOnly? Date, double? WeeklyRate) Forecast(
        IEnumerable<(DateOnly Date, double Trend)> points, double target)
    {
        var history = points.ToArray();
        if (history.Length < 6 || !Valid(target))
        {
            return ("insufficient", null, null);
        }

        var latest = history[^1];
        var recent = history.Where(point => latest.Date.DayNumber - point.Date.DayNumber <= 60).ToArray();
        var first = recent[0].Date.DayNumber;
        if (recent.Length < 6 || latest.Date.DayNumber - first < 14)
        {
            return ("insufficient", null, null);
        }

        if (target >= latest.Trend)
        {
            return ("reached", null, null);
        }

        var meanDay = recent.Average(point => point.Date.DayNumber - first);
        var meanWeight = recent.Average(point => point.Trend);
        var slope = recent.Sum(point => (point.Date.DayNumber - first - meanDay) * (point.Trend - meanWeight)) /
                    recent.Sum(point => Math.Pow(point.Date.DayNumber - first - meanDay, 2));
        if (slope >= -0.01)
        {
            return ("stalled", null, null);
        }

        var days = (target - latest.Trend) / slope;
        if (!double.IsFinite(days) || days > 730 || days > DateOnly.MaxValue.DayNumber - latest.Date.DayNumber)
        {
            return ("unavailable", null, null);
        }

        return ("estimated", latest.Date.AddDays((int)Math.Ceiling(days)), slope * 7);
    }

    /// <summary>Checks the common weigh-in and target limits.</summary>
    /// <param name="kg">Weight in kilograms.</param>
    /// <returns>Whether this is a supported weight.</returns>
    public static bool Valid(double kg)
    {
        return kg is >= 20 and <= 500;
    }

    /// <summary>Advances the full-history estimate between measured days.</summary>
    /// <param name="previous">Previous estimate, or NaN at the first measurement.</param>
    /// <param name="kg">Measured weight.</param>
    /// <param name="days">Calendar days since the previous measurement.</param>
    /// <returns>The unrounded estimate.</returns>
    public static double Trend(double previous, double kg, int days)
    {
        return double.IsNaN(previous) ? kg : previous + (1 - Math.Pow(0.9, Math.Max(0, days))) * (kg - previous);
    }

    /// <summary>Resolves the editable milestone and active chart target from saved goals.</summary>
    /// <param name="current">Latest measurement or NaN.</param>
    /// <param name="final">Calculator target or NaN.</param>
    /// <param name="enabled">Whether milestones take precedence.</param>
    /// <param name="values">Saved milestones.</param>
    /// <returns>Next and lowest milestones, valid final goal and active target, with NaN for absent values.</returns>
    public static (double Next, double Lowest, double Final, double Target) Goals(double current, double final, bool enabled, double[] values)
    {
        var limit = double.IsNaN(current) ? double.PositiveInfinity : current - 0.00001;
        var milestones = values.Where(Valid).OrderDescending().ToArray();
        var next = milestones.FirstOrDefault(value => value < limit, double.NaN);
        var goal = Valid(final) ? final : double.NaN;
        var target = enabled && Valid(next) ? next : goal < limit ? goal : double.NaN;
        return (next, milestones.LastOrDefault(double.NaN), goal, target);
    }
}
