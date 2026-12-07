namespace IPSwitcher.Core.Diagnostics;

/// <summary>Running totals of a series of pings.</summary>
public sealed record PingStatistics
{
    public int Sent { get; private init; }

    public int Received { get; private init; }

    public long? Minimum { get; private init; }

    public long? Maximum { get; private init; }

    private long Sum { get; init; }

    public double? Average => Received == 0 ? null : (double)Sum / Received;

    public double LossPercent => Sent == 0 ? 0 : 100.0 * (Sent - Received) / Sent;

    public PingStatistics Add(PingOutcome outcome)
    {
        if (outcome is not { Status: PingStatus.Success, Milliseconds: { } time })
        {
            return this with { Sent = Sent + 1 };
        }

        return this with
        {
            Sent = Sent + 1,
            Received = Received + 1,
            Minimum = Math.Min(Minimum ?? time, time),
            Maximum = Math.Max(Maximum ?? time, time),
            Sum = Sum + time,
        };
    }
}
