using System.Net;
using System.Net.NetworkInformation;

namespace MomentumGroves.Tests.Configuration;

/// <summary>Provides synthetic DHCP address metadata without inspecting the test machine's adapters.</summary>
public class TestLanAddress : UnicastIPAddressInformation
{
    /// <summary>Creates a lease with a specific network prefix.</summary>
    /// <param name="address">The assigned private address.</param>
    /// <param name="prefixLength">The network prefix in bits.</param>
    public TestLanAddress(IPAddress address, int prefixLength)
    {
        Address = address;
        PrefixLength = prefixLength;
    }

    public override IPAddress Address { get; }
    public override int PrefixLength { get; }
    public override PrefixOrigin PrefixOrigin { get; } = PrefixOrigin.Dhcp;
    public override SuffixOrigin SuffixOrigin { get; } = SuffixOrigin.OriginDhcp;

    public override DuplicateAddressDetectionState DuplicateAddressDetectionState { get; } =
        DuplicateAddressDetectionState.Preferred;

    public override IPAddress IPv4Mask { get; } = IPAddress.None;
    public override long AddressPreferredLifetime { get; }
    public override long AddressValidLifetime { get; }
    public override long DhcpLeaseLifetime { get; }
    public override bool IsDnsEligible { get; }
    public override bool IsTransient { get; }
}