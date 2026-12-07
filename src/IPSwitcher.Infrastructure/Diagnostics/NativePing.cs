using System.Net;
using System.Runtime.InteropServices;
using IPSwitcher.Core.Diagnostics;

namespace IPSwitcher.Infrastructure.Diagnostics;

/// <summary>IPv4 ping from a particular local address through iphlpapi.</summary>
internal static partial class NativePing
{
    private const uint StatusSuccess = 0;
    private const uint StatusNetworkUnreachable = 11002;
    private const uint StatusPortUnreachable = 11005;
    private const uint StatusTimedOut = 11010;
    private const uint StatusHopLimitReached = 11013;

    public static PingOutcome Send(IPAddress source, IPAddress target, int hopLimit, TimeSpan timeout, byte[] payload)
    {
        var handle = IcmpCreateFile();
        if (handle == -1)
        {
            return new(PingStatus.Failed);
        }

        // Room for one reply, the payload and an ICMP error message, as the documentation asks for.
        var size = Marshal.SizeOf<EchoReply>() + payload.Length + 8 + 16;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            var options = new IpOptions { TimeToLive = (byte)hopLimit };
            var count = IcmpSendEcho2Ex(
                handle, 0, 0, 0, ToUInt32(source), ToUInt32(target), payload, (ushort)payload.Length, in options, buffer, (uint)size, (uint)timeout.TotalMilliseconds);
            if (count == 0)
            {
                return ToOutcome((uint)Marshal.GetLastPInvokeError(), null, null);
            }

            var reply = Marshal.PtrToStructure<EchoReply>(buffer);
            return ToOutcome(reply.Status, new IPAddress(reply.Address), reply.RoundTripTime);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
            IcmpCloseHandle(handle);
        }
    }

    private static PingOutcome ToOutcome(uint status, IPAddress? address, long? time) => status switch
    {
        StatusSuccess => new(PingStatus.Success, address, time),
        StatusTimedOut => new(PingStatus.TimedOut),
        StatusHopLimitReached => new(PingStatus.HopLimitReached, address, time),
        >= StatusNetworkUnreachable and <= StatusPortUnreachable => new(PingStatus.Unreachable, address, time),
        _ => new(PingStatus.Failed),
    };

    private static uint ToUInt32(IPAddress address) => BitConverter.ToUInt32(address.GetAddressBytes());

    [LibraryImport("iphlpapi.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint IcmpCreateFile();

    [LibraryImport("iphlpapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int IcmpCloseHandle(nint handle);

    [LibraryImport("iphlpapi.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint IcmpSendEcho2Ex(
        nint handle, nint asyncEvent, nint asyncRoutine, nint asyncContext, uint source, uint target,
        [In] byte[] payload, ushort payloadLength, in IpOptions options, nint reply, uint replySize, uint timeout);

    /// <summary>IP_OPTION_INFORMATION from ipexport.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct IpOptions
    {
        public byte TimeToLive;
        public byte TypeOfService;
        public byte Flags;
        public byte OptionsSize;
        public nint OptionsData;
    }

    /// <summary>ICMP_ECHO_REPLY from ipexport.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct EchoReply
    {
        public uint Address;
        public uint Status;
        public uint RoundTripTime;
        public ushort DataSize;
        public ushort Reserved;
        public nint Data;
        public IpOptions Options;
    }
}
