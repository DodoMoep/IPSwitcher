using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using IPSwitcher.Core.Diagnostics;

namespace IPSwitcher.Core.Scanning;

/// <param name="Type">For example "_ipp._tcp".</param>
/// <param name="Name">Chosen by the device or its owner, for example "Printer 2nd floor".</param>
public sealed record AnnouncedService(string Type, string Name, int? Port);

/// <param name="HostName">For example "printer.local".</param>
public sealed record AnnouncedDevice(string? HostName, IReadOnlyList<AnnouncedService> Services);

/// <summary>Finds names and services with multicast DNS (RFC 6762) and DNS-SD (RFC 6763).</summary>
public sealed partial class MulticastDns(ILocalDiscovery discovery)
{
    private const string AllServices = "_services._dns-sd._udp.local";
    private const string LocalSuffix = ".local";
    private const int MaxDevices = 1024;
    private const int MaxTypes = 64;
    private const int MaxServicesPerDevice = 50;

    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(2);

    /// <param name="devices">Addresses to ask for their names.</param>
    /// <returns>What is known about each address, also about others than the given ones.</returns>
    public async Task<IReadOnlyDictionary<string, AnnouncedDevice>> BrowseAsync(
        IPAddress source, IEnumerable<string> devices, CancellationToken cancellationToken)
    {
        var reverse = devices.Take(MaxDevices).ToDictionary(d => DnsMessage.GetReverseName(IPAddress.Parse(d)), StringComparer.OrdinalIgnoreCase);
        var first = await discovery.AskMulticastAsync(source, [AllServices, .. reverse.Keys], _wait, cancellationToken).ConfigureAwait(false);
        string[] types =
        [
            .. Pointers(first)
                .Where(r => r.Name.Equals(AllServices, StringComparison.OrdinalIgnoreCase) && TypePattern().IsMatch(r.Data))
                .Select(r => r.Data)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxTypes),
        ];
        var second = types.Length == 0 ? [] : await discovery.AskMulticastAsync(source, types, _wait, cancellationToken).ConfigureAwait(false);
        return Evaluate([.. first, .. second], reverse);
    }

    private static IEnumerable<DnsRecord> Pointers(IEnumerable<MulticastAnswer> answers) =>
        answers.SelectMany(a => a.Records).Where(r => r.Type == nameof(DnsRecordType.PTR));

    private static Dictionary<string, AnnouncedDevice> Evaluate(IReadOnlyList<MulticastAnswer> answers, Dictionary<string, string> reverse)
    {
        var records = answers.SelectMany(a => a.Records).ToList();
        var addresses = records.Where(r => r.Type == nameof(DnsRecordType.A)).ToLookup(r => r.Name, r => r.Data, StringComparer.OrdinalIgnoreCase);
        var locations = records.Where(r => r.Type == nameof(DnsRecordType.SRV)).ToLookup(r => r.Name, r => r.Data.Split(' ', 4), StringComparer.OrdinalIgnoreCase);

        var names = new Dictionary<string, string>();
        foreach (var record in Pointers(answers).Where(r => IsLocal(r.Data)))
        {
            if (reverse.TryGetValue(record.Name, out var address))
            {
                names.TryAdd(address, record.Data);
            }
        }

        foreach (var name in addresses.Where(a => IsLocal(a.Key)))
        {
            foreach (var address in name)
            {
                names.TryAdd(address, name.Key);
            }
        }

        var services = new Dictionary<string, HashSet<AnnouncedService>>();
        foreach (var answer in answers)
        {
            foreach (var record in Pointers([answer]).Where(IsInstance))
            {
                var location = locations[record.Data].FirstOrDefault(l => l.Length == 4);
                var service = new AnnouncedService(
                    record.Name[..^LocalSuffix.Length],
                    record.Data[..^(record.Name.Length + 1)],
                    location is null ? null : int.Parse(location[2], CultureInfo.InvariantCulture));

                // Some routers pass on answers from other networks, so the sender is only the second choice.
                var owners = location is null ? [] : addresses[location[3]].Distinct().ToList();
                foreach (var owner in owners.Count > 0 ? owners : [answer.Sender.ToString()])
                {
                    if (!services.TryGetValue(owner, out var known))
                    {
                        services[owner] = known = [];
                    }

                    if (known.Count < MaxServicesPerDevice)
                    {
                        known.Add(service);
                    }
                }
            }
        }

        return names.Keys.Union(services.Keys).ToDictionary(
            a => a,
            a => new AnnouncedDevice(
                names.GetValueOrDefault(a),
                [.. (services.GetValueOrDefault(a) ?? []).OrderBy(s => s.Type, StringComparer.Ordinal).ThenBy(s => s.Name, StringComparer.Ordinal)]));
    }

    private static bool IsInstance(DnsRecord record) =>
        TypePattern().IsMatch(record.Name) && record.Data.EndsWith($".{record.Name}", StringComparison.OrdinalIgnoreCase);

    private static bool IsLocal(string name) => name.EndsWith(LocalSuffix, StringComparison.OrdinalIgnoreCase) && name.Length > LocalSuffix.Length;

    [GeneratedRegex(@"^_[a-z0-9-]{1,62}\._(tcp|udp)\.local\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TypePattern();
}
