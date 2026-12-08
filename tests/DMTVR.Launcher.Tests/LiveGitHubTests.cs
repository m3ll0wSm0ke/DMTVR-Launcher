using DMTVR.Launcher.Core.Config;
using DMTVR.Launcher.Core.Diagnostics;
using DMTVR.Launcher.Core.Releases;

namespace DMTVR.Launcher.Tests;

/// <summary>Runs only when DMTVR_LIVE_TESTS=1: talks to the real GitHub (end-to-end checks).</summary>
public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("DMTVR_LIVE_TESTS") != "1") Skip = "Live GitHub test: set DMTVR_LIVE_TESTS=1.";
    }
}

public class LiveGitHubTests
{
    static GitHubReleaseClient Client() => new(GitHubReleaseClient.CreateHttpClient("0.1.0-test"));

    [LiveFact]
    public async Task Public_stable_repository_is_reachable_without_sign_in()
    {
        using var dir = new TempDir();
        var s = new ReleaseService(Client(), dir.Path, new MemoryLog());
        var r = await s.CheckAsync("stable", new RepositoryRef("m3ll0wSm0ke", "DMTVR-Releases"), false, null, true, default);
        Assert.Equal(CheckSource.Network, r.Source);   // owner keeps it empty until a first public build
    }

    [LiveFact]
    public async Task Device_flow_is_enabled_for_the_configured_github_app()
    {
        // Asks GitHub for a sign-in code (never approved; it simply expires). Proves the client ID + device flow setting.
        var flow = new DMTVR.Launcher.Core.Auth.DeviceFlow(GitHubReleaseClient.CreateHttpClient("0.1.0-test"), "Iv23lixN6sgj0A6w6Ugw");
        var code = await flow.StartAsync(default);
        Assert.Matches("^[A-Z0-9]{4}-[A-Z0-9]{4}$", code.UserCode);
        Assert.StartsWith("https://github.com/login/device", code.VerificationUri);
    }

    [LiveFact]
    public async Task Private_playtest_repository_is_hidden_without_sign_in()
    {
        var r = await Client().GetReleasesAsync(new RepositoryRef("m3ll0wSm0ke", "DMTVR-Playtest"), null, null, default);
        Assert.Equal(FetchOutcome.NotFound, r.Outcome);
    }

    [LiveFact]
    public async Task Private_playtest_release_is_found_with_a_token_and_etag_saves_requests()
    {
        // The developer's own token, from the test environment only (DMTVR_LIVE_GITHUB_TOKEN); never stored or shipped.
        var token = Environment.GetEnvironmentVariable("DMTVR_LIVE_GITHUB_TOKEN");
        Assert.False(string.IsNullOrEmpty(token), "DMTVR_LIVE_GITHUB_TOKEN is needed for this test.");
        using var dir = new TempDir();
        var s = new ReleaseService(Client(), dir.Path, new MemoryLog());
        var repo = new RepositoryRef("m3ll0wSm0ke", "DMTVR-Playtest", RequiresSignIn: true);

        var first = await s.CheckAsync("playtest", repo, true, token, true, default);
        Assert.Equal(CheckSource.Network, first.Source);
        var latest = first.Latest!;
        Assert.Equal("v0.0.1-launchertest.1", latest.Tag);
        Assert.True(latest.IsPreRelease);
        Assert.True(latest.HasWindowsBuild);
        Assert.Equal(4096, latest.WindowsDownloadSize);
        Assert.Contains(ReleaseNotes.Parse(latest.Notes), n => n.Kind == NoteKind.Heading && n.Text == "Known issues");
        Assert.True(File.Exists(Path.Combine(dir.Path, "releases-playtest.json")));   // cached for the next start

        var second = await s.CheckAsync("playtest", repo, true, token, true, default);
        Assert.Equal(CheckSource.NotModified, second.Source);  // 304 via ETag: free against the rate limit
        Assert.Equal(latest.Version, second.Latest!.Version);

        var stableOnly = await s.CheckAsync("playtest-stable-view", repo, false, token, true, default);
        Assert.Null(stableOnly.Latest);                        // a stable channel never offers the test pre-release
    }
}
