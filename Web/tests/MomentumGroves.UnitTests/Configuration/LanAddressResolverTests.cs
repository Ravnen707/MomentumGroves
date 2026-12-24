using System.Net;
using System.Net.NetworkInformation;
using System.Reflection;
using MomentumGroves.Configuration;

namespace MomentumGroves.Tests.Configuration;

[TestFixture]
public class LanAddressResolverTests
{
    private static readonly IPAddress Saved = IPAddress.Parse("192.168.0.191");
    private static readonly IPAddress Renewed = IPAddress.Parse("192.168.0.190");
    private const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;

    private static readonly Func<IPAddress, IEnumerable<IPAddress>, IPAddress?> SelectAddress =
        typeof(LanAddressResolver).GetMethod("SelectAddress", PrivateStatic)!
            .CreateDelegate<Func<IPAddress, IEnumerable<IPAddress>, IPAddress?>>();

    private static readonly Func<UnicastIPAddressInformation, IPAddress, bool> IsReplacement =
        typeof(LanAddressResolver).GetMethod("IsReplacement", PrivateStatic)!
            .CreateDelegate<Func<UnicastIPAddressInformation, IPAddress, bool>>();

    /// <summary>Checks that a renewed lease can replace the stale address without treating duplicate entries as ambiguous.</summary>
    [Test]
    public void ChangedLeaseSelectsTheOnlyDistinctReplacement()
    {
        Assert.That(SelectAddress(Saved, [Renewed, Renewed]), Is.EqualTo(Renewed));
    }

    /// <summary>Checks that a configured address appearing after multiple alternatives still wins.</summary>
    [Test]
    public void AssignedAddressTakesPriorityOverAlternatives()
    {
        Assert.That(SelectAddress(Saved, [Renewed, IPAddress.Parse("192.168.0.189"), Saved]), Is.EqualTo(Saved));
    }

    /// <summary>Checks that an offline PC does not reuse an unassigned address.</summary>
    [Test]
    public void NoLanAddressesDisablesSync()
    {
        Assert.That(SelectAddress(Saved, []), Is.Null);
    }

    /// <summary>Checks that competing LAN addresses cannot silently redirect synchronization.</summary>
    [Test]
    public void AmbiguousReplacementsDisableSync()
    {
        Assert.That(SelectAddress(Saved, [Renewed, IPAddress.Parse("192.168.0.189")]), Is.Null);
    }

    /// <summary>Checks that the candidate's actual prefix determines whether the saved address belongs to its subnet.</summary>
    /// <param name="saved">The former private address.</param>
    /// <param name="current">The newly assigned address.</param>
    /// <param name="prefix">The number of network bits on the interface.</param>
    /// <param name="expected">Whether the new lease is an eligible replacement.</param>
    [TestCase("192.168.0.191", "192.168.0.190", 24, true)]
    [TestCase("192.168.0.191", "192.168.1.190", 24, false)]
    [TestCase("192.168.0.191", "192.168.0.128", 25, true)]
    [TestCase("192.168.0.191", "192.168.0.127", 25, false)]
    [TestCase("192.168.0.191", "192.168.0.190", 0, false)]
    [TestCase("fd12:3456::1", "fd12:3456::2", 64, true)]
    [TestCase("fd12:3456::1", "fd12:3456:1::2", 64, false)]
    public void ReplacementRequiresMatchingSubnet(string saved, string current, int prefix, bool expected)
    {
        var lease = new TestLanAddress(IPAddress.Parse(current), prefix);
        Assert.That(IsReplacement(lease, IPAddress.Parse(saved)), Is.EqualTo(expected));
    }

    /// <summary>Checks the private IPv4 boundaries and IPv6 unique local range used by the HTTPS listener.</summary>
    /// <param name="literal">The address under consideration.</param>
    /// <param name="expected">Whether the address is permitted for private sync.</param>
    [TestCase("10.0.0.1", true)]
    [TestCase("172.15.255.255", false)]
    [TestCase("172.16.0.1", true)]
    [TestCase("172.31.255.254", true)]
    [TestCase("172.32.0.1", false)]
    [TestCase("192.168.0.190", true)]
    [TestCase("169.254.1.2", false)]
    [TestCase("fc00::1", true)]
    [TestCase("fd00::1", true)]
    [TestCase("fe80::1", false)]
    [TestCase("::ffff:192.168.0.190", false)]
    public void OnlyPrivateLanRangesAreAllowed(string literal, bool expected)
    {
        Assert.That(LanAddressResolver.IsPrivateAddress(IPAddress.Parse(literal)), Is.EqualTo(expected));
    }
}