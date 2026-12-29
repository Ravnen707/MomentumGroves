using System.Text;
using System.Text.Json;
using MomentumGroves.BatchManager.Models;
using MomentumGroves.BatchManager.Services;

namespace MomentumGroves.Operations.Tests;

public class WorkflowTests
{
    /// <summary>
    /// Builds an isolated controller history from the specified terminal stages.
    /// </summary>
    /// <param name="action">Controller action.</param>
    /// <param name="jobs">Ordered stage names.</param>
    /// <returns>The synthetic run.</returns>
    private static Entry[] History(string action, params string[] jobs)
    {
        var start = new Entry("run", "live", "controller", "Running", Detail: action);
        var end = start with { State = "Successful", Code = 0, Ended = DateTimeOffset.UnixEpoch };
        return [start, .. jobs.Select(job => end with { Job = job }), end];
    }

    /// <summary>
    /// Rejects missing, mixed, repeated and unsuccessful stage records even with a successful controller.
    /// </summary>
    /// <param name="action">Requested workflow.</param>
    /// <param name="stages">Required successful stages.</param>
    [TestCase("backup", "preflight connect create validate publish report")]
    [TestCase("restore", "restore-connect select restore report")]
    [TestCase("restore", "preflight select restore report")]
    [TestCase("probe", "probe-paths probe-source report")]
    [TestCase("probe-restore", "probe-input report")]
    [TestCase("check", "preflight history report")]
    [TestCase("probe-health", "probe-health report")]
    public void CompletionRequiresOneConsistentRun(string action, string stages)
    {
        var events = History(action, stages.Split(' '));
        Assert.That(Workflow.Succeeded(events), Is.True);
        Assert.That(Workflow.Succeeded(events[..^1]), Is.False);
        Assert.That(Workflow.Succeeded([events[0], .. events[2..]]), Is.False);
        Assert.That(Workflow.Succeeded([events[0], .. events]), Is.False);
        var first = events[1];
        Entry[] invalid =
        [
            first with { Run = "foreign" }, first with { Profile = "practice" }, first with { Code = 1 },
            first with { State = "Failed" }, first with { Ended = null }, first with { Job = "controller" }
        ];
        foreach (var replacement in invalid)
        {
            events[1] = replacement;
            Assert.That(Workflow.Succeeded(events), Is.False, replacement.ToString());
        }
    }

    /// <summary>
    /// Requires warning propagation and a verified export count.
    /// </summary>
    [Test]
    public void AssessmentCannotHideFailuresOrMissingOutputs()
    {
        var health = History("health", "probe-health", "health", "report");
        var warning = new CheckResult("Storage", "Warning", "Low space", 1, []);
        var summary = warning with { Name = "Assessment" };
        Assert.That(Workflow.Succeeded(health), Is.False);
        health[2] = health[2] with { Checks = [warning, summary] };
        Assert.That(Workflow.Succeeded(health), Is.True);
        CheckResult[] invalid =
        [
            warning with { Name = "Assessment" }, warning with { State = "Failed" }, warning with { State = "Passed" },
            warning with { Count = -1 }, warning with { Identifiers = [null!] }, warning with { Detail = null! }
        ];
        foreach (var check in invalid)
        {
            health[2] = health[2] with { Checks = [check, summary] };
            Assert.That(Workflow.Succeeded(health), Is.False);
        }

        var export = History("export", "probe-export", "export", "report");
        var file = new CheckResult("Rows", "Passed", "Verified", 12, []);
        var published = file with { Name = "Published", Count = 1 };
        export[2] = export[2] with { Checks = [file, published] };
        Assert.That(Workflow.Succeeded(export), Is.True);
        export[2] = export[2] with { Checks = [file, published with { Count = 2 }] };
        Assert.That(Workflow.Succeeded(export), Is.False);
    }

    /// <summary>
    /// Consumes complete matching events once and rejects foreign records without queuing them.
    /// </summary>
    /// <param name="run">Incoming run ID.</param>
    /// <param name="profile">Incoming environment.</param>
    [TestCase("other", "live")]
    [TestCase("run", "practice")]
    public void TransientEventsAreIsolated(string run, string profile)
    {
        var journal = new Journal("run", true);
        var valid = new Entry("run", "live", "probe-health", "Running");
        var foreign = valid with { Run = run, Profile = profile };
        string input = "console noise\nMG_EVENT " + JsonSerializer.Serialize(valid) + "\nMG_EVENT " + JsonSerializer.Serialize(foreign);
        using var reader = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(input)));
        Assert.ThrowsAsync<InvalidDataException>(() => journal.ReceiveAsync(reader, "live"));
        Assert.That(journal.Read(), Is.EqualTo(new[] { valid }));
        Assert.That(journal.Read(), Is.Empty);
        using var malformed = new StreamReader(new MemoryStream("MG_EVENT {"u8.ToArray()));
        Assert.ThrowsAsync<JsonException>(() => journal.ReceiveAsync(malformed, "live"));
        Assert.That(journal.Read(), Is.Empty);
    }

    /// <summary>
    /// Requires final stage success and preserves cancellation, blocking and deadline distinctions.
    /// </summary>
    /// <param name="code">Dispatch exit status.</param>
    /// <param name="stageCode">First stage exit status.</param>
    /// <param name="expected">Expected operator outcome.</param>
    [TestCase(0, 0, "Successful")]
    [TestCase(0, 1, "Failed")]
    [TestCase(1, 0, "Failed")]
    [TestCase(76, 0, "Cancelled")]
    [TestCase(0, 76, "Cancelled")]
    [TestCase(77, 76, "Timed out")]
    [TestCase(78, 77, "Blocked")]
    public void DashboardReflectsControllerAndStageOutcomes(int code, int stageCode, string expected)
    {
        var history = History("probe-restore", "probe-input", "report");
        var stage = history[1] with { Code = stageCode, State = stageCode == 0 ? "Successful" : "Failed" };
        Assert.That(Workflow.Outcome(code, history, [stage, history[2]]), Is.EqualTo(expected));
    }
}
