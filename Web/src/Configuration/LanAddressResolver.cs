using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace MomentumGroves.Configuration;

public static class LanAddressResolver
{
    /// <summary>
    /// Prefers the assigned address. Only a single active Ethernet or Wi-Fi address on the same subnet
    /// with a matching gateway family can replace it.
    /// </summary>
    /// <param name="configured">The private address from the profile.</param>
    /// <returns>The selected address or null when discovery fails or the choice is ambiguous.</returns>
    public static IPAddress? Resolve(IPAddress configured)
    {
        try
        {
            var adapters = NetworkInterface.GetAllNetworkInterfaces();
            var active = adapters.Where(adapter => adapter.OperationalStatus == OperationalStatus.Up);
            var addresses = active.SelectMany(adapter => GetEligibleAddresses(adapter, configured));
            return SelectAddress(configured, addresses);
        }
        catch (NetworkInformationException exception)
        {
            Console.Error.WriteLine($"LAN address discovery failed (network error {exception.ErrorCode}).");
            return null;
        }
    }

    /// <summary>Gives the configured address priority even if several alternatives were found first.</summary>
    /// <param name="configured">The saved private address.</param>
    /// <param name="addresses">Eligible addresses on active interfaces.</param>
    /// <returns>The exact match, a unique replacement, or null.</returns>
    private static IPAddress? SelectAddress(IPAddress configured, IEnumerable<IPAddress> addresses)
    {
        var candidates = new HashSet<IPAddress>();
        foreach (var address in addresses)
        {
            if (address.Equals(configured))
            {
                return configured;
            }

            candidates.Add(address);
        }

        return candidates.Count == 1 ? candidates.Single() : null;
    }

    /// <summary>Allows the original address on any active adapter and restricts automatic replacements to LANs.</summary>
    /// <param name="adapter">An active network interface.</param>
    /// <param name="configured">The saved private address.</param>
    /// <returns>Usable addresses that satisfy the listener policy.</returns>
    private static IEnumerable<IPAddress> GetEligibleAddresses(NetworkInterface adapter, IPAddress configured)
    {
        var properties = adapter.GetIPProperties();
        var addresses = properties.UnicastAddresses.Where(local => IsUsable(local, configured.AddressFamily)).ToArray();
        if (addresses.Any(local => local.Address.Equals(configured)))
        {
            return [configured];
        }

        if (adapter.NetworkInterfaceType is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211) ||
            !properties.GatewayAddresses.Any(gateway => gateway.Address.AddressFamily == configured.AddressFamily))
        {
            return [];
        }

        return addresses.Where(local => IsReplacement(local, configured)).Select(local => local.Address);
    }

    /// <summary>Excludes addresses still being assigned or rejected by Windows duplicate detection.</summary>
    /// <param name="local">The interface address to check.</param>
    /// <param name="family">The configured listener family.</param>
    /// <returns>True for an assigned private address of the requested family.</returns>
    private static bool IsUsable(UnicastIPAddressInformation local, AddressFamily family)
    {
        if (local.Address.AddressFamily != family || !IsPrivateAddress(local.Address))
        {
            return false;
        }

        if (!OperatingSystem.IsWindows())
        {
            return true;
        }

        var state = local.DuplicateAddressDetectionState;
        return state is DuplicateAddressDetectionState.Preferred or DuplicateAddressDetectionState.Deprecated;
    }

    /// <summary>Limits automatic Windows replacements to dynamically assigned addresses on the saved subnet.</summary>
    /// <param name="local">An eligible private address.</param>
    /// <param name="configured">The saved address.</param>
    /// <returns>True when the candidate can replace an unavailable address.</returns>
    private static bool IsReplacement(UnicastIPAddressInformation local, IPAddress configured)
    {
        if (OperatingSystem.IsWindows() && local.PrefixOrigin is not (PrefixOrigin.Dhcp or PrefixOrigin.RouterAdvertisement))
        {
            return false;
        }

        return SharesSubnet(local, configured);
    }

    /// <summary>
    /// Compares the network bits using the adapter's current prefix, including partial bytes.
    /// </summary>
    /// <param name="local">The candidate interface address.</param>
    /// <param name="configured">The saved address of the same family.</param>
    /// <returns>True when both addresses share a nonempty network prefix.</returns>
    private static bool SharesSubnet(UnicastIPAddressInformation local, IPAddress configured)
    {
        var prefix = local.PrefixLength;
        var current = local.Address.GetAddressBytes();
        var saved = configured.GetAddressBytes();
        var wholeBytes = prefix / 8;
        if (prefix == 0 || !current.AsSpan(0, wholeBytes).SequenceEqual(saved.AsSpan(0, wholeBytes)))
        {
            return false;
        }

        var remainingBits = prefix % 8;
        if (remainingBits == 0)
        {
            return true;
        }

        var hostBits = 8 - remainingBits;
        return (current[wholeBytes] >> hostBits) == (saved[wholeBytes] >> hostBits);
    }

    /// <summary>Excludes wildcard, loopback and public addresses from synchronization.</summary>
    /// <param name="address">The literal listener address.</param>
    /// <returns>True for private IPv4 or unique local IPv6 addresses.</returns>
    public static bool IsPrivateAddress(IPAddress address)
    {
        return address.IsIPv6UniqueLocal ||
               address.GetAddressBytes() is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _];
    }
}
