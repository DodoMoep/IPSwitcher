namespace IPSwitcher.Core.Models;

/// <summary>
/// Identifies a network interface across reboots and renames. Name and description are for display only.
/// </summary>
public sealed record InterfaceIdentity(Guid InterfaceGuid, string? PermanentMacAddress, string Name, string Description)
{
    /// <summary>
    /// Finds the adapter by GUID. A USB adapter on another port may get a new GUID; then a unique MAC address decides.
    /// </summary>
    public NetworkAdapterInfo? FindIn(IReadOnlyCollection<NetworkAdapterInfo> adapters)
    {
        var byGuid = adapters.FirstOrDefault(a => a.Id == InterfaceGuid);
        if (byGuid is not null || string.IsNullOrEmpty(PermanentMacAddress))
        {
            return byGuid;
        }

        var byMac = adapters
            .Where(a => string.Equals(a.Identity.PermanentMacAddress, PermanentMacAddress, StringComparison.OrdinalIgnoreCase))
            .Take(2)
            .ToList();
        return byMac.Count == 1 ? byMac[0] : null;
    }
}
