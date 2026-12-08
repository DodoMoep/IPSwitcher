using System.Text.Json;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Infrastructure.Storage;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public class TableExportTests
{
    /// <summary>A device can choose its name freely, so it could try to run something in Excel.</summary>
    [Theory]
    [InlineData("=cmd|'/c calc'!A1", "\"'=cmd|'/c calc'!A1\"")]
    [InlineData("+1", "\"'+1\"")]
    [InlineData("-1", "\"'-1\"")]
    [InlineData("@SUM(A1)", "\"'@SUM(A1)\"")]
    [InlineData("  =1", "\"'  =1\"")]
    [InlineData("\t=1", "\"' =1\"")]
    [InlineData("\r\n=1", "\", =1\"")]
    [InlineData("＝1", "\"'＝1\"")]
    [InlineData("a;\"b\"", "\"a;\"\"b\"\"\"")]
    [InlineData("a\r\nb\u001b", "\"a, b \"")]
    [InlineData("Büro", "\"Büro\"")]
    [InlineData("", "\"\"")]
    public void Csv_cells_are_never_formulas(string value, string expected) =>
        Assert.Equal($"\"H\";\"I\"\r\n{expected};\"x\"\r\n", TableExport.ToCsv(["H", "I"], [[value, "x"]], ";"));

    [Fact]
    public void Html_contains_foreign_text_only_encoded()
    {
        const string evil = "<script>alert('x')</script>\"&";
        var html = TableExport.ToHtml(evil, [evil], [evil], [[evil]], "de");
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(5, html.Split("&lt;script&gt;").Length - 1);
        Assert.Contains("default-src 'none'", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Json_has_stable_names()
    {
        var export = new ScanExport
        {
            Devices =
            [
                new()
                {
                    Address = "192.168.1.1",
                    PrefixLength = 24,
                    Status = HostStatus.Reachable,
                    Name = "Router \"1\"",
                    MacAddress = "00-11-22-33-44-55",
                    Ports = new PortResults { Open = [80] },
                    DetectedBy = [DetectionMethod.NetBios],
                    InterfaceName = "Ethernet",
                },
            ],
        };
        using var document = JsonDocument.Parse(export.ToJson());
        var root = document.RootElement;
        Assert.Equal((1, "IPSwitcher.Scan"), (root.GetProperty("schemaVersion").GetInt32(), root.GetProperty("kind").GetString()));
        var device = root.GetProperty("devices")[0];
        Assert.Equal(("reachable", "Router \"1\"", "netBios", 80), (
            device.GetProperty("status").GetString(),
            device.GetProperty("name").GetString(),
            device.GetProperty("detectedBy")[0].GetString(),
            device.GetProperty("ports").GetProperty("open")[0].GetInt32()));
        Assert.Equal("192.168.1.1", device.GetProperty("address").GetString());
    }

    [Theory]
    [InlineData(true, "EFBBBFC3BC")]
    [InlineData(false, "C3BC")]
    public async Task Writes_utf8(bool withByteOrderMark, string expected)
    {
        using var directory = new TemporaryDirectory();
        await new ExportFile().WriteAsync(directory.File("x.csv"), "ü", withByteOrderMark, TestContext.Current.CancellationToken);
        Assert.Equal(expected, Convert.ToHexString(await File.ReadAllBytesAsync(directory.File("x.csv"), TestContext.Current.CancellationToken)));
    }
}
