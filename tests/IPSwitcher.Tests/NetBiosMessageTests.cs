using System.Text;
using IPSwitcher.Core.Scanning;

namespace IPSwitcher.Tests;

public class NetBiosMessageTests
{
    private const ushort Id = 0x1234;

    [Fact]
    public void Asks_for_all_names()
    {
        var question = NetBiosMessage.EncodeQuestion(Id);
        Assert.Equal(50, question.Length);
        Assert.Equal("12340000000100000000000020", Convert.ToHexString(question.AsSpan(0, 13)));
        Assert.Equal("CKAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", Encoding.ASCII.GetString(question, 13, 32));
        Assert.Equal("0000210001", Convert.ToHexString(question.AsSpan(45)));
    }

    [Fact]
    public void Reads_computer_and_group()
    {
        var info = NetBiosMessage.Decode(Answer(("FILESERVER", 0x20, false), ("FILESERVER", 0, false), ("OFFICE", 0, true), ("OFFICE", 0x1E, true)), Id);
        Assert.Equal(new NetBiosInfo("FILESERVER", "OFFICE"), info);
    }

    [Fact]
    public void Recognizes_a_domain_controller() =>
        Assert.True(NetBiosMessage.Decode(Answer(("DC1", 0, false), ("CORP", 0, true), ("CORP", 0x1C, true)), Id)!.IsDomainController);

    [Fact]
    public void Foreign_characters_do_not_reach_the_screen()
    {
        var info = NetBiosMessage.Decode(Answer(("A\u001b\u0007B", 0, false)), Id)!;
        Assert.Equal(("A��B", null), (info.ComputerName, info.Group));
        Assert.Null(NetBiosMessage.Decode(Answer((string.Empty, 0, false)), Id)!.ComputerName);
    }

    /// <summary>Every shortened message has to be rejected without an exception.</summary>
    [Fact]
    public void Rejects_malformed_answers()
    {
        var answer = Answer(("PC", 0, false), ("GROUP", 0, true));
        for (var length = 0; length < answer.Length; length++)
        {
            Assert.Null(NetBiosMessage.Decode(answer.AsSpan(0, length), Id));
        }

        Assert.Null(NetBiosMessage.Decode(answer, Id + 1));
        Assert.Null(NetBiosMessage.Decode(NetBiosMessage.EncodeQuestion(Id), Id));
        var random = new Random(1);
        for (var i = 0; i < 2000; i++)
        {
            var damaged = answer.ToArray();
            damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
            damaged[random.Next(damaged.Length)] = (byte)random.Next(256);
            NetBiosMessage.Decode(damaged, Id);
        }
    }

    private static byte[] Answer(params (string Name, byte Suffix, bool IsGroup)[] names)
    {
        var message = new List<byte> { 0x12, 0x34, 0x84, 0, 0, 0, 0, 1, 0, 0, 0, 0, 32 };
        message.AddRange(Encoding.ASCII.GetBytes("CK".PadRight(32, 'A')));
        message.AddRange([0, 0, 0x21, 0, 1, 0, 0, 0, 0, 0, (byte)((names.Length * 18) + 1), (byte)names.Length]);
        foreach (var (name, suffix, isGroup) in names)
        {
            message.AddRange(Encoding.ASCII.GetBytes(name.PadRight(15)));
            message.AddRange([suffix, (byte)(isGroup ? 0x84 : 0x04), 0]);
        }

        return [.. message];
    }
}
