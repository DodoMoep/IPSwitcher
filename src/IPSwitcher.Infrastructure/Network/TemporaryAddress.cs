using System.Buffers.Binary;
using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Net;

namespace IPSwitcher.Infrastructure.Network;

/// <summary>
/// Adds an IPv4 address next to an active DHCP lease. DHCP stays on, but the address is gone after a restart of the
/// adapter or of Windows. It can be removed like any other address.
/// </summary>
internal static partial class TemporaryAddress
{
    public static void Add(uint interfaceIndex, AddressEntry entry)
    {
        if (!Ipv4.TryParse(entry.Address, out var address))
        {
            throw new ArgumentException("Not an IPv4 address.", nameof(entry));
        }

        var error = AddIPAddress(ToNetworkOrder(address), ToNetworkOrder(Ipv4.MaskFromPrefix(entry.PrefixLength)), interfaceIndex, out _, out _);
        if (error != 0)
        {
            throw new Win32Exception((int)error);
        }
    }

    private static uint ToNetworkOrder(uint value) =>
        BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(value) : value;

    [LibraryImport("iphlpapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint AddIPAddress(uint address, uint mask, uint interfaceIndex, out uint context, out uint instance);
}
