using DMTVR.Launcher.Core.Versioning;

namespace DMTVR.Launcher.Core.Releases;

/// <summary>Asset names a D.M.TVR release uses (see docs/UPDATE_SYSTEM.md in this repo).</summary>
public static class ReleaseAssets
{
    /// <summary>The signed file list; a release without it cannot be installed by the launcher.</summary>
    public const string Manifest = "dmtvr-manifest.json";
    public const string ManifestSignature = "dmtvr-manifest.json.sig";
    /// <summary>Windows game packages: win64-pack-000.zip, win64-pack-001.zip, ...</summary>
    public const string WindowsPackPrefix = "win64-pack-";
    /// <summary>
    /// dmtvr-version-0.9.0.txt: the version of a release whose tag is a build name (the game repo tags builds like
    /// "open-neighbourhood"). It must equal the signed manifest's version, so it can't be used to fake one.
    /// </summary>
    public const string VersionMarkerPrefix = "dmtvr-version-";
    public const string VersionMarkerSuffix = ".txt";
}

/// <summary>A release the launcher can offer, already validated.</summary>
public sealed record ReleaseInfo(
    SemVersion Version,
    string Tag,
    string Title,
    string Notes,
    DateTimeOffset? Published,
    string? WebUrl,
    bool IsPreRelease,
    IReadOnlyList<GitHubAsset> Assets)
{
    public bool HasWindowsBuild =>
        Assets.Any(a => a.Name == ReleaseAssets.Manifest) && Assets.Any(a => a.Name.StartsWith(ReleaseAssets.WindowsPackPrefix, StringComparison.Ordinal));

    /// <summary>Total size of the Windows packages (what a fresh install downloads).</summary>
    public long WindowsDownloadSize =>
        Assets.Where(a => a.Name.StartsWith(ReleaseAssets.WindowsPackPrefix, StringComparison.Ordinal)).Sum(a => a.Size);
}
