using MomentumGroves.BatchManager.Models;

namespace MomentumGroves.Operations.Tests;

public class PlanningTests
{
    private static readonly DateTimeOffset Due = new(2026, 1, 2, 9, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Creates a synthetic daily slot at ten in Copenhagen, without accessing any local plans.
    /// </summary>
    /// <returns>A valid winter occurrence due at nine UTC.</returns>
    private static Schedule Daily()
    {
        return new Schedule(Guid.NewGuid().ToString("N"), "health", "Daily", new DateOnly(2026, 1, 1), new TimeOnly(10, 0), true, Due);
    }

    /// <summary>
    /// Checks the spring gap, the first autumn occurrence and February without a thirty-first.
    /// </summary>
    [Test]
    public void RecurrenceHonorsCopenhagenTransitionsAndShortMonths()
    {
        var clock = Daily() with { Time = new TimeOnly(2, 30) };
        var spring = new DateTimeOffset(2026, 3, 29, 0, 0, 0, TimeSpan.Zero);
        Assert.That(clock.Following(spring), Is.EqualTo(new DateTimeOffset(2026, 3, 30, 0, 30, 0, TimeSpan.Zero)));
        var autumn = new DateTimeOffset(2026, 10, 25, 0, 0, 0, TimeSpan.Zero);
        Assert.That(clock.Following(autumn), Is.EqualTo(autumn.AddMinutes(30)));
        Assert.That(clock.Following(autumn.AddMinutes(30)), Is.EqualTo(autumn.AddDays(1).AddMinutes(90)));
        var monthly = Daily() with { Start = new DateOnly(2026, 1, 31), Frequency = "Monthly" };
        Assert.That(monthly.Following(Due.AddDays(29)), Is.EqualTo(new DateTimeOffset(2026, 3, 31, 8, 0, 0, TimeSpan.Zero)));
    }

    /// <summary>
    /// Ensures a due slot is consumed exactly once, with downtime and overlap taking precedence.
    /// </summary>
    /// <param name="opened">Ownership start in seconds relative to the due time.</param>
    /// <param name="elapsed">Seconds from the scheduled instant.</param>
    /// <param name="busy">Whether another operation is running.</param>
    /// <param name="expected">Expected outcome prefix.</param>
    [TestCase(-60, 0, false, "Claimed")]
    [TestCase(0, 59, false, "Claimed")]
    [TestCase(-60, 60, false, "Missed")]
    [TestCase(1, 2, true, "Missed")]
    [TestCase(-60, 0, true, "Blocked")]
    public void ClaimsRespectOwnershipAndOverlap(int opened, int elapsed, bool busy, string expected)
    {
        var first = Daily();
        var second = Daily() with { Action = "integrity" };
        var plan = new Plan([], [first, second]);
        plan.Validate();
        var now = Due.AddSeconds(elapsed);
        var result = plan.Advance(Due.AddSeconds(opened), now, busy);
        Assert.That(result.Changed, Is.True);
        Assert.That(result.Claimed?.Id, Is.EqualTo(expected == "Claimed" ? first.Id : null));
        Assert.That(result.Rows[0].Result, Does.StartWith(expected));
        Assert.That(result.Rows[1].Result, Does.StartWith(expected == "Missed" ? "Missed" : "Blocked"));
        Assert.That(result.Rows.All(row => row.Last == Due && row.Next == Due.AddDays(1)), Is.True);
        Assert.That(first.Last, Is.Null);
        var committed = plan with { Schedules = result.Rows };
        committed.Validate();
        Assert.That(committed.Advance(Due, now, false).Changed, Is.False);
    }

    /// <summary>
    /// Rejects inconsistent or unrepresentable schedule state before any work can be claimed.
    /// </summary>
    [Test]
    public void InvalidScheduleCannotBeDispatched()
    {
        var valid = Daily();
        Schedule[] invalid =
        [
            valid with { Id = "missing" }, valid with { Action = "unknown" }, valid with { Frequency = "Hourly" },
            valid with { Enabled = false }, valid with { Next = null }, valid with { Next = Due.AddSeconds(1) },
            valid with { Last = Due }, valid with { Next = DateTimeOffset.MinValue }, valid with { Start = new DateOnly(1899, 12, 31) }
        ];
        foreach (var row in invalid)
        {
            Assert.Throws<InvalidDataException>(() => new Plan([], [row]).Validate());
        }
        Assert.Throws<InvalidDataException>(() => new Plan([], [valid, valid]).Validate());
    }

    /// <summary>
    /// Verifies dependency order, shared prerequisites, allowed retry bounds and unreachable cycles.
    /// </summary>
    [Test]
    public void PlanChecksTheEntireGraphBeforeDispatch()
    {
        var rules = new Dictionary<string, Policy>
        {
            ["backup"] = new(["integrity", "audit"], 0, 1),
            ["integrity"] = new(["health"], 5, 3600),
            ["audit"] = new(["health"], 1, 1)
        };
        var plan = new Plan(rules, []);
        plan.Validate();
        Assert.That(plan.Order("backup"), Is.EqualTo(new[] { "health", "integrity", "audit", "backup" }));
        rules["export"] = new(["export"], 0, 10);
        Assert.Throws<InvalidDataException>(plan.Validate);
        rules["export"] = new(["health", "health"], 0, 10);
        Assert.Throws<InvalidDataException>(plan.Validate);
        rules["export"] = new(["unknown"], 0, 10);
        Assert.Throws<InvalidDataException>(plan.Validate);
    }

    /// <summary>
    /// Disallows retrying side effects or scheduling unbounded inspection retries.
    /// </summary>
    /// <param name="action">Operation under review.</param>
    /// <param name="retries">Requested additional attempts.</param>
    /// <param name="delay">Retry delay in seconds.</param>
    [TestCase("backup", 1, 30)]
    [TestCase("export", 1, 30)]
    [TestCase("audit", -1, 30)]
    [TestCase("integrity", 6, 30)]
    [TestCase("health", 0, 0)]
    [TestCase("health", 0, 3601)]
    [TestCase("restore", 0, 10)]
    public void InvalidPolicyIsRejected(string action, int retries, int delay)
    {
        var plan = new Plan(new Dictionary<string, Policy> { [action] = new([], retries, delay) }, []);
        Assert.Throws<InvalidDataException>(plan.Validate);
    }
}
