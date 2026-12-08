namespace IPSwitcher.Core.Scanning;

/// <summary>What usually listens on a port. Nobody is asked, so this is only a hint.</summary>
public static class KnownPorts
{
    private static readonly Dictionary<int, string> _services = new()
    {
        [21] = "FTP",
        [22] = "SSH",
        [23] = "Telnet",
        [25] = "SMTP",
        [53] = "DNS",
        [80] = "HTTP",
        [110] = "POP3",
        [135] = "RPC",
        [139] = "NetBIOS",
        [143] = "IMAP",
        [389] = "LDAP",
        [443] = "HTTPS",
        [445] = "SMB",
        [554] = "RTSP",
        [587] = "SMTP",
        [631] = "IPP",
        [636] = "LDAPS",
        [830] = "NETCONF",
        [993] = "IMAPS",
        [995] = "POP3S",
        [1433] = "SQL Server",
        [1883] = "MQTT",
        [3306] = "MySQL",
        [3389] = "RDP",
        [5060] = "SIP",
        [5061] = "SIPS",
        [5432] = "PostgreSQL",
        [5900] = "VNC",
        [5985] = "WinRM",
        [5986] = "WinRM",
        [6379] = "Redis",
        [8080] = "HTTP",
        [8443] = "HTTPS",
        [9100] = "JetDirect",
    };

    public static string? GetService(int port) => _services.GetValueOrDefault(port);
}
