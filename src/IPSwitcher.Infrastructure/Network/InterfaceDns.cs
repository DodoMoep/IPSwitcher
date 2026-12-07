using System.ComponentModel;
using System.Runtime.InteropServices;
using IPSwitcher.Core.Models;
using IPSwitcher.Core.Net;

namespace IPSwitcher.Infrastructure.Network;

/// <summary>
/// DNS settings per interface through iphlpapi. Unlike the CIM classes it tells static servers from those
/// assigned by DHCP, and it sets IPv4 and IPv6 independently.
/// </summary>
internal static partial class InterfaceDns
{
    private const ulong FlagIpv6 = 0x1;
    private const ulong FlagNameServer = 0x2;
    private const ulong FlagRegistrationEnabled = 0x8;
    private const ulong FlagDomain = 0x20;

    private static readonly char[] _separators = [',', ';', ' ', '\t'];

    public static DnsState Read(Guid interfaceGuid)
    {
        var (ipv4Servers, suffix, register) = Read(interfaceGuid, 0);
        var (ipv6Servers, _, _) = Read(interfaceGuid, FlagIpv6);
        return new DnsState
        {
            StaticIpv4Servers = ipv4Servers,
            StaticIpv6Servers = ipv6Servers,
            Suffix = suffix,
            RegisterAddresses = register,
        };
    }

    /// <param name="servers">Comma-separated; empty returns to automatic servers.</param>
    public static void SetServers(Guid interfaceGuid, bool ipv6, string servers) =>
        Write(interfaceGuid, FlagNameServer | (ipv6 ? FlagIpv6 : 0), nameServer: servers);

    public static void SetSuffix(Guid interfaceGuid, string suffix) =>
        Write(interfaceGuid, FlagDomain, domain: suffix);

    public static void SetRegistration(Guid interfaceGuid, bool enabled) =>
        Write(interfaceGuid, FlagRegistrationEnabled, register: enabled);

    /// <summary>Splits the server list as stored by Windows and brings the addresses into canonical form.</summary>
    internal static IReadOnlyList<string> ParseServers(string? text) =>
        [.. (text ?? string.Empty)
            .Split(_separators, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => AnyIpAddress.TryNormalize(s, out var normalized, out _) ? normalized : null)
            .OfType<string>()
            .Distinct()];

    private static (IReadOnlyList<string> Servers, string Suffix, bool Register) Read(Guid interfaceGuid, ulong family)
    {
        var settings = new DnsInterfaceSettings { Version = 1, Flags = family };
        ThrowOnError(GetInterfaceDnsSettings(interfaceGuid, ref settings));
        try
        {
            return (
                ParseServers(Marshal.PtrToStringUni(settings.NameServer)),
                Marshal.PtrToStringUni(settings.Domain) ?? string.Empty,
                settings.RegistrationEnabled != 0);
        }
        finally
        {
            FreeInterfaceDnsSettings(ref settings);
        }
    }

    private static void Write(Guid interfaceGuid, ulong flags, string? nameServer = null, string? domain = null, bool register = false)
    {
        var settings = new DnsInterfaceSettings { Version = 1, Flags = flags, RegistrationEnabled = register ? 1u : 0u };
        try
        {
            settings.NameServer = Marshal.StringToHGlobalUni(nameServer);
            settings.Domain = Marshal.StringToHGlobalUni(domain);
            ThrowOnError(SetInterfaceDnsSettings(interfaceGuid, in settings));
        }
        finally
        {
            Marshal.FreeHGlobal(settings.NameServer);
            Marshal.FreeHGlobal(settings.Domain);
        }
    }

    private static void ThrowOnError(uint error)
    {
        if (error != 0)
        {
            throw new Win32Exception((int)error);
        }
    }

    [LibraryImport("iphlpapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetInterfaceDnsSettings(Guid interfaceGuid, ref DnsInterfaceSettings settings);

    [LibraryImport("iphlpapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint SetInterfaceDnsSettings(Guid interfaceGuid, in DnsInterfaceSettings settings);

    [LibraryImport("iphlpapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void FreeInterfaceDnsSettings(ref DnsInterfaceSettings settings);

    /// <summary>DNS_INTERFACE_SETTINGS from netioapi.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct DnsInterfaceSettings
    {
        public uint Version;
        public ulong Flags;
        public nint Domain;
        public nint NameServer;
        public nint SearchList;
        public uint RegistrationEnabled;
        public uint RegisterAdapterName;
        public uint EnableLlmnr;
        public uint QueryAdapterName;
        public nint ProfileNameServer;
    }
}
