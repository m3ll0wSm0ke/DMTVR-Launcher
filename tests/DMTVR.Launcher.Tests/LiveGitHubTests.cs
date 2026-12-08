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
        Assert.True(latest.Version >= DMTVR.Launcher.Core.Versioning.SemVersion.Parse("0.9.0"));
        Assert.True(latest.IsPreRelease);                      // playtest builds are published as pre-releases
        Assert.True(latest.HasWindowsBuild);
        Assert.True(latest.WindowsDownloadSize > 100_000_000);
        Assert.NotEmpty(ReleaseNotes.Parse(latest.Notes));
        Assert.True(File.Exists(Path.Combine(dir.Path, "releases-playtest.json")));   // cached for the next start

        var second = await s.CheckAsync("playtest", repo, true, token, true, default);
        Assert.Equal(CheckSource.NotModified, second.Source);  // 304 via ETag: free against the rate limit
        Assert.Equal(latest.Version, second.Latest!.Version);

        var stableOnly = await s.CheckAsync("playtest-stable-view", repo, false, token, true, default);
        Assert.Null(stableOnly.Latest);                        // a stable channel never offers playtest pre-releases
    }

    /// <summary>
    /// The whole pipeline against the real release: signed manifest from GitHub, every pack downloaded through the
    /// API with a token (private repo), every file verified, installed into a real folder (DMTVR_LIVE_INSTALL_DIR).
    /// </summary>
    [LiveFact]
    public async Task Full_install_of_the_latest_playtest_build_from_github()
    {
        var token = Environment.GetEnvironmentVariable("DMTVR_LIVE_GITHUB_TOKEN");
        var target = Environment.GetEnvironmentVariable("DMTVR_LIVE_INSTALL_DIR");
        Assert.False(string.IsNullOrEmpty(token) || string.IsNullOrEmpty(target), "Set DMTVR_LIVE_GITHUB_TOKEN and DMTVR_LIVE_INSTALL_DIR.");
        if (Directory.Exists(target)) Directory.Delete(target, recursive: true);

        var config = LauncherConfig.Load(File.OpenRead(ShippedConfigPath()));
        var http = GitHubReleaseClient.CreateHttpClient("0.1.0-test");
        using var cache = new TempDir();
        var check = await new ReleaseService(new GitHubReleaseClient(http), cache.Path, new MemoryLog())
            .CheckAsync("playtest", config.Channels["playtest"], true, token, true, default);
        var package = await new DMTVR.Launcher.Core.Install.ReleasePackageLoader(http, config.ManifestKeys, config.GameId)
            .LoadAsync(check.Latest!, "playtest", token, default);

        var downloads = GitHubReleaseClient.CreateHttpClient("0.1.0-test");
        downloads.Timeout = Timeout.InfiniteTimeSpan;
        var log = new MemoryLog();
        long lastReported = 0;
        await new DMTVR.Launcher.Core.Install.GameInstaller(new DMTVR.Launcher.Core.Install.FileDownloader(downloads), log)
            .InstallAsync(package, target!, new SyncProgress(p => lastReported = p.BytesDone), default);

        var state = DMTVR.Launcher.Core.Install.InstallDetector.Inspect(target, config);
        Assert.Equal(DMTVR.Launcher.Core.Install.InstallStatus.Installed, state.Status);
        Assert.Equal(check.Latest!.Version, state.Version);
        Assert.Equal(package.Manifest.DownloadSize, lastReported);
        foreach (var f in package.Manifest.Files.Where((_, i) => i % 25 == 0))   // spot-check hashes on disk
            Assert.Equal(f.Sha256, DMTVR.Launcher.Core.Manifest.PackBuilder.HashFile(Path.Combine(target!, f.Path)));
    }

    static string ShippedConfigPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DMTVR.Launcher.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DMTVR.Launcher.App", "launcher.config.json");
    }
}
