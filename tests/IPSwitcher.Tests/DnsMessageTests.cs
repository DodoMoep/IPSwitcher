using System.Net;
using System.Text;
using IPSwitcher.Core.Diagnostics;

namespace IPSwitcher.Tests;

public class DnsMessageTests
{
    private const ushort Id = 0x1234;

    [Theory]
    [InlineData("192.168.1.10", "10.1.168.192.in-addr.arpa")]
    [InlineData("2001:db8::1", "1.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.0.8.b.d.0.1.0.0.2.ip6.arpa")]
    public void Builds_reverse_names(string address, string expected) =>
        Assert.Equal(expected, DnsMessage.GetReverseName(IPAddress.Parse(address)));

    [Fact]
    public void Encodes_a_question() =>
        Assert.Equal(
            "1234010000010000000000000" + "2" + "6162036465660000" + "0F0001",
            Convert.ToHexString(DnsMessage.EncodeQuestion(Id, "ab.def.", DnsRecordType.MX)));

    [Fact]
    public void Encodes_international_names_and_underscores()
    {
        Assert.Contains("xn--mller-kva", Encoding.ASCII.GetString(DnsMessage.EncodeQuestion(Id, "müller.de", DnsRecordType.A)), StringComparison.Ordinal);
        Assert.Contains("_ldap", Encoding.ASCII.GetString(DnsMessage.EncodeQuestion(Id, "_ldap._tcp.müller.de", DnsRecordType.SRV)), StringComparison.Ordinal);
        Assert.Equal(17, DnsMessage.EncodeQuestion(Id, ".", DnsRecordType.NS).Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a..b")]
    [InlineData(".a")]
    [InlineData("a..")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.de")]
    public void Rejects_invalid_names(string name) =>
        Assert.Throws<FormatException>(() => DnsMessage.EncodeQuestion(Id, name, DnsRecordType.A));

    [Fact]
    public void Decodes_all_offered_types()
    {
        // The names refer back to the question by compression, as real servers do.
        var response = Decode(
            Record(DnsRecordType.A, "C0000201"),
            Record(DnsRecordType.AAAA, "20010DB8000000000000000000000001"),
            Record(DnsRecordType.CNAME, "03777777C00C"),
            Record(DnsRecordType.MX, "000A046D61696CC00C"),
            Record(DnsRecordType.SRV, "0001000201BB03737276C00C"),
            Record(DnsRecordType.TXT, "026162026364"),
            Record(DnsRecordType.SOA, "026E73C00C0161C00C0000000100000002000000030000000400000005"),
            Record(DnsRecordType.CAA, "00056973737565" + "63612E64"),
            Record((DnsRecordType)999, "FF00"));
        Assert.Equal(
            [
                "A 192.0.2.1", "AAAA 2001:db8::1", "CNAME www.ab.de", "MX 10 mail.ab.de", "SRV 1 2 443 srv.ab.de",
                "TXT abcd", "SOA ns.ab.de a.ab.de 1 2 3 4 5", "CAA 0 issue \"ca.d\"", "TYPE999 FF00",
            ],
            response.Answers.Select(a => $"{a.Type} {a.Data}"));
        Assert.All(response.Answers, a => Assert.Equal(("ab.de", TimeSpan.FromMinutes(5)), (a.Name, a.TimeToLive)));
    }

    [Theory]
    [InlineData(0x8183, DnsResponseCode.NameDoesNotExist)]
    [InlineData(0x8185, DnsResponseCode.Refused)]
    [InlineData(0x8189, DnsResponseCode.Other)]
    public void Reports_the_response_code(int flags, DnsResponseCode expected) =>
        Assert.Equal(expected, DnsMessage.Decode(Message((ushort)flags), Id).Code);

    [Fact]
    public void Control_characters_from_the_server_are_replaced() =>
        Assert.Equal("a��b", Assert.Single(Decode(Record(DnsRecordType.TXT, "04611B0A62")).Answers).Data);

    [Theory]
    [InlineData("C0FF")]
    [InlineData("C023")]
    [InlineData("0161C023")]
    [InlineData("3F61")]
    [InlineData("41")]
    public void Survives_manipulated_names(string data) =>
        Assert.Throws<InvalidDataException>(() => Decode(Record(DnsRecordType.CNAME, data)));

    [Fact]
    public void Rejects_foreign_and_cut_off_answers()
    {
        var message = Message(0x8180, Record(DnsRecordType.MX, "000A046D61696CC00C"));
        Assert.Throws<InvalidDataException>(() => DnsMessage.Decode(message, Id + 1));
        Assert.Throws<InvalidDataException>(() => DnsMessage.Decode(Message(0x0180), Id));
        for (var length = 0; length < message.Length; length++)
        {
            Assert.Throws<InvalidDataException>(() => DnsMessage.Decode(message.AsSpan(0, length), Id));
        }
    }

    /// <summary>Whatever a server sends, only the documented exception may come out.</summary>
    [Fact]
    public void Random_changes_never_cause_anything_unexpected()
    {
        var random = new Random(1);
        var original = Message(0x8180, Record(DnsRecordType.SOA, "026E73C00C0161C00C0000000100000002000000030000000400000005"), Record(DnsRecordType.CAA, "0005697373756563"));
        for (var i = 0; i < 20000; i++)
        {
            var message = original.ToArray();
            for (var change = random.Next(1, 5); change > 0; change--)
            {
                message[random.Next(2, message.Length)] = (byte)random.Next(256);
            }

            try
            {
                DnsMessage.Decode(message, Id);
            }
            catch (InvalidDataException)
            {
            }
        }
    }

    internal static byte[] Message(ushort flags, params byte[][] records) =>
    [
        Id >> 8, Id & 0xFF, (byte)(flags >> 8), (byte)flags, 0, 1, 0, (byte)records.Length, 0, 0, 0, 0,
        2, (byte)'a', (byte)'b', 2, (byte)'d', (byte)'e', 0, 0, 1, 0, 1,
        .. records.SelectMany(r => r),
    ];

    private static byte[] Record(DnsRecordType type, string hex)
    {
        var data = Convert.FromHexString(hex);
        return [0xC0, 12, (byte)((int)type >> 8), (byte)type, 0, 1, 0, 0, 1, 44, 0, (byte)data.Length, .. data];
    }

    private static DnsResponse Decode(params byte[][] records) => DnsMessage.Decode(Message(0x8180, records), Id);
}
