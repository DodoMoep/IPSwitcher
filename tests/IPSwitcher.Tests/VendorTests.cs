using System.Net;
using System.Text;
using IPSwitcher.Core.Scanning;
using IPSwitcher.Infrastructure.Storage;
using IPSwitcher.Infrastructure.Updates;
using IPSwitcher.Tests.Fakes;

namespace IPSwitcher.Tests;

public sealed class VendorTests : IDisposable
{
    private const string Header = "Registry,Assignment,Organization Name,Organization Address\r\n";
    private const string Large = Header + "MA-L,001122,\"Example, \"\"Inc.\"\"\",\"Street 1\r\nCity\"\r\nMA-L,AABBCC,IEEE Registration Authority,x\r\nMA-L,001122,Second,\r\n";
    private const string Medium = Header + "MA-M,AABBCC1,Medium GmbH ,x\r\n";
    private const string Small = Header + "MA-S,AABBCC123,Small AG,x";

    private readonly TemporaryDirectory _directory = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Dispose();

    [Theory]
    [InlineData("00-11-22-33-44-55", true, false)]
    [InlineData("001122334455", true, false)]
    [InlineData("da:a1:19:00:00:01", true, true)]
    [InlineData("02-00-00-00-00-01", true, true)]
    [InlineData("01-00-5E-00-00-01", false, false)]
    [InlineData("FF-FF-FF-FF-FF-FF", false, true)]
    [InlineData("00-00-00-00-00-00", false, false)]
    [InlineData("00-11-22", false, false)]
    [InlineData("zz-11-22-33-44-55", false, false)]
    [InlineData(null, false, false)]
    public void Classifies_mac_addresses(string? mac, bool isDevice, bool isLocal) =>
        Assert.Equal((isDevice, isLocal), (MacAddress.IsDevice(mac), MacAddress.IsLocallyAdministered(mac)));

    [Fact]
    public void Reads_quoted_fields()
    {
        var names = VendorCsv.Parse("﻿" + Large);
        Assert.Equal("Example, \"Inc.\"", names["001122"]);
        Assert.Equal(2, names.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html><body>Blocked</body></html>")]
    [InlineData(Header)]
    [InlineData(Header + "MA-L,XYZ,Name,x\r\nMA-L,0011223344,Name,x\r\nMA-L\r\n")]
    public void Rejects_other_content(string text) => Assert.Throws<InvalidDataException>(() => VendorCsv.Parse(text));

    [Theory]
    [InlineData("A &amp; B", "A & B")]
    [InlineData("A & B", "A & B")]
    [InlineData("A&#27;&#10;B", "A B")]
    public void Encoded_names_are_decoded_and_cleaned(string name, string expected) =>
        Assert.Equal(expected, VendorCsv.Parse(Header + $"MA-L,001122,{name},x").Single().Value);

    [Fact]
    public void Hostile_names_are_cleaned()
    {
        var name = VendorCsv.Parse(Header + $"MA-L,001122,\"a\0\u001b[31m\nb{new string('x', 1000)}\",x").Single().Value;
        Assert.DoesNotContain(name, char.IsControl);
        Assert.Equal(120, name.Length);
    }

    [Theory]
    [InlineData("00-11-22-33-44-55", "Example, \"Inc.\"")]
    [InlineData("A8-BB-CC-00-00-00", null)]
    [InlineData(null, null)]
    public async Task Finds_vendors(string? mac, string? expected)
    {
        using var service = await CreateAsync(Large);
        Assert.Equal(expected, service.Find(mac));
    }

    /// <summary>The digits after the first three bytes decide; the holder of the whole block is only the registry.</summary>
    [Theory]
    [InlineData("AC-BB-CC-12-30-00", "Small AG")]
    [InlineData("AC-BB-CC-1F-00-00", "Medium GmbH")]
    [InlineData("AC-BB-CC-F0-00-00", null)]
    public async Task The_longest_prefix_wins(string mac, string? expected)
    {
        using var service = await CreateAsync(Large.Replace("AABBCC", "ACBBCC"), Medium.Replace("AABBCC", "ACBBCC"), Small.Replace("AABBCC", "ACBBCC"));
        Assert.Equal(expected, service.Find(mac));
    }

    [Fact]
    public async Task A_locally_assigned_address_has_no_vendor()
    {
        using var service = await CreateAsync(Header + "MA-L,020701,Old vendor,x");
        Assert.Null(service.Find("02-07-01-00-00-01"));
    }

    [Fact]
    public async Task Data_is_stored_and_a_partial_import_keeps_the_other_lists()
    {
        var store = new JsonDocumentStore<VendorData>(Path.Combine(_directory.Path, "vendors.json"), () => new VendorData());
        var source = new FakeVendorSource();
        source.Lists.Add(new(VendorCsv.Parse(Large), DateTimeOffset.UnixEpoch));
        source.Lists.Add(new(VendorCsv.Parse(Medium), null));
        using (var service = new VendorService(store, source, TimeProvider.System))
        {
            await service.UpdateAsync(Cancel);
        }

        source.Lists.Clear();
        source.Lists.Add(new(VendorCsv.Parse(Header + "MA-L,001122,New name,x"), DateTimeOffset.UnixEpoch.AddDays(1)));
        using var restarted = new VendorService(store, source, TimeProvider.System);
        await restarted.ImportAsync(["oui.csv"], Cancel);
        Assert.Equal("New name", restarted.Find("00-11-22-00-00-00"));
        Assert.Equal(["001122", "AABBCC1"], restarted.Data.Names.Keys.Order());
        Assert.Equal(DateTimeOffset.UnixEpoch.AddDays(1), restarted.Data.PublishedAt);
    }

    [Fact]
    public async Task A_failed_update_keeps_the_data()
    {
        var source = new FakeVendorSource();
        source.Lists.Add(new(VendorCsv.Parse(Large), null));
        using var service = new VendorService(new MemoryDocument<VendorData>(new VendorData()), source, TimeProvider.System);
        await service.UpdateAsync(Cancel);
        source.Error = new HttpRequestException();
        await Assert.ThrowsAsync<HttpRequestException>(() => service.UpdateAsync(Cancel));
        Assert.NotNull(service.Find("00-11-22-33-44-55"));
    }

    [Fact]
    public async Task Downloads_the_three_lists_over_https()
    {
        var server = new FakeServer(url => (HttpStatusCode.OK, url.EndsWith("oui.csv", StringComparison.Ordinal) ? Large : url.Contains("mam") ? Medium : Small));
        using var source = new IeeeVendorSource("1.1.0", server);
        var lists = await source.DownloadAsync(Cancel);
        Assert.Equal(3, lists.Count);
        Assert.All(server.Requests, r => Assert.StartsWith("https://standards-oui.ieee.org/", r, StringComparison.Ordinal));
        Assert.Equal(DateTimeOffset.UnixEpoch, lists[0].PublishedAt);
    }

    [Fact]
    public async Task A_refusal_and_foreign_content_are_errors()
    {
        using var refusing = new IeeeVendorSource("1.1.0", new FakeServer(_ => ((HttpStatusCode)418, Large)));
        await Assert.ThrowsAsync<HttpRequestException>(() => refusing.DownloadAsync(Cancel));
        using var other = new IeeeVendorSource("1.1.0", new FakeServer(_ => (HttpStatusCode.OK, "<html>")));
        await Assert.ThrowsAsync<InvalidDataException>(() => other.DownloadAsync(Cancel));
    }

    [Fact]
    public async Task Reads_lists_from_files()
    {
        var path = Path.Combine(_directory.Path, "mam.csv");
        await File.WriteAllTextAsync(path, Medium, Cancel);
        using var source = new IeeeVendorSource("1.1.0", new FakeServer(_ => throw new InvalidOperationException()));
        Assert.Equal("Medium GmbH", Assert.Single(await source.ReadFilesAsync([path], Cancel)).Names["AABBCC1"]);
    }

    private static async Task<VendorService> CreateAsync(params string[] lists)
    {
        var source = new FakeVendorSource();
        source.Lists.AddRange(lists.Select(l => new VendorList(VendorCsv.Parse(l), null)));
        var service = new VendorService(new MemoryDocument<VendorData>(new VendorData()), source, TimeProvider.System);
        await service.UpdateAsync(Cancel);
        return service;
    }

    private sealed class FakeServer(Func<string, (HttpStatusCode Status, string Content)> respond) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.ToString());
            var (status, content) = respond(request.RequestUri.ToString());
            var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(content)) };
            response.Content.Headers.LastModified = DateTimeOffset.UnixEpoch;
            return Task.FromResult(response);
        }
    }
}
