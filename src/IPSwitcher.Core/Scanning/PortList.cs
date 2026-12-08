using System.Globalization;

namespace IPSwitcher.Core.Scanning;

/// <summary>TCP ports as entered by the user, for example "22, 80, 8000-8100".</summary>
public static class PortList
{
    public const int MaxPort = 65_535;

    private static readonly char[] _separators = [',', ';', ' ', '\t', '\r', '\n'];

    /// <param name="ports">Sorted and without duplicates.</param>
    /// <param name="invalidPart">The part that was not understood; empty if there was no input at all.</param>
    public static bool TryParse(string? text, out IReadOnlyList<int> ports, out string invalidPart)
    {
        ports = [];
        invalidPart = string.Empty;
        var isContained = new bool[MaxPort + 1];
        foreach (var part in JoinRanges(text ?? string.Empty).Split(_separators, StringSplitOptions.RemoveEmptyEntries))
        {
            var ends = part.Split('-');
            if (ends.Length > 2 || !TryParsePort(ends[0], out var first) || !TryParsePort(ends[^1], out var last) || last < first)
            {
                invalidPart = part;
                return false;
            }

            Array.Fill(isContained, true, first, last - first + 1);
        }

        ports = [.. Enumerable.Range(1, MaxPort).Where(p => isContained[p])];
        return ports.Count > 0;
    }

    public static bool TryParsePort(string? text, out int port) =>
        int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1 and <= MaxPort;

    /// <summary>The shortest form, with ranges for three or more consecutive ports.</summary>
    /// <param name="ports">Sorted and without duplicates.</param>
    public static string Format(IReadOnlyList<int> ports)
    {
        var parts = new List<string>();
        for (var start = 0; start < ports.Count;)
        {
            var end = start;
            while (end + 1 < ports.Count && ports[end + 1] == ports[end] + 1)
            {
                end++;
            }

            if (end - start >= 2)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{ports[start]}-{ports[end]}"));
                start = end + 1;
            }
            else
            {
                parts.Add(ports[start].ToString(CultureInfo.InvariantCulture));
                start++;
            }
        }

        return string.Join(", ", parts);
    }

    /// <summary>Spaces separate ports, but not the two ends of a range.</summary>
    private static string JoinRanges(string text) => string.Join('-', text.Split('-').Select(p => p.Trim(' ', '\t')));
}
