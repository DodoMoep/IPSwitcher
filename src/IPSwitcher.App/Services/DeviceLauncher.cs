using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;

namespace IPSwitcher.App.Services;

public enum RemoteService
{
    Http,
    Https,
    Ssh,
    Rdp,
    Smb,
}

/// <summary>Opens a device in another program. Runs only on request of the user.</summary>
public interface IDeviceLauncher
{
    /// <summary>Can take a while, because Windows may try to reach the device first.</summary>
    /// <param name="port">Null means the usual port. Only used for web pages.</param>
    /// <param name="user">Only used for SSH; empty means the name of the Windows user.</param>
    /// <exception cref="FileNotFoundException">The program is not installed.</exception>
    /// <exception cref="System.ComponentModel.Win32Exception">Windows could not start the program or reach the device.</exception>
    void Open(RemoteService service, IPAddress address, int? port = null, string user = "");
}

/// <remarks>
/// Everything that is passed on consists of an IP address, a number and a checked user name. Names that devices report
/// are never used.
/// </remarks>
public sealed partial class DeviceLauncher : IDeviceLauncher
{
    /// <summary>Allows DOMAIN\user and user@domain, but nothing that could be an option or has a meaning for the shell.</summary>
    public static bool IsValidUser(string user) => user.Length == 0 || UserPattern().IsMatch(user);

    public void Open(RemoteService service, IPAddress address, int? port = null, string user = "")
    {
        using var process = Process.Start(CreateStartInfo(service, address, port, user));
    }

    internal static ProcessStartInfo CreateStartInfo(RemoteService service, IPAddress address, int? port, string user)
    {
        if (port is < 1 or > 65_535)
        {
            throw new ArgumentOutOfRangeException(nameof(port));
        }

        if (!IsValidUser(user))
        {
            throw new ArgumentException("The user name is not valid.", nameof(user));
        }

        var system = Environment.SystemDirectory;
        return service switch
        {
            RemoteService.Http => new(GetUrl("http", address, port)) { UseShellExecute = true },
            RemoteService.Https => new(GetUrl("https", address, port)) { UseShellExecute = true },
            RemoteService.Rdp => new(Path.Combine(system, "mstsc.exe"), $"/v:{address}"),

            // Started directly, Explorer would show the documents folder if the device cannot be reached.
            RemoteService.Smb => new($@"\\{address}") { UseShellExecute = true },
            _ => CreateSsh(system, address, user),
        };
    }

    private static string GetUrl(string scheme, IPAddress address, int? port) =>
        port is { } number ? string.Create(CultureInfo.InvariantCulture, $"{scheme}://{address}:{number}/") : $"{scheme}://{address}/";

    /// <summary>The command prompt keeps the window open, otherwise nobody could read why a connection failed.</summary>
    private static ProcessStartInfo CreateSsh(string system, IPAddress address, string user)
    {
        var program = Path.Combine(system, "OpenSSH", "ssh.exe");
        if (!File.Exists(program))
        {
            throw new FileNotFoundException("The OpenSSH client of Windows is not installed.", program);
        }

        var login = user.Length == 0 ? string.Empty : $"-l {user} ";
        return new(Path.Combine(system, "cmd.exe"), $"/k {program} {login}{address}");
    }

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9._@\\-]{0,127}\z", RegexOptions.CultureInvariant)]
    private static partial Regex UserPattern();
}
