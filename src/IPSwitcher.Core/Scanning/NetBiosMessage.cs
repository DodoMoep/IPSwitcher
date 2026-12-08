using System.Buffers.Binary;
using System.Text;

namespace IPSwitcher.Core.Scanning;

/// <param name="Group">Workgroup or domain; the protocol does not tell which of the two.</param>
public sealed record NetBiosInfo(string? ComputerName, string? Group)
{
    /// <summary>Then the group is certainly a domain.</summary>
    public bool IsDomainController { get; init; }
}

/// <summary>The node status request of NetBIOS over TCP/IP (RFC 1002, 4.2.17 and 4.2.18).</summary>
public static class NetBiosMessage
{
    private const int HeaderLength = 12;
    private const int NameLength = 15;
    private const int EntryLength = NameLength + 3;
    private const ushort TypeNodeStatus = 0x21;
    private const ushort ClassInternet = 1;
    private const ushort FlagResponse = 0x8000;
    private const ushort FlagGroup = 0x8000;
    private const byte SuffixWorkstation = 0;
    private const byte SuffixDomainControllers = 0x1C;

    /// <summary>Asks for all names, which is written as "*" filled up with zeros.</summary>
    public static byte[] EncodeQuestion(ushort id)
    {
        var message = new byte[HeaderLength + 34 + 4];
        BinaryPrimitives.WriteUInt16BigEndian(message, id);
        message[5] = 1;
        message[HeaderLength] = 32;

        // Every half byte becomes a letter, beginning with A.
        message.AsSpan(HeaderLength + 1, 32).Fill((byte)'A');
        message[HeaderLength + 1] = (byte)('A' + ('*' >> 4));
        message[HeaderLength + 2] = (byte)('A' + ('*' & 15));
        BinaryPrimitives.WriteUInt16BigEndian(message.AsSpan(HeaderLength + 34), TypeNodeStatus);
        BinaryPrimitives.WriteUInt16BigEndian(message.AsSpan(HeaderLength + 36), ClassInternet);
        return message;
    }

    /// <returns>Null if the message is malformed or does not belong to the question.</returns>
    public static NetBiosInfo? Decode(ReadOnlySpan<byte> message, ushort expectedId)
    {
        if (message.Length < HeaderLength
            || BinaryPrimitives.ReadUInt16BigEndian(message) != expectedId
            || (BinaryPrimitives.ReadUInt16BigEndian(message[2..]) & FlagResponse) == 0
            || BinaryPrimitives.ReadUInt16BigEndian(message[6..]) == 0
            || !TrySkipName(message[HeaderLength..], out var data)
            || data.Length < 11
            || BinaryPrimitives.ReadUInt16BigEndian(data) != TypeNodeStatus)
        {
            return null;
        }

        // Type, class, lifetime and length come before the number of names.
        int count = data[10];
        data = data[11..];
        if (data.Length < count * EntryLength)
        {
            return null;
        }

        string? computer = null;
        string? group = null;
        var isController = false;
        for (var i = 0; i < count; i++)
        {
            var entry = data.Slice(i * EntryLength, EntryLength);
            var isGroup = (BinaryPrimitives.ReadUInt16BigEndian(entry[(NameLength + 1)..]) & FlagGroup) != 0;
            var suffix = entry[NameLength];
            if (suffix == SuffixWorkstation)
            {
                var name = ToText(entry[..NameLength]);
                if (isGroup)
                {
                    group ??= name;
                }
                else
                {
                    computer ??= name;
                }
            }

            isController |= isGroup && suffix == SuffixDomainControllers;
        }

        return new(computer, group) { IsDomainController = isController };
    }

    private static bool TrySkipName(ReadOnlySpan<byte> message, out ReadOnlySpan<byte> rest)
    {
        var position = 0;
        while (position < message.Length && message[position] is > 0 and < 64)
        {
            position += message[position] + 1;
        }

        // A name ends with a zero or with a reference of two bytes.
        position += position < message.Length && message[position] >= 0xC0 ? 2 : 1;
        rest = position <= message.Length ? message[position..] : default;
        return position <= message.Length;
    }

    /// <summary>The code page of other characters is not known, so they are not guessed.</summary>
    private static string? ToText(ReadOnlySpan<byte> bytes)
    {
        var text = new StringBuilder(NameLength);
        foreach (var value in bytes)
        {
            text.Append(value is >= 0x20 and < 0x7F ? (char)value : value == 0 ? ' ' : '�');
        }

        var name = text.ToString().Trim();
        return name.Length == 0 ? null : name;
    }
}
