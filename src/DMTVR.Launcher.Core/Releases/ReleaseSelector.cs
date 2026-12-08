using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.Versioning;

namespace DMTVR.Launcher.Core.Releases;

public static class ReleaseSelector
{
    /// <summary>
    /// Turns raw GitHub releases into offerable ones: drafts are never offered, pre-releases only on a channel that
    /// allows them, tags must be semantic versions, asset names must be plain file names. Newest version first.
    /// </summary>
    public static List<ReleaseInfo> Offerable(IEnumerable<GitHubRelease> releases, bool includePreReleases)
    {
        var list = new List<ReleaseInfo>();
        foreach (var r in releases)
        {
            if (r.Draft) continue;
            if (r.Prerelease && !includePreReleases) continue;
            if (!SemVersion.TryParse(r.TagName, out var v) && !TryMarkerVersion(r, out v)) continue;
            if (v!.IsPreRelease && !includePreReleases) continue;   // a "1.0.0-beta" tag not flagged as pre-release
            var assets = r.Assets
                .Where(a => a.State is null or "uploaded")
                .Where(a => PathGuard.IsSafeRelativePath(a.Name) && !a.Name.Contains('/') && !a.Name.Contains('\\') && a.Size >= 0)
                .ToList();
            list.Add(new ReleaseInfo(v, r.TagName, string.IsNullOrWhiteSpace(r.Name) ? r.TagName : r.Name!.Trim(),
                r.Body ?? "", r.PublishedAt, r.HtmlUrl, r.Prerelease || v.IsPreRelease, assets));
        }
        list.Sort((a, b) => b.Version.CompareTo(a.Version));
        return list;
    }

    /// <summary>A build-name tag: the version comes from the release's dmtvr-version-X.Y.Z.txt asset (exactly one).</summary>
    static bool TryMarkerVersion(GitHubRelease r, out SemVersion? v)
    {
        v = null;
        var markers = r.Assets.Where(a => a.Name.StartsWith(ReleaseAssets.VersionMarkerPrefix, StringComparison.Ordinal)
                                          && a.Name.EndsWith(ReleaseAssets.VersionMarkerSuffix, StringComparison.Ordinal)).ToList();
        if (markers.Count != 1) return false;
        var text = markers[0].Name[ReleaseAssets.VersionMarkerPrefix.Length..^ReleaseAssets.VersionMarkerSuffix.Length];
        return SemVersion.TryParse(text, out v);
    }

    public static ReleaseInfo? Latest(IEnumerable<GitHubRelease> releases, bool includePreReleases) =>
        Offerable(releases, includePreReleases).FirstOrDefault();
}
