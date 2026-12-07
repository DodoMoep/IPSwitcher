using IPSwitcher.Core.Updates;

namespace IPSwitcher.Tests;

public class SemanticVersionTests
{
    [Theory]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.2.3-rc.1+abc", "1.2.3-rc.1")]
    [InlineData("1.0.0-dev+3b31071", "1.0.0-dev")]
    public void Parses(string text, string expected)
    {
        Assert.True(SemanticVersion.TryParse(text, out var version));
        Assert.Equal(expected, version.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("1.2.x")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.99999999999")]
    [InlineData("../1.2.3")]
    [InlineData("1.2.3-a/b")]
    [InlineData("1.2.3\n")]
    public void Rejects(string? text) => Assert.False(SemanticVersion.TryParse(text, out _));

    [Fact]
    public void Orders_as_specified()
    {
        string[] ordered = ["0.9.9", "1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0-rc.1", "1.0.0", "1.0.1", "1.2.0", "1.10.0", "2.0.0"];
        var versions = ordered.Select(v => SemanticVersion.TryParse(v, out var version) ? version : throw new FormatException(v)).ToList();
        Assert.Equal(versions, versions.AsEnumerable().Reverse().Order());
        Assert.True(versions[0] < versions[1]);
    }
}
