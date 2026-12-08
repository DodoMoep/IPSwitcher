using System.Net;
using System.Runtime.InteropServices;

namespace IPSwitcher.Infrastructure.Diagnostics;

/// <summary>Asks for the MAC address of a device in the same subnet. Needs no administrator rights.</summary>
internal static partial class NativeArp
{
    private const int MacLength = 6;

    /// <returns>Null if nobody answered, which takes about three seconds.</returns>
    public static string? Send(IPAddress target, IPAddress source)
    {
        var mac = new byte[8];
        var length = (uint)mac.Length;
        var error = SendARP(BitConverter.ToUInt32(target.GetAddressBytes()), BitConverter.ToUInt32(source.GetAddressBytes()), mac, ref length);
        return error == 0 && length == MacLength ? BitConverter.ToString(mac, 0, MacLength) : null;
    }

    [LibraryImport("iphlpapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint SendARP(uint target, uint source, [Out] byte[] mac, ref uint length);
}
