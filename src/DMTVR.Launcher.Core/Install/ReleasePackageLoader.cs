using System.Net.Http.Headers;
using DMTVR.Launcher.Core.Manifest;
using DMTVR.Launcher.Core.Releases;

namespace DMTVR.Launcher.Core.Install;

/// <summary>
/// Fetches a release's manifest + signature, checks the signature against the launcher's trusted keys,
/// validates the manifest and ties it to the release (same version, every pack present with the right size).
/// </summary>
public sealed class ReleasePackageLoader
{
    const long MaxManifestBytes = 32L * 1024 * 1024;
    readonly HttpClient m_Http;
    readonly IReadOnlyList<TrustedKey> m_Keys;
    readonly string m_GameId;

    public ReleasePackageLoader(HttpClient http, IReadOnlyList<TrustedKey> keys, string gameId)
    {
        m_Http = http; m_Keys = keys; m_GameId = gameId;
    }

    /// <summary>Public assets download from browser_download_url; private ones from the API URL with the token.</summary>
    public static DownloadSource SourceFor(GitHubAsset asset, string? token)
    {
        var url = token is null ? asset.BrowserDownloadUrl : asset.ApiUrl;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps
            || !(u.Host == "github.com" || u.Host == "api.github.com"))
            throw new IntegrityException($"Unexpected download address for {asset.Name}.");
        return new DownloadSource(u, token, OctetStream: token is not null);
    }

    public async Task<InstallPackage> LoadAsync(ReleaseInfo release, string channel, string? token, CancellationToken ct)
    {
        GitHubAsset Asset(string name) => release.Assets.FirstOrDefault(a => a.Name == name)
            ?? throw new IntegrityException($"Release {release.Tag} has no {name}; it can't be installed by the launcher.");

        var manifestBytes = await FetchSmallAsync(m_Http, SourceFor(Asset(ReleaseAssets.Manifest), token), MaxManifestBytes, ct).ConfigureAwait(false);
        var sigBytes = await FetchSmallAsync(m_Http, SourceFor(Asset(ReleaseAssets.ManifestSignature), token), MaxManifestBytes, ct).ConfigureAwait(false);

        ManifestSignature.Verify(manifestBytes, sigBytes, m_Keys);          // authenticity first
        var manifest = GameManifest.Parse(manifestBytes, m_GameId);           // then structure
        if (manifest.SemVer.CompareTo(release.Version) != 0)
            throw new IntegrityException($"Release {release.Tag} carries the manifest of version {manifest.Version}.");

        var assets = release.Assets.ToDictionary(a => a.Name, StringComparer.Ordinal);
        foreach (var p in manifest.Packs)
        {
            if (!assets.TryGetValue(p.Name, out var a)) throw new IntegrityException($"Release {release.Tag} is missing {p.Name}.");
            if (a.Size != p.Size) throw new IntegrityException($"{p.Name} on GitHub doesn't match the manifest's size.");
        }
        return new InstallPackage(manifest, manifestBytes, sigBytes, channel, p => SourceFor(assets[p.Name], token));
    }

    /// <summary>Downloads a small file (manifest, signature) into memory, refusing anything over <paramref name="max"/> bytes.</summary>
    internal static async Task<byte[]> FetchSmallAsync(HttpClient http, DownloadSource s, long max, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, s.Url);
        if (s.OctetStream) req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
        if (s.Token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.Token);
        if (s.Url.Scheme != Uri.UriSchemeHttps) throw new IntegrityException("Downloads must use HTTPS.");
        using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) throw new IntegrityException($"Couldn't download the release manifest ({(int)res.StatusCode}).");
        if (res.Content.Headers.ContentLength > max) throw new IntegrityException("The release manifest is too large.");
        await using var body = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        int n;
        while ((n = await body.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            ms.Write(buffer, 0, n);
            if (ms.Length > max) throw new IntegrityException("The release manifest is too large.");
        }
        return ms.ToArray();
    }
}
