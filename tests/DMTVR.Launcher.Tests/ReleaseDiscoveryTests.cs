using System.Net;
using System.Net.Http.Headers;
using DMTVR.Launcher.Core.Config;
using DMTVR.Launcher.Core.Diagnostics;
using DMTVR.Launcher.Core.Releases;

namespace DMTVR.Launcher.Tests;

public class ReleaseSelectorTests
{
    static List<GitHubRelease> R(params string[] json) => GitHubReleaseClient.Parse(Json.List(json));

    [Fact]
    public void Picks_the_highest_version_not_the_newest_date_and_skips_drafts()
    {
        var latest = ReleaseSelector.Latest(R(
            Json.Release("v0.9.0"), Json.Release("v0.10.0"), Json.Release("v0.11.0", draft: true), Json.Release("v0.2.0")), false);
        Assert.Equal("0.10.0", latest!.Version.ToString());
    }

    [Fact]
    public void Prereleases_only_on_channels_that_want_them()
    {
        var list = R(Json.Release("v1.0.0"), Json.Release("v1.1.0-playtest.1", pre: true), Json.Release("v1.2.0-beta"));
        Assert.Equal("1.0.0", ReleaseSelector.Latest(list, false)!.Version.ToString());   // unflagged "-beta" tag still skipped
        Assert.Equal("1.2.0-beta", ReleaseSelector.Latest(list, true)!.Version.ToString());
    }

    [Fact]
    public void Non_version_tags_and_unsafe_asset_names_are_ignored()
    {
        var list = R(Json.Release("open-neighbourhood"), Json.Release("v0.9.0", assets: new[] { ("dmtvr-manifest.json", 2000L), ("../evil.zip", 1L), ("win64-pack-000.zip", 500L) }));
        var latest = ReleaseSelector.Latest(list, false)!;
        Assert.Equal("v0.9.0", latest.Tag);
        Assert.DoesNotContain(latest.Assets, a => a.Name.Contains(".."));
        Assert.True(latest.HasWindowsBuild);
        Assert.Equal(500, latest.WindowsDownloadSize);
    }

    [Fact]
    public void Empty_or_unusable_lists_have_no_latest()
    {
        Assert.Null(ReleaseSelector.Latest(R(), false));
        Assert.Null(ReleaseSelector.Latest(R(Json.Release("v1.0.0", draft: true), Json.Release("nightly")), true));
    }
}

public class GitHubReleaseClientTests
{
    static readonly RepositoryRef Repo = new("m3ll0wSm0ke", "DMTVR-Releases");

    [Fact]
    public async Task Sends_githubs_headers_and_reads_releases()
    {
        var fake = new FakeHttp().Then(HttpStatusCode.OK, Json.List(Json.Release("v1.0.0")), r => r.Headers.ETag = new EntityTagHeaderValue("\"abc\""));
        var r = await new GitHubReleaseClient(fake.Client()).GetReleasesAsync(Repo, "\"old\"", null, default);
        Assert.Equal(FetchOutcome.Ok, r.Outcome);
        Assert.Equal("\"abc\"", r.ETag);
        var req = fake.Requests[0];
        Assert.Equal("https://api.github.com/repos/m3ll0wSm0ke/DMTVR-Releases/releases?per_page=30", req.RequestUri!.ToString());
        Assert.Contains("\"old\"", req.Headers.IfNoneMatch.ToString());
        Assert.Null(req.Headers.Authorization);
        Assert.Contains("application/vnd.github+json", req.Headers.Accept.ToString());
    }

    [Fact]
    public async Task Token_is_sent_only_when_given()
    {
        var fake = new FakeHttp().Then(HttpStatusCode.OK, "[]");
        await new GitHubReleaseClient(fake.Client()).GetReleasesAsync(Repo, null, "ghu_x", default);
        Assert.Equal("Bearer ghu_x", fake.Requests[0].Headers.Authorization!.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.NotModified, FetchOutcome.NotModified)]
    [InlineData(HttpStatusCode.NotFound, FetchOutcome.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized, FetchOutcome.Unauthorized)]
    [InlineData(HttpStatusCode.InternalServerError, FetchOutcome.HttpError)]
    [InlineData(HttpStatusCode.TooManyRequests, FetchOutcome.RateLimited)]
    public async Task Maps_http_answers(HttpStatusCode code, FetchOutcome expected)
    {
        var fake = new FakeHttp().Then(code);
        Assert.Equal(expected, (await new GitHubReleaseClient(fake.Client()).GetReleasesAsync(Repo, null, null, default)).Outcome);
    }

    [Fact]
    public async Task Rate_limit_reads_the_reset_time()
    {
        var reset = DateTimeOffset.UtcNow.AddMinutes(37);
        var fake = new FakeHttp().Then(HttpStatusCode.Forbidden, "{}", r =>
        {
            r.Headers.Add("x-ratelimit-remaining", "0");
            r.Headers.Add("x-ratelimit-reset", reset.ToUnixTimeSeconds().ToString());
        });
        var r = await new GitHubReleaseClient(fake.Client()).GetReleasesAsync(Repo, null, null, default);
        Assert.Equal(FetchOutcome.RateLimited, r.Outcome);
        Assert.Equal(reset.ToUnixTimeSeconds(), r.RetryAfter!.Value.ToUnixTimeSeconds());
    }

    [Fact]
    public async Task Forbidden_without_rate_limit_is_an_http_error()
    {
        var fake = new FakeHttp().Then(HttpStatusCode.Forbidden, "{}");
        Assert.Equal(FetchOutcome.HttpError, (await new GitHubReleaseClient(fake.Client()).GetReleasesAsync(Repo, null, null, default)).Outcome);
    }

    [Fact]
    public async Task Garbage_network_and_timeouts_are_reported_not_thrown()
    {
        var c1 = new FakeHttp().Then(HttpStatusCode.OK, "<html>not json</html>");
        Assert.Equal(FetchOutcome.InvalidData, (await new GitHubReleaseClient(c1.Client()).GetReleasesAsync(Repo, null, null, default)).Outcome);
        var c2 = new FakeHttp().Then(_ => throw new HttpRequestException(HttpRequestError.NameResolutionError, "no dns"));
        Assert.Equal(FetchOutcome.NetworkError, (await new GitHubReleaseClient(c2.Client()).GetReleasesAsync(Repo, null, null, default)).Outcome);
        var c3 = new FakeHttp().Then(_ => throw new TaskCanceledException("timeout"));
        Assert.Equal(FetchOutcome.Timeout, (await new GitHubReleaseClient(c3.Client()).GetReleasesAsync(Repo, null, null, default)).Outcome);
    }
}

public class ReleaseServiceTests
{
    static readonly RepositoryRef Repo = new("o", "r");
    DateTimeOffset m_Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    ReleaseService Service(FakeHttp fake, TempDir dir) => new(new GitHubReleaseClient(fake.Client()), dir.Path, new MemoryLog(), () => m_Now);

    static FakeHttp Ok(FakeHttp f, string tag, string etag = "\"e1\"") =>
        f.Then(HttpStatusCode.OK, Json.List(Json.Release(tag)), r => r.Headers.ETag = new EntityTagHeaderValue(etag));

    [Fact]
    public async Task Automatic_checks_reuse_a_fresh_cache_without_calling_github()
    {
        using var dir = new TempDir();
        var fake = Ok(new FakeHttp(), "v1.0.0");
        var s = Service(fake, dir);
        Assert.Equal(CheckSource.Network, (await s.CheckAsync("stable", Repo, false, null, false, default)).Source);
        m_Now = m_Now.AddMinutes(5);
        var second = await s.CheckAsync("stable", Repo, false, null, false, default);
        Assert.Equal(CheckSource.Cache, second.Source);
        Assert.Equal("1.0.0", second.Latest!.Version.ToString());
        Assert.Single(fake.Requests);
    }

    [Fact]
    public async Task Manual_check_asks_again_with_the_etag_and_handles_not_modified()
    {
        using var dir = new TempDir();
        var fake = Ok(new FakeHttp(), "v1.0.0").Then(HttpStatusCode.NotModified);
        var s = Service(fake, dir);
        await s.CheckAsync("stable", Repo, false, null, false, default);
        var again = await s.CheckAsync("stable", Repo, false, null, force: true, default);
        Assert.Equal(CheckSource.NotModified, again.Source);
        Assert.Equal("1.0.0", again.Latest!.Version.ToString());
        Assert.Contains("\"e1\"", fake.Requests[1].Headers.IfNoneMatch.ToString());
    }

    [Fact]
    public async Task New_release_is_seen_after_the_interval()
    {
        using var dir = new TempDir();
        var fake = Ok(Ok(new FakeHttp(), "v1.0.0"), "v1.1.0", "\"e2\"");
        var s = Service(fake, dir);
        await s.CheckAsync("stable", Repo, false, null, false, default);
        m_Now += ReleaseService.AutoCheckInterval + TimeSpan.FromSeconds(1);
        Assert.Equal("1.1.0", (await s.CheckAsync("stable", Repo, false, null, false, default)).Latest!.Version.ToString());
    }

    [Fact]
    public async Task Offline_falls_back_to_the_last_known_answer()
    {
        using var dir = new TempDir();
        var fake = Ok(new FakeHttp(), "v1.0.0").Then(_ => throw new HttpRequestException("offline"));
        var s = Service(fake, dir);
        await s.CheckAsync("stable", Repo, false, null, false, default);
        var offline = await s.CheckAsync("stable", Repo, false, null, true, default);
        Assert.Equal(CheckSource.StaleCache, offline.Source);
        Assert.Equal(FetchOutcome.NetworkError, offline.Problem);
        Assert.Equal("1.0.0", offline.Latest!.Version.ToString());
    }

    [Fact]
    public async Task First_check_offline_fails_cleanly()
    {
        using var dir = new TempDir();
        var r = await Service(new FakeHttp().Then(_ => throw new HttpRequestException("offline")), dir).CheckAsync("stable", Repo, false, null, false, default);
        Assert.True(r.Failed);
        Assert.Null(r.Latest);
    }

    [Fact]
    public async Task Rate_limit_is_remembered_and_github_is_left_alone_until_reset()
    {
        using var dir = new TempDir();
        var fake = Ok(new FakeHttp(), "v1.0.0").Then(HttpStatusCode.TooManyRequests, "", r => r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(30)));
        var s = Service(fake, dir);
        await s.CheckAsync("stable", Repo, false, null, false, default);
        await s.CheckAsync("stable", Repo, false, null, true, default);        // gets the 429
        var third = await s.CheckAsync("stable", Repo, false, null, true, default);
        Assert.Equal(FetchOutcome.RateLimited, third.Problem);
        Assert.Equal(2, fake.Requests.Count);                                 // no third request
    }

    [Fact]
    public async Task A_damaged_cache_is_ignored()
    {
        using var dir = new TempDir();
        dir.File("releases-stable.json", "{broken");
        var fake = Ok(new FakeHttp(), "v2.0.0");
        var r = await Service(fake, dir).CheckAsync("stable", Repo, false, null, false, default);
        Assert.Equal(CheckSource.Network, r.Source);
        Assert.Null(fake.Requests[0].Headers.IfNoneMatch.FirstOrDefault());
    }
}

public class ReleaseNotesTests
{
    [Fact]
    public void Markdown_becomes_plain_display_lines()
    {
        var notes = ReleaseNotes.Parse("## New features\n- **Map** shows [420 Blaze Ave](https://x)\n- Skate tricks\n\nSome text\nmore text\n\n<img src=x>\n### Fixes\n1. No invisible walls\n---\n```\ncode\n```");
        Assert.Equal(new NoteLine(NoteKind.Heading, "New features"), notes[0]);
        Assert.Equal(new NoteLine(NoteKind.Bullet, "Map shows 420 Blaze Ave"), notes[1]);
        Assert.Equal(new NoteLine(NoteKind.Paragraph, "Some text more text"), notes[3]);
        Assert.Contains(new NoteLine(NoteKind.Bullet, "No invisible walls"), notes);
        Assert.DoesNotContain(notes, n => n.Text.Contains('<') || n.Text.Contains("](") || n.Text.Contains("**"));
    }

    [Fact]
    public void Empty_notes_are_empty() => Assert.Empty(ReleaseNotes.Parse(null));
}
