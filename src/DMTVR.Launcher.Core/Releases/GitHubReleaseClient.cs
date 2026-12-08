using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DMTVR.Launcher.Core.Config;

namespace DMTVR.Launcher.Core.Releases;

public enum FetchOutcome { Ok, NotModified, NotFound, Unauthorized, RateLimited, HttpError, NetworkError, Timeout, InvalidData }

public sealed record FetchResult(FetchOutcome Outcome, string? Json = null, string? ETag = null, DateTimeOffset? RetryAfter = null, string Message = "")
{
    public bool Success => Outcome is FetchOutcome.Ok or FetchOutcome.NotModified;
}

/// <summary>
/// Reads a repository's releases through the GitHub REST API. Unauthenticated for public repositories
/// (60 requests an hour per IP), so it always sends If-None-Match with the cached ETag.
/// </summary>
public sealed class GitHubReleaseClient
{
    public const string ApiBase = "https://api.github.com";
    readonly HttpClient m_Http;

    public GitHubReleaseClient(HttpClient http) { m_Http = http; }

    /// <summary>The launcher's one shared HttpClient: HTTPS only, sane timeouts, GitHub's required headers.</summary>
    public static HttpClient CreateHttpClient(string launcherVersion)
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DMTVR-Launcher", launcherVersion));
        http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return http;
    }

    public async Task<FetchResult> GetReleasesAsync(RepositoryRef repo, string? etag, string? token, CancellationToken ct)
    {
        var url = $"{ApiBase}/repos/{Uri.EscapeDataString(repo.Owner)}/{Uri.EscapeDataString(repo.Repo)}/releases?per_page=30";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        if (!string.IsNullOrEmpty(etag) && EntityTagHeaderValue.TryParse(etag, out var tag)) req.Headers.IfNoneMatch.Add(tag);
        if (!string.IsNullOrEmpty(token)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage res;
        try { res = await m_Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return new(FetchOutcome.Timeout, Message: "GitHub took too long to answer."); }
        catch (HttpRequestException e) { return new(FetchOutcome.NetworkError, Message: $"Couldn't reach GitHub ({e.HttpRequestError})."); }

        using (res)
        {
            var newTag = res.Headers.ETag?.ToString();
            switch (res.StatusCode)
            {
                case HttpStatusCode.NotModified:
                    return new(FetchOutcome.NotModified, ETag: newTag ?? etag);
                case HttpStatusCode.OK:
                    var json = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    if (json.Length > 8_000_000) return new(FetchOutcome.InvalidData, Message: "GitHub's answer was unexpectedly large.");
                    try { _ = Parse(json); }
                    catch (JsonException) { return new(FetchOutcome.InvalidData, Message: "GitHub's answer could not be read."); }
                    return new(FetchOutcome.Ok, json, newTag);
                case HttpStatusCode.NotFound:
                    return new(FetchOutcome.NotFound, Message: string.IsNullOrEmpty(token)
                        ? "Release repository not found (a private one needs sign-in)."
                        : $"Signed in, but the \"D.M.TVR Launcher\" GitHub App doesn't have access to {repo.Repo} yet. "
                          + $"The repository's owner: press Open GitHub app settings, then Configure next to D.M.TVR Launcher, and add {repo.Repo} "
                          + "under Repository access. Everyone else: ask the owner for access to the repository.");
                case HttpStatusCode.Unauthorized:
                    return new(FetchOutcome.Unauthorized, Message: "Your GitHub sign-in has expired.");
                case HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests when IsRateLimited(res, out var retry):
                    return new(FetchOutcome.RateLimited, RetryAfter: retry, Message: $"GitHub's hourly limit was reached; try again after {retry.ToLocalTime():t}.");
                default:
                    return new(FetchOutcome.HttpError, Message: $"GitHub answered {(int)res.StatusCode} {res.ReasonPhrase}.");
            }
        }
    }

    static bool IsRateLimited(HttpResponseMessage res, out DateTimeOffset retry)
    {
        retry = DateTimeOffset.UtcNow.AddMinutes(1);
        if (res.Headers.RetryAfter?.Delta is { } d) { retry = DateTimeOffset.UtcNow + d; return true; }
        if (res.Headers.TryGetValues("x-ratelimit-remaining", out var rem) && rem.FirstOrDefault() == "0")
        {
            if (res.Headers.TryGetValues("x-ratelimit-reset", out var reset) && long.TryParse(reset.FirstOrDefault(), out var epoch))
                retry = DateTimeOffset.FromUnixTimeSeconds(epoch);
            return true;
        }
        return res.StatusCode == HttpStatusCode.TooManyRequests;
    }

    public static List<GitHubRelease> Parse(string json) =>
        JsonSerializer.Deserialize<List<GitHubRelease>>(json) ?? throw new JsonException("Not a release list.");
}
