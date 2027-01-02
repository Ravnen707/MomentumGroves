using MomentumGroves.Mobile.ViewModels;

namespace MomentumGroves.Mobile.Tests.ViewModels;

[TestFixture]
public class SectionNavigationViewModelTests
{
    /// <summary>Switching away clears nested pages before activation so returning displays the root.</summary>
    /// <param name="origin">The section containing an open detail page.</param>
    /// <param name="destination">The next bottom navigation choice.</param>
    /// <returns>Completion of both tab selections.</returns>
    [TestCase(0, 1)]
    [TestCase(0, 2)]
    [TestCase(0, 3)]
    [TestCase(1, 0)]
    [TestCase(1, 2)]
    [TestCase(1, 3)]
    [TestCase(2, 0)]
    [TestCase(2, 1)]
    [TestCase(2, 3)]
    [TestCase(3, 0)]
    [TestCase(3, 1)]
    [TestCase(3, 2)]
    public async Task RoundTripReturnsToDefaultPage(int origin, int destination)
    {
        var navigation = new SectionNavigationViewModel();
        var depths = new[] { 1, 1, 1, 1 };
        depths[origin] = 3;
        var active = origin;
        await navigation.SelectAsync(active, destination, depths[active], () =>
        {
            depths[active] = 1;
            return Task.FromResult(true);
        }, index =>
        {
            Assert.That(depths[origin], Is.EqualTo(1));
            active = index;
        });

        Assert.That(active, Is.EqualTo(destination));
        await navigation.SelectAsync(active, origin, depths[active],
            () => throw new AssertionException("A root must not be popped."), index => active = index);
        Assert.That(active, Is.EqualTo(origin));
        await navigation.SelectAsync(active, destination, depths[active],
            () => throw new AssertionException("The original section should still be at its root."), index => active = index);
        Assert.That(active, Is.EqualTo(destination));
        depths[destination] = 2;
        await navigation.SelectAsync(active, origin, depths[active], () =>
        {
            depths[active] = 1;
            return Task.FromResult(true);
        }, index => active = index);

        Assert.That(depths[destination], Is.EqualTo(1));

        Assert.That(active, Is.EqualTo(origin));
        Assert.That(depths[active], Is.EqualTo(1));
        Assert.That(navigation.IsSelecting, Is.False);
    }

    /// <summary>Repeated taps clear a nested stack once without replacing its root.</summary>
    /// <param name="section">The active bottom tab.</param>
    /// <returns>Completion of the repeated taps.</returns>
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public async Task ReselectingPopsOnlyNestedPages(int section)
    {
        var navigation = new SectionNavigationViewModel();
        var pops = 0;
        foreach (var depth in new[] { 2, 1 })
        {
            await navigation.SelectAsync(section, section, depth, () =>
            {
                pops++;
                return Task.FromResult(true);
            }, _ => Assert.Fail("Reselecting must not recreate the root."));
        }

        Assert.That(pops, Is.EqualTo(1));
    }

    /// <summary>Overlapping selections and a cancelled pop cannot move the user to another section.</summary>
    /// <returns>Completion of the pending navigation and a successful retry.</returns>
    [Test]
    public async Task CancelledPopAndConcurrentTapKeepOriginalSection()
    {
        var navigation = new SectionNavigationViewModel();
        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = 2;
        var first = navigation.SelectAsync(active, 1, 2, () => pending.Task, index => active = index);
        Assert.That(navigation.IsSelecting, Is.True);
        await navigation.SelectAsync(active, 3, 2, () => throw new AssertionException("Second pop."),
            index => active = index);
        pending.SetResult(false);
        await first;

        Assert.That(active, Is.EqualTo(2));
        Assert.That(navigation.IsSelecting, Is.False);
        await navigation.SelectAsync(active, 1, 2, () => Task.FromResult(true), index => active = index);
        Assert.That(active, Is.EqualTo(1));
    }

    /// <summary>An unavailable stack does not activate a destination or attempt to pop.</summary>
    /// <returns>Completion of the ignored request.</returns>
    [Test]
    public async Task EmptyStackIgnoresNavigation()
    {
        var navigation = new SectionNavigationViewModel();
        await navigation.SelectAsync(0, 1, 0, () => throw new AssertionException("Missing root."),
            _ => Assert.Fail("No section should be activated."));
        Assert.That(navigation.IsSelecting, Is.False);
    }

    /// <summary>Navigation errors reach the page and release the selection guard.</summary>
    /// <param name="depth">A root for activation failure or a nested page for pop failure.</param>
    [TestCase(1)]
    [TestCase(2)]
    public void NavigationFailureReleasesGuard(int depth)
    {
        var navigation = new SectionNavigationViewModel();
        var failure = new InvalidOperationException("Navigation failed.");
        var error = Assert.ThrowsAsync<InvalidOperationException>(() => navigation.SelectAsync(1, 2, depth,
            () => Task.FromException<bool>(failure), _ => throw failure));

        Assert.That(error, Is.SameAs(failure));
        Assert.That(navigation.IsSelecting, Is.False);
    }
}
