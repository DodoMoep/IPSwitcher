using System.Globalization;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.RegularExpressions;
using IPSwitcher.Core.Configuration;
using IPSwitcher.Infrastructure.Network;
using IPSwitcher.Infrastructure.Privileged;
using Microsoft.Extensions.Logging.Abstractions;

namespace IPSwitcher.ElevatedHelper;

/// <summary>
/// Executes exactly one network operation for the app that started it, then exits.
/// It writes no files, starts no processes and accepts nothing but the messages in IPSwitcher.Core.Ipc.
/// </summary>
internal static partial class Program
{
    private const int ExitSuccess = 0;
    private const int ExitInvalidArguments = 1;
    private const int ExitUntrustedPeer = 2;
    private const int ExitFailed = 3;

    private static readonly TimeSpan _connectTimeout = TimeSpan.FromSeconds(10);

    private static async Task<int> Main(string[] args)
    {
        if (args.Length != 2
            || !PipeNamePattern().IsMatch(args[0])
            || !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out var appProcessId))
        {
            return ExitInvalidArguments;
        }

        try
        {
            // "Identification" keeps the less privileged server from impersonating this process.
            await using var pipe = new NamedPipeClientStream(
                ".", args[0], PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            await pipe.ConnectAsync(_connectTimeout, CancellationToken.None).ConfigureAwait(false);
            if (!PeerVerification.IsTrustedApp(PipePeer.GetServerProcessId(pipe), appProcessId))
            {
                return ExitUntrustedPeer;
            }

            var reader = new WindowsNetworkReader(NullLogger<WindowsNetworkReader>.Instance, TimeProvider.System);
            var writer = new WindowsNetworkWriter();
            var session = new HelperSession(reader, writer, new ConfigurationExecutor(reader, writer));
            await session.RunAsync(pipe).ConfigureAwait(false);
            return ExitSuccess;
        }
        catch (Exception)
        {
            // Without a connection there is nobody to report to; the app notices the closed pipe.
            return ExitFailed;
        }
    }

    [GeneratedRegex(@"\AIPSwitcher-[0-9a-f]{32}\z")]
    private static partial Regex PipeNamePattern();
}
