using System.Net;

namespace IPSwitcher.Core.Diagnostics;

/// <summary>Record types offered for lookups. The values are those of the DNS protocol.</summary>
public enum DnsRecordType
{
    A = 1,
    AAAA = 28,
    CNAME = 5,
    MX = 15,
    NS = 2,
    PTR = 12,
    SOA = 6,
    SRV = 33,
    TXT = 16,
    CAA = 257,
}

/// <param name="Type">Name of the type, or "TYPE" and its number if it is not known.</param>
public sealed record DnsRecord(string Name, string Type, TimeSpan TimeToLive, string Data);

public enum DnsResponseCode
{
    NoError = 0,
    FormatError = 1,
    ServerFailure = 2,
    NameDoesNotExist = 3,
    NotImplemented = 4,
    Refused = 5,
    Other = 15,
}

public sealed record DnsResponse(DnsResponseCode Code, bool IsTruncated, IReadOnlyList<DnsRecord> Answers);

public interface IDnsClient
{
    /// <param name="source">Local address to send from, or null to let Windows choose. Must have the family of the server.</param>
    /// <exception cref="TimeoutException">The server did not answer.</exception>
    /// <exception cref="IOException">The server could not be reached or sent an invalid answer.</exception>
    Task<DnsResponse> QueryAsync(
        IPEndPoint server, string name, DnsRecordType type, TimeSpan timeout, IPAddress? source, CancellationToken cancellationToken);

    /// <summary>Empties the cache of the Windows DNS client.</summary>
    Task FlushCacheAsync();
}
