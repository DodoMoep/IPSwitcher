using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace IPSwitcher.Core.Diagnostics;

/// <summary>
/// Encodes questions and decodes answers of the DNS protocol (RFC 1035). Windows has no managed or CIM interface
/// for asking a particular server for a particular type that returns structured data.
/// </summary>
public static class DnsMessage
{
    private const int HeaderLength = 12;
    private const ushort ClassInternet = 1;
    private const ushort FlagRecursionDesired = 0x0100;
    private const ushort FlagResponse = 0x8000;
    private const ushort FlagTruncated = 0x0200;

    private static readonly IdnMapping _idn = new();

    /// <summary>The name to ask for in a reverse lookup, for example "1.1.168.192.in-addr.arpa".</summary>
    public static string GetReverseName(IPAddress address)
    {
        var bytes = address.GetAddressBytes().Reverse();
        return address.AddressFamily == AddressFamily.InterNetwork
            ? string.Join('.', bytes) + ".in-addr.arpa"
            : string.Join('.', bytes.SelectMany(b => new[] { b & 15, b >> 4 }).Select(n => n.ToString("x", CultureInfo.InvariantCulture))) + ".ip6.arpa";
    }

    /// <exception cref="FormatException">The name is not valid.</exception>
    public static byte[] EncodeQuestion(ushort id, string name, DnsRecordType type, bool isMulticast = false)
    {
        var buffer = new List<byte>(64);
        AddUInt16(buffer, id);
        AddUInt16(buffer, isMulticast ? (ushort)0 : FlagRecursionDesired);
        AddUInt16(buffer, 1);
        AddUInt16(buffer, 0);
        AddUInt16(buffer, 0);
        AddUInt16(buffer, 0);
        name = name.Trim();
        var labels = name == "." ? [] : ToAscii(name.EndsWith('.') ? name[..^1] : name).Split('.');
        foreach (var label in labels)
        {
            if (label.Length is 0 or > 63)
            {
                throw new FormatException("The name is not valid.");
            }

            buffer.Add((byte)label.Length);
            buffer.AddRange(Encoding.ASCII.GetBytes(label));
        }

        buffer.Add(0);
        if (buffer.Count - HeaderLength > 255)
        {
            throw new FormatException("The name is too long.");
        }

        AddUInt16(buffer, (ushort)type);
        AddUInt16(buffer, ClassInternet);
        return [.. buffer];
    }

    /// <exception cref="InvalidDataException">The message is malformed or does not belong to the question.</exception>
    public static DnsResponse Decode(ReadOnlySpan<byte> message, ushort expectedId)
    {
        try
        {
            return DecodeUnchecked(message, expectedId);
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            throw new InvalidDataException("The answer is incomplete.", exception);
        }
    }

    /// <summary>
    /// Reads an answer to a multicast question. Any device may answer, and the useful details are often in the
    /// additional records.
    /// </summary>
    /// <exception cref="InvalidDataException">The message is malformed or not an answer.</exception>
    public static IReadOnlyList<DnsRecord> DecodeMulticast(ReadOnlySpan<byte> message)
    {
        try
        {
            return (ReadUInt16(message, 2) & FlagResponse) != 0
                ? ReadRecords(message, ReadUInt16(message, 6) + ReadUInt16(message, 8) + ReadUInt16(message, 10))
                : throw new InvalidDataException("The message is not an answer.");
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            throw new InvalidDataException("The answer is incomplete.", exception);
        }
    }

    private static DnsResponse DecodeUnchecked(ReadOnlySpan<byte> message, ushort expectedId)
    {
        var flags = ReadUInt16(message, 2);
        if (ReadUInt16(message, 0) != expectedId || (flags & FlagResponse) == 0)
        {
            throw new InvalidDataException("The answer does not belong to the question.");
        }

        var records = ReadRecords(message, ReadUInt16(message, 6));
        var code = flags & 15;
        return new DnsResponse(
            code <= (int)DnsResponseCode.Refused ? (DnsResponseCode)code : DnsResponseCode.Other, (flags & FlagTruncated) != 0, records);
    }

    private static List<DnsRecord> ReadRecords(ReadOnlySpan<byte> message, int count)
    {
        int questions = ReadUInt16(message, 4);
        var position = HeaderLength;
        for (var i = 0; i < questions; i++)
        {
            ReadName(message, ref position);
            position += 4;
        }

        var truncated = (ReadUInt16(message, 2) & FlagTruncated) != 0;
        var records = new List<DnsRecord>();
        for (var i = 0; i < count && !(truncated && position >= message.Length); i++)
        {
            var name = ReadName(message, ref position);
            var type = ReadUInt16(message, position);
            var ttl = BinaryPrimitives.ReadUInt32BigEndian(message[(position + 4)..]);
            int length = ReadUInt16(message, position + 8);
            position += 10;
            if (position + length > message.Length)
            {
                throw new InvalidDataException("The answer is incomplete.");
            }

            records.Add(new DnsRecord(name, GetTypeName(type), TimeSpan.FromSeconds(ttl), ReadData(message, position, length, type)));
            position += length;
        }

        return records;
    }

    private static string GetTypeName(ushort type) =>
        Enum.IsDefined((DnsRecordType)type) ? ((DnsRecordType)type).ToString() : string.Create(CultureInfo.InvariantCulture, $"TYPE{type}");

    private static string ReadData(ReadOnlySpan<byte> message, int position, int length, ushort type)
    {
        // Names inside the data may refer to earlier parts of the message, so the whole message is needed.
        var data = message.Slice(position, length);
        switch ((DnsRecordType)type)
        {
            case DnsRecordType.A when length == 4:
            case DnsRecordType.AAAA when length == 16:
                return new IPAddress(data).ToString();
            case DnsRecordType.CNAME or DnsRecordType.NS or DnsRecordType.PTR:
                return ReadName(message, ref position);
            case DnsRecordType.MX:
                var preference = ReadUInt16(message, position);
                position += 2;
                return string.Create(CultureInfo.InvariantCulture, $"{preference} {ReadName(message, ref position)}");
            case DnsRecordType.SRV:
                var (priority, weight, port) = (ReadUInt16(message, position), ReadUInt16(message, position + 2), ReadUInt16(message, position + 4));
                position += 6;
                return string.Create(CultureInfo.InvariantCulture, $"{priority} {weight} {port} {ReadName(message, ref position)}");
            case DnsRecordType.SOA:
                var server = ReadName(message, ref position);
                var mailbox = ReadName(message, ref position);
                var numbers = new uint[5];
                for (var i = 0; i < numbers.Length; i++)
                {
                    numbers[i] = BinaryPrimitives.ReadUInt32BigEndian(message[(position + (4 * i))..]);
                }

                return $"{server} {mailbox} {string.Join(' ', numbers)}";
            case DnsRecordType.TXT:
                return ReadTexts(data);
            case DnsRecordType.CAA when length >= 2 && data[1] + 2 <= length:
                return string.Create(
                    CultureInfo.InvariantCulture, $"{data[0]} {ToText(data.Slice(2, data[1]))} \"{ToText(data[(2 + data[1])..])}\"");
            default:
                return Convert.ToHexString(data);
        }
    }

    /// <summary>One text can be split into several parts because each is limited to 255 bytes.</summary>
    private static string ReadTexts(ReadOnlySpan<byte> data)
    {
        var text = new StringBuilder();
        while (data.Length > 0)
        {
            text.Append(ToText(data.Slice(1, data[0])));
            data = data[(data[0] + 1)..];
        }

        return text.ToString();
    }

    private static string ReadName(ReadOnlySpan<byte> message, ref int position)
    {
        var labels = new List<string>();
        var current = position;
        var jumped = false;
        var total = 0;
        while (message[current] is var length and not 0)
        {
            if ((length & 0xC0) == 0xC0)
            {
                var target = ((length & 0x3F) << 8) | message[current + 1];
                if (!jumped)
                {
                    position = current + 2;
                    jumped = true;
                }

                // References only ever point backwards. Anything else could loop forever.
                if (target >= current)
                {
                    throw new InvalidDataException("The answer contains an invalid reference.");
                }

                current = target;
                continue;
            }

            total += length + 1;
            if (length > 63 || total > 255)
            {
                throw new InvalidDataException("The answer contains an invalid name.");
            }

            labels.Add(ToText(message.Slice(current + 1, length)));
            current += length + 1;
        }

        if (!jumped)
        {
            position = current + 1;
        }

        return labels.Count == 0 ? "." : string.Join('.', labels);
    }

    /// <summary>
    /// The data comes from a foreign server or device. Control characters must not reach the screen or clipboard, and
    /// characters that change the direction of writing could make a name look like another one.
    /// </summary>
    private static string ToText(ReadOnlySpan<byte> bytes) =>
        string.Concat(Encoding.UTF8.GetString(bytes).Select(c => char.IsControl(c) || IsDirectionMark(c) ? '\uFFFD' : c));

    private static bool IsDirectionMark(char c) => c is '\u061C' or '\u200E' or '\u200F' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');

    private static string ToAscii(string name)
    {
        // The mapping rejects underscores, which are common in names such as _ldap._tcp.
        if (name.All(char.IsAscii))
        {
            return name;
        }

        try
        {
            return string.Join('.', name.Split('.').Select(l => l.All(char.IsAscii) ? l : _idn.GetAscii(l)));
        }
        catch (ArgumentException exception)
        {
            throw new FormatException("The name is not valid.", exception);
        }
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> message, int position) => BinaryPrimitives.ReadUInt16BigEndian(message[position..]);

    private static void AddUInt16(List<byte> buffer, ushort value)
    {
        buffer.Add((byte)(value >> 8));
        buffer.Add((byte)value);
    }
}
