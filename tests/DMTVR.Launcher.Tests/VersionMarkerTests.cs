using DMTVR.Launcher.Core.Releases;

namespace DMTVR.Launcher.Tests;

/// <summary>The game repo tags builds by name ("open-neighbourhood"); the version comes from dmtvr-version-X.Y.Z.txt.</summary>
public class VersionMarkerTests
{
    static GitHubRelease Rel(string tag, DateTimeOffset at, params string[] assets) => new()
    {
        TagName = tag, Name = tag, PublishedAt = at,
        Assets = assets.Select((a, i) => new GitHubAsset { Id = i, Name = a, Size = 10, State = "uploaded" }).ToList(),
    };

    [Fact]
    public void Build_name_tags_get_their_version_from_the_marker_and_the_highest_wins()
    {
        var list = ReleaseSelector.Offerable(new[]
        {
            Rel("open-neighbourhood", DateTimeOffset.Parse("2026-12-08"), "DMTVR-latest.zip", "dmtvr-manifest.json", "win64-pack-000.zip", "dmtvr-version-0.9.0.txt"),
            Rel("next-build", DateTimeOffset.Parse("2026-12-10"), "dmtvr-manifest.json", "win64-pack-000.zip", "dmtvr-version-0.10.0.txt"),
        }, includePreReleases: false);
        Assert.Equal(new[] { "0.10.0", "0.9.0" }, list.Select(r => r.Version.ToString()));
        Assert.Equal("next-build", list[0].Tag);
        Assert.True(list[0].HasWindowsBuild);
    }

    [Fact]
    public void No_marker_two_markers_or_a_bad_marker_means_not_offered()
    {
        var list = ReleaseSelector.Offerable(new[]
        {
            Rel("plain-zip-build", DateTimeOffset.UtcNow, "DMTVR-latest.zip", "DMTVR-Quest.apk"),
            Rel("two", DateTimeOffset.UtcNow, "dmtvr-version-1.0.0.txt", "dmtvr-version-2.0.0.txt"),
            Rel("bad", DateTimeOffset.UtcNow, "dmtvr-version-banana.txt"),
        }, includePreReleases: false);
        Assert.Empty(list);
    }

    [Fact]
    public void A_semver_tag_still_wins_over_any_marker()
    {
        var r = ReleaseSelector.Offerable(new[] { Rel("v1.2.3", DateTimeOffset.UtcNow, "dmtvr-version-9.9.9.txt") }, false).Single();
        Assert.Equal("1.2.3", r.Version.ToString());
    }
}
