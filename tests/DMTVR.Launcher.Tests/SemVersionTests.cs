using DMTVR.Launcher.Core.Versioning;

namespace DMTVR.Launcher.Tests;

public class SemVersionTests
{
    [Theory]
    [InlineData("1.2.3", 1, 2, 3)]
    [InlineData("v0.9.0", 0, 9, 0)]
    [InlineData("V10.20.30", 10, 20, 30)]
    [InlineData("1.0.0-beta.2+exp.sha.5114f85", 1, 0, 0)]
    public void Parses_valid_versions(string text, int major, int minor, int patch)
    {
        var v = SemVersion.Parse(text);
        Assert.Equal((major, minor, patch), (v.Major, v.Minor, v.Patch));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("01.2.3")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.3-01")]
    [InlineData("1.2.3-a..b")]
    [InlineData("1.2.3+")]
    [InlineData("1.2.-3")]
    [InlineData("open-neighbourhood")]
    [InlineData("1.2.3-beta_1")]
    public void Rejects_invalid_versions(string text) => Assert.False(SemVersion.TryParse(text, out _));

    [Fact]
    public void Orders_by_the_specification()
    {
        // The exact precedence example from semver.org, section 11.
        string[] ordered = { "1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta", "1.0.0-beta.2",
                             "1.0.0-beta.11", "1.0.0-rc.1", "1.0.0", "1.0.1", "1.1.0", "2.0.0" };
        for (int i = 0; i + 1 < ordered.Length; i++)
            Assert.True(SemVersion.Parse(ordered[i]) < SemVersion.Parse(ordered[i + 1]), $"{ordered[i]} < {ordered[i + 1]}");
    }

    [Fact]
    public void Build_metadata_does_not_change_precedence()
    {
        Assert.Equal(SemVersion.Parse("1.0.0+a"), SemVersion.Parse("1.0.0+b"));
        Assert.Equal(0, SemVersion.Parse("v1.0.0").CompareTo(SemVersion.Parse("1.0.0+build.7")));
    }

    [Fact]
    public void Prerelease_is_older_than_release_and_round_trips()
    {
        var pre = SemVersion.Parse("0.10.0-playtest.3");
        Assert.True(pre.IsPreRelease);
        Assert.True(pre < SemVersion.Parse("0.10.0"));
        Assert.True(pre > SemVersion.Parse("0.9.99"));
        Assert.Equal("0.10.0-playtest.3", pre.ToString());
    }
}
