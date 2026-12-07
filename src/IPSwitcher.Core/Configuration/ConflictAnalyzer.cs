using IPSwitcher.Core.Abstractions;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Net;

namespace IPSwitcher.Core.Configuration;

public enum ConflictCode
{
    MultipleDefaultGateways,
    AddressUsedByOtherInterface,
    OverlappingSubnet,
    RemoteSession,
}

/// <param name="InterfaceName">The other interface involved, if any.</param>
public sealed record ConflictWarning(ConflictCode Code, string? InterfaceName = null, string? Value = null);

/// <summary>Finds likely problems before a change. Warnings inform the user and never block.</summary>
public sealed class ConflictAnalyzer(IRemoteSessionDetector remoteSessions)
{
    public IReadOnlyList<ConflictWarning> Analyze(
        NetworkAdapterInfo adapter,
        InterfaceTarget target,
        IReadOnlyList<NetworkAdapterInfo> allAdapters)
    {
        var warnings = new List<ConflictWarning>();
        if (remoteSessions.MayCarryRemoteSession(adapter))
        {
            warnings.Add(new(ConflictCode.RemoteSession));
        }

        IReadOnlyList<AddressEntry> addresses = target.Ipv4Mode == Ipv4Mode.Static
            ? target.Addresses
            : [.. target.AddedAddresses.Where(a => !a.IsIpv6)];
        if (addresses.Count == 0)
        {
            return warnings;
        }

        foreach (var other in allAdapters.Where(a => a.Id != adapter.Id && a.IsConnected))
        {
            if (target.Gateways.Count > 0 && other.Ipv4Gateways.Count > 0)
            {
                warnings.Add(new(ConflictCode.MultipleDefaultGateways, other.Name, other.Ipv4Gateways[0]));
            }

            warnings.AddRange(addresses.Select(a => FindAddressConflict(a, other)).OfType<ConflictWarning>());
        }

        return warnings;
    }

    private static ConflictWarning? FindAddressConflict(AddressEntry wanted, NetworkAdapterInfo other)
    {
        if (!Ipv4.TryParse(wanted.Address, out var address))
        {
            return null;
        }

        ConflictWarning? result = null;
        foreach (var existing in other.Ipv4Addresses)
        {
            if (!Ipv4.TryParse(existing.Address, out var otherAddress))
            {
                continue;
            }

            if (address == otherAddress)
            {
                return new(ConflictCode.AddressUsedByOtherInterface, other.Name, wanted.Address);
            }

            if (Ipv4.Overlaps(address, wanted.PrefixLength, otherAddress, existing.PrefixLength))
            {
                result ??= new(ConflictCode.OverlappingSubnet, other.Name, $"{existing.Address}/{existing.PrefixLength}");
            }
        }

        return result;
    }
}
