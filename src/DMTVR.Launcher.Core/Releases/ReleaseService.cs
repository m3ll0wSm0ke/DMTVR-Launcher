using System.Text.Json;
using DMTVR.Launcher.Core.Config;
using DMTVR.Launcher.Core.Diagnostics;

namespace DMTVR.Launcher.Core.Releases;

public enum CheckSource { Network, NotModified, Cache, StaleCache, None }

/// <summary>The answer to "what is the newest release on this channel?"</summary>
public sealed record ReleaseCheck(
    string Channel,
    ReleaseInfo? Latest,
    CheckSource Source,
    DateTimeOffset? CheckedUtc,
    FetchOutcome? Problem = null,
    string ProblemMessage = "",
    IReadOnlyList<ReleaseInfo>? All = null)
{
    public bool Failed => Source == CheckSource.None;
    /// <summary>Every offerable release on the channel, newest first (repair looks up the installed version here).</summary>
    public IReadOnlyList<ReleaseInfo> Releases => All ?? (Latest is null ? Array.Empty<ReleaseInfo>() : new[] { Latest });
    public ReleaseInfo? Find(Versioning.SemVersion v) => Releases.FirstOrDefault(r => r.Version.CompareTo(v) == 0);
}

/// <summary>Release checks with a small on-disk cache, so the launcher stays far below GitHub's API limits.</summary>
public sealed class ReleaseService
{
    /// <summary>An automatic check reuses the cached answer if it is younger than this.</summary>
    public static readonly TimeSpan AutoCheckInterval = TimeSpan.FromMinutes(10);

    readonly GitHubReleaseClient m_Client;
    readonly string m_CacheFolder;
    readonly ILog m_Log;
    readonly Func<DateTimeOffset> m_Now;

    public ReleaseService(GitHubReleaseClient client, string cacheFolder, ILog log, Func<DateTimeOffset>? now = null)
    {
        m_Client = client; m_CacheFolder = cacheFolder; m_Log = log; m_Now = now ?? (() => DateTimeOffset.UtcNow);
    }

    sealed record CacheEntry(string? ETag, DateTimeOffset FetchedUtc, string Json, DateTimeOffset? RetryAfter);

    string CacheFile(string channel) => Path.Combine(m_CacheFolder, $"releases-{channel}.json");

    CacheEntry? ReadCache(string channel)
    {
        try
        {
            var f = CacheFile(channel);
            if (!File.Exists(f)) return null;
            var e = JsonSerializer.Deserialize<CacheEntry>(File.ReadAllText(f));
            if (e is null) return null;
            GitHubReleaseClient.Parse(e.Json);   // never trust a damaged cache
            return e;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            m_Log.Warn($"Release cache for {channel} ignored ({ex.Message}).");
            return null;
        }
    }

    void WriteCache(string channel, CacheEntry e)
    {
        try
        {
            Directory.CreateDirectory(m_CacheFolder);
            var tmp = CacheFile(channel) + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(e));
            File.Move(tmp, CacheFile(channel), overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            m_Log.Warn($"Could not save the release cache ({ex.Message}).");
        }
    }

    /// <param name="force">A manual "Check for updates": always asks GitHub (still with the ETag, which is free when nothing changed).</param>
    public async Task<ReleaseCheck> CheckAsync(string channel, RepositoryRef repo, bool includePreReleases, string? token, bool force, CancellationToken ct)
    {
        var cache = ReadCache(channel);
        var now = m_Now();
        ReleaseCheck FromCache(CacheEntry c, CheckSource src, FetchOutcome? problem = null, string msg = "")
        {
            var all = ReleaseSelector.Offerable(GitHubReleaseClient.Parse(c.Json), includePreReleases);
            return new(channel, all.FirstOrDefault(), src, c.FetchedUtc, problem, msg, all);
        }

        if (cache is not null && cache.RetryAfter is { } wait && wait > now)
            return FromCache(cache, CheckSource.StaleCache, FetchOutcome.RateLimited, $"GitHub's hourly limit was reached; next check after {wait.ToLocalTime():t}.");
        if (!force && cache is not null && now - cache.FetchedUtc < AutoCheckInterval)
            return FromCache(cache, CheckSource.Cache);

        var r = await m_Client.GetReleasesAsync(repo, cache?.ETag, token, ct).ConfigureAwait(false);
        switch (r.Outcome)
        {
            case FetchOutcome.Ok:
                var fresh = new CacheEntry(r.ETag, now, r.Json!, null);
                WriteCache(channel, fresh);
                m_Log.Info($"Releases for {channel} fetched from GitHub ({repo.Owner}/{repo.Repo}).");
                return FromCache(fresh, CheckSource.Network);
            case FetchOutcome.NotModified when cache is not null:
                var touched = cache with { FetchedUtc = now, RetryAfter = null, ETag = r.ETag ?? cache.ETag };
                WriteCache(channel, touched);
                return FromCache(touched, CheckSource.NotModified);
            case FetchOutcome.RateLimited when cache is not null:
                WriteCache(channel, cache with { RetryAfter = r.RetryAfter });
                break;
        }

        m_Log.Warn($"Release check for {channel} failed: {r.Outcome} {r.Message}");
        return cache is not null
            ? FromCache(cache, CheckSource.StaleCache, r.Outcome, r.Message)
            : new ReleaseCheck(channel, null, CheckSource.None, null, r.Outcome, r.Message);
    }
}
