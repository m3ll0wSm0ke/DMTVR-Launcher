using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using DMTVR.Launcher.Core.Config;
using DMTVR.Launcher.Core.Diagnostics;
using DMTVR.Launcher.Core.Game;
using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.Manifest;
using DMTVR.Launcher.Core.Releases;
using DMTVR.Launcher.Core.SelfUpdate;
using DMTVR.Launcher.Core.Versioning;

namespace DMTVR.Launcher.Tests;

/// <summary>End-to-end tests against real GitHub releases. Run with DMTVR_E2E=1 and DMTVR_LIVE_GITHUB_TOKEN.</summary>
public sealed class E2EFactAttribute : FactAttribute
{
    public E2EFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("DMTVR_E2E") != "1") Skip = "End-to-end GitHub test: set DMTVR_E2E=1 and DMTVR_LIVE_GITHUB_TOKEN.";
    }
}

/// <summary>
/// Publishes small synthetic D.M.TVR builds to the private test repo m3ll0wSm0ke/DMTVR-LauncherTest (recreated on every
/// run, signed with a key made for this run only), including deliberately broken releases, then lets each test use
/// the real GitHub API and real downloads. Not the game: the "game exe" is a copy of Windows' PING.EXE so that "the game
/// is running" is a real process.
/// </summary>
public sealed class GitHubE2E : IAsyncLifetime
{
    public const string Owner = "m3ll0wSm0ke", Name = "DMTVR-LauncherTest";
    public static string Repo => $"{Owner}/{Name}";
    public RepositoryRef RepoRef { get; } = new(Owner, Name, RequiresSignIn: true);
    public string Token { get; } = Environment.GetEnvironmentVariable("DMTVR_LIVE_GITHUB_TOKEN") ?? "";
    public ECDsa Key { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public TrustedKey Trusted => new("e2e", Convert.ToBase64String(Key.ExportSubjectPublicKeyInfo()));
    public TempDir Dir { get; } = new();
    public Dictionary<string, ReleaseInfo> Releases { get; } = new();
    public string Build => Path.Combine(Dir.Path, "build");
    public string V1Snap = "", V2Snap = "";
    public static readonly string[] Protected = { "Saves/", "Logs/" };

    public async Task InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("DMTVR_E2E") != "1") return;
        Assert.False(string.IsNullOrEmpty(Token), "DMTVR_LIVE_GITHUB_TOKEN is needed.");

        foreach (var tag in Gh($"release list --repo {Repo} --limit 100 --json tagName --jq .[].tagName").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            Gh($"release delete {tag} --repo {Repo} --yes --cleanup-tag");

        MakeBuild();
        V1Snap = Snapshot("v1");
        Publish("1.0.0", Pack("1.0.0"), pre: false);

        Put("UnityPlayer.dll", 3_000_000, 20);                       // changed
        Put("DMTVR_Data/Managed/NewFeature.dll", 400_000, 21);       // added
        File.Delete(Path.Combine(Build, "MonoBleedingEdge/etc/config"));   // removed
        V2Snap = Snapshot("v2");
        Publish("1.1.0", Pack("1.1.0"), pre: false);

        // Broken releases (pre-releases, so the stable view still says 1.1.0 is newest).
        var corrupt = Pack("1.2.0-corrupt");                          // a pack replaced after signing, same size
        var victim = Directory.GetFiles(corrupt, "win64-pack-*.zip").OrderByDescending(f => new FileInfo(f).Length).First();
        var bytes = File.ReadAllBytes(victim); bytes[bytes.Length / 2] ^= 0xFF; File.WriteAllBytes(victim, bytes);
        Publish("1.2.0-corrupt", corrupt, pre: true);

        var badHash = Pack("1.3.0-badhash");                          // packs fine, but the signed list has a wrong file checksum
        var m = GameManifest.Parse(File.ReadAllBytes(Path.Combine(badHash, ReleaseAssets.Manifest)), "dmtvr");
        var files = m.Files.ToArray();
        int i = Array.FindIndex(files, f => f.Path == "UnityPlayer.dll");
        files[i] = files[i] with { Sha256 = new string('a', 64) };
        WriteSigned(badHash, m with { Files = files }, Key);
        Publish("1.3.0-badhash", badHash, pre: true);

        var badSig = Pack("1.4.0-badsig");                            // signed by someone else's key
        using (var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256))
            WriteSigned(badSig, GameManifest.Parse(File.ReadAllBytes(Path.Combine(badSig, ReleaseAssets.Manifest)), "dmtvr"), stranger);
        Publish("1.4.0-badsig", badSig, pre: true);

        var missing = Pack("1.5.0-missing");                          // one pack never uploaded
        File.Delete(Directory.GetFiles(missing, "win64-pack-*.zip").Last());
        Publish("1.5.0-missing", missing, pre: true);

        // A launcher release for the self-update test.
        var launcherDir = Path.Combine(Dir.Path, "launcher");
        Directory.CreateDirectory(launcherDir);
        var exe = Path.Combine(launcherDir, LauncherAssets.Exe);
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe);
        var lm = new LauncherManifest { Version = "9.9.9-launcher", Size = new FileInfo(exe).Length, Sha256 = PackBuilder.HashFile(exe), Created = DateTimeOffset.UtcNow };
        File.WriteAllBytes(Path.Combine(launcherDir, LauncherAssets.Manifest), lm.ToBytes());
        File.WriteAllBytes(Path.Combine(launcherDir, LauncherAssets.ManifestSignature), ManifestSignature.Sign(lm.ToBytes(), Key, "e2e"));
        Publish("9.9.9-launcher", launcherDir, pre: true);

        var client = new GitHubReleaseClient(GitHubReleaseClient.CreateHttpClient("e2e"));
        var r = await client.GetReleasesAsync(new RepositoryRef(Owner, Name, true), null, Token, default);
        Assert.Equal(FetchOutcome.Ok, r.Outcome);
        foreach (var rel in ReleaseSelector.Offerable(GitHubReleaseClient.Parse(r.Json!), includePreReleases: true)) Releases[rel.Tag] = rel;
        Assert.Equal(7, Releases.Count);
    }

    public Task DisposeAsync() { Key.Dispose(); Dir.Dispose(); return Task.CompletedTask; }

    void MakeBuild()
    {
        Directory.CreateDirectory(Build);
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), Path.Combine(Build, "DMTVR.exe"));
        Put("UnityPlayer.dll", 3_000_000, 1);
        Put("DMTVR_Data/globalgamemanagers", 120_000, 2);
        Put("DMTVR_Data/resources.assets", 12_000_000, 3);
        Put("DMTVR_Data/Managed/Assembly.dll", 1_000_000, 4);
        Put("MonoBleedingEdge/etc/config", 10_000, 5);
        Put("Saves/should-never-ship.json", 100, 6);
    }

    void Put(string rel, int size, int seed)
    {
        var p = Path.Combine(Build, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        var b = new byte[size];
        new Random(seed).NextBytes(b);
        File.WriteAllBytes(p, b);
    }

    string Snapshot(string name)
    {
        var dest = Path.Combine(Dir.Path, "snap-" + name);
        foreach (var f in Directory.GetFiles(Build, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(Build, f);
            if (rel.StartsWith("Saves")) continue;
            var t = Path.Combine(dest, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(t)!);
            File.Copy(f, t);
        }
        return dest;
    }

    string Pack(string version)
    {
        var outDir = Path.Combine(Dir.Path, "out-" + version);
        var m = PackBuilder.Build(Build, outDir, new PackBuilder.Options("dmtvr", version, "e2e", "DMTVR.exe", Protected, 6_000_000));
        WriteSigned(outDir, m, Key);
        return outDir;
    }

    static void WriteSigned(string dir, GameManifest m, ECDsa key)
    {
        File.WriteAllBytes(Path.Combine(dir, ReleaseAssets.Manifest), m.ToBytes());
        File.WriteAllBytes(Path.Combine(dir, ReleaseAssets.ManifestSignature), ManifestSignature.Sign(m.ToBytes(), key, "e2e"));
    }

    static void Publish(string version, string dir, bool pre)
    {
        var files = string.Join(' ', Directory.GetFiles(dir).Select(f => $"\"{f}\""));
        Gh($"release create v{version} --repo {Repo} --title \"E2E test {version}\" --notes \"Synthetic test build for the launcher's end-to-end tests. Not the game.\" {(pre ? "--prerelease" : "")} {files}");
    }

    static string Gh(string args)
    {
        var psi = new ProcessStartInfo("gh", args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException($"gh {args.Split(' ')[0]} failed: {stderr}");
        return stdout;
    }

    // ---- helpers for the tests ----
    public HttpClient Http() => GitHubReleaseClient.CreateHttpClient("e2e");

    public Task<InstallPackage> Load(string tag) =>
        new ReleasePackageLoader(Http(), new[] { Trusted }, "dmtvr").LoadAsync(Releases[tag], "e2e", Token, default);

    public GameInstaller Installer(Func<long>? limit = null)
    {
        var http = GitHubReleaseClient.CreateHttpClient("e2e");
        http.Timeout = Timeout.InfiniteTimeSpan;
        return new(new FileDownloader(http) { MaxBytesPerSecond = limit }, new MemoryLog(), new[] { Trusted });
    }

    public string NewInstallDir() => Path.Combine(Dir.Path, "installs", Guid.NewGuid().ToString("N")[..8], "D.M.TVR");

    public static LauncherConfig Config() => InstallDetectorTests.Config() with { ProtectedPaths = Protected };
}

public class EndToEndTests(GitHubE2E gh) : IClassFixture<GitHubE2E>
{
    static void AssertSame(string snapshot, string install)
    {
        foreach (var f in Directory.GetFiles(snapshot, "*", SearchOption.AllDirectories))
            Assert.Equal(File.ReadAllBytes(f), File.ReadAllBytes(Path.Combine(install, Path.GetRelativePath(snapshot, f))));
        foreach (var f in Directory.GetFiles(install, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(install, f).Replace('\\', '/');
            if (rel.StartsWith(".dmtvr") || rel.StartsWith("Saves/")) continue;
            Assert.True(File.Exists(Path.Combine(snapshot, rel)), $"{rel} should not be there");
        }
    }

    static InstallStatus Status(string dir) => InstallDetector.Inspect(dir, GitHubE2E.Config()).Status;

    async Task<string> Installed(string tag)
    {
        var dir = gh.NewInstallDir();
        await gh.Installer().InstallAsync(await gh.Load(tag), dir, null, default);
        return dir;
    }

    [E2EFact] // 2 + 3: first-time install from GitHub; the launcher recognises its install, and adopts a hand-unzipped one
    public async Task E02_E03_first_install_and_existing_game_detection()
    {
        var dir = await Installed("v1.0.0");
        AssertSame(gh.V1Snap, dir);
        Assert.False(File.Exists(Path.Combine(dir, "Saves", "should-never-ship.json")));
        Assert.Equal(InstallStatus.Installed, Status(dir));

        var byHand = gh.NewInstallDir();
        foreach (var f in Directory.GetFiles(gh.V1Snap, "*", SearchOption.AllDirectories))
        {
            var t = Path.Combine(byHand, Path.GetRelativePath(gh.V1Snap, f));
            Directory.CreateDirectory(Path.GetDirectoryName(t)!);
            File.Copy(f, t);
        }
        Assert.Equal(InstallStatus.Unmanaged, Status(byHand));
        var pkg = await gh.Load("v1.0.0");
        Assert.Empty(await gh.Installer().VerifyAsync(pkg.Manifest, byHand, null, default));
        gh.Installer().Adopt(pkg, byHand);
        Assert.Equal(InstallStatus.Installed, Status(byHand));
    }

    [E2EFact] // 4 + 5: no update when current; an update when a newer stable release exists; test builds never offered to stable
    public async Task E04_E05_update_detection_on_the_real_release_list()
    {
        using var cache = new TempDir();
        var service = new ReleaseService(new GitHubReleaseClient(gh.Http()), cache.Path, new MemoryLog());
        var stable = await service.CheckAsync("stable", gh.RepoRef, includePreReleases: false, gh.Token, force: true, default);
        Assert.Equal(CheckSource.Network, stable.Source);
        Assert.Equal("1.1.0", stable.Latest!.Version.ToString());               // the broken pre-releases are not offered
        Assert.True(stable.Latest.Version > SemVersion.Parse("1.0.0"));          // installed 1.0.0: update available
        Assert.False(stable.Latest.Version > SemVersion.Parse("1.1.0"));         // installed 1.1.0: up to date
        var beta = await service.CheckAsync("beta", gh.RepoRef, includePreReleases: true, gh.Token, force: true, default);
        Assert.Equal("9.9.9-launcher", beta.Latest!.Version.ToString());         // the beta view does see pre-releases
    }

    [E2EFact] // 6 + 17: real update fetching only changed packs, then rollback, then forward again
    public async Task E06_E17_update_then_rollback_then_update_again()
    {
        var dir = await Installed("v1.0.0");
        Directory.CreateDirectory(Path.Combine(dir, "Saves"));
        File.WriteAllText(Path.Combine(dir, "Saves", "slot.json"), "my save");
        var pkg = await gh.Load("v1.1.0");
        var plan = gh.Installer().PlanUpdate(pkg, dir);
        Assert.True(plan.Packs.Count < pkg.Manifest.Packs.Count, $"{plan.Packs.Count} of {pkg.Manifest.Packs.Count} packs");

        await gh.Installer().UpdateAsync(pkg, dir, null, default);
        AssertSame(gh.V2Snap, dir);
        Assert.Equal("1.1.0", InstallDetector.Inspect(dir, GitHubE2E.Config()).Record!.Version);

        Assert.Equal("1.0.0", gh.Installer().Rollback(dir));
        AssertSame(gh.V1Snap, dir);
        Assert.Equal("my save", File.ReadAllText(Path.Combine(dir, "Saves", "slot.json")));

        await gh.Installer().UpdateAsync(await gh.Load("v1.1.0"), dir, null, default);
        AssertSame(gh.V2Snap, dir);
    }

    [E2EFact] // 7: a pack that isn't on GitHub, and a download GitHub refuses
    public async Task E07_failed_downloads_are_reported_and_install_nothing()
    {
        var e = await Assert.ThrowsAsync<IntegrityException>(() => gh.Load("v1.5.0-missing"));
        Assert.Contains("missing", e.Message);

        var dl = new FileDownloader(gh.Http(), (_, _) => Task.CompletedTask);
        using var dir = new TempDir();
        var gone = new DownloadSource(new Uri($"https://api.github.com/repos/{GitHubE2E.Repo}/releases/assets/1"), gh.Token, OctetStream: true);
        var refused = await Assert.ThrowsAsync<IntegrityException>(() => dl.DownloadAsync(gone, Path.Combine(dir.Path, "x.zip"), 10, new string('0', 64), _ => { }, default));
        Assert.Contains("refused", refused.Message);
        Assert.Empty(Directory.GetFiles(dir.Path));
    }

    [E2EFact] // 8 + 19: download interrupted part-way (launcher closed), then a new session carries on with a Range request
    public async Task E08_E19_interrupted_download_resumes_in_a_new_session()
    {
        var dir = gh.NewInstallDir();
        var pkg = await gh.Load("v1.0.0");
        using (var cts = new CancellationTokenSource())
        {
            var p = new SyncProgress(x => { if (x.Stage == InstallStage.Downloading && x.BytesDone > 4_000_000) cts.Cancel(); });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => gh.Installer(() => 3_000_000).InstallAsync(pkg, dir, p, cts.Token));
        }
        Assert.False(Directory.Exists(dir));
        Assert.True(GameInstaller.HasSavedWork(dir, "1.0.0"));

        long first = -1;
        var resumed = new SyncProgress(x => { if (first < 0 && x.Stage == InstallStage.Downloading) first = x.BytesDone; });
        await gh.Installer().InstallAsync(await gh.Load("v1.0.0"), dir, resumed, default);   // "the launcher's next start"
        Assert.True(first >= 4_000_000, $"resumed at {first} bytes");
        AssertSame(gh.V1Snap, dir);
    }

    [E2EFact] // 19 (power cut): an update interrupted while files are being swapped is finished by the next start
    public async Task E19_update_interrupted_mid_swap_is_finished_on_next_start()
    {
        var dir = await Installed("v1.0.0");
        var dying = gh.Installer();
        dying.CrashAfterMoves = 3;
        var pkg = await gh.Load("v1.1.0");
        await Assert.ThrowsAsync<IOException>(() => dying.UpdateAsync(pkg, dir, null, default));
        Assert.NotNull(gh.Installer().Recover(dir));
        AssertSame(gh.V2Snap, dir);
    }

    [E2EFact] // 9: archive damaged on GitHub after signing
    public async Task E09_corrupted_archive_is_caught_and_nothing_is_installed()
    {
        var dir = gh.NewInstallDir();
        var e = await Assert.ThrowsAsync<IntegrityException>(async () => await gh.Installer().InstallAsync(await gh.Load("v1.2.0-corrupt"), dir, null, default));
        Assert.Contains("checksum", e.Message);
        Assert.False(Directory.Exists(dir));
    }

    [E2EFact] // 10: a file whose checksum doesn't match the signed list
    public async Task E10_invalid_file_checksum_stops_the_install()
    {
        var dir = gh.NewInstallDir();
        var e = await Assert.ThrowsAsync<IntegrityException>(async () => await gh.Installer().InstallAsync(await gh.Load("v1.3.0-badhash"), dir, null, default));
        Assert.Contains("UnityPlayer.dll failed its checksum", e.Message);
        Assert.False(Directory.Exists(dir));
    }

    [E2EFact] // 11: a release signed with a key the launcher doesn't trust
    public async Task E11_invalid_signature_is_refused_before_any_download()
    {
        var e = await Assert.ThrowsAsync<InvalidDataException>(() => gh.Load("v1.4.0-badsig"));
        Assert.Contains("signature", e.Message, StringComparison.OrdinalIgnoreCase);
    }

    [E2EFact] // 12: no internet: the check says so (or shows the last known release), downloads fail cleanly
    public async Task E12_no_internet_connection()
    {
        static HttpClient Offline() => new(new HttpClientHandler { Proxy = new WebProxy("http://127.0.0.1:9"), UseProxy = true }) { Timeout = TimeSpan.FromSeconds(10) };
        using var cache = new TempDir();
        var service = new ReleaseService(new GitHubReleaseClient(Offline()), cache.Path, new MemoryLog());
        var check = await service.CheckAsync("stable", gh.RepoRef, false, gh.Token, true, default);
        Assert.True(check.Failed);
        Assert.Equal(FetchOutcome.NetworkError, check.Problem);
        Assert.False(string.IsNullOrWhiteSpace(check.ProblemMessage));

        // With an earlier answer cached, the launcher keeps showing it (and says it's offline).
        var online = new ReleaseService(new GitHubReleaseClient(gh.Http()), cache.Path, new MemoryLog());
        await online.CheckAsync("stable", gh.RepoRef, false, gh.Token, true, default);
        var stale = await service.CheckAsync("stable", gh.RepoRef, false, gh.Token, true, default);
        Assert.Equal(CheckSource.StaleCache, stale.Source);
        Assert.Equal("1.1.0", stale.Latest!.Version.ToString());

        var pkg = await gh.Load("v1.0.0");
        var dl = new FileDownloader(Offline(), (_, _) => Task.CompletedTask);
        using var d = new TempDir();
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => dl.DownloadAsync(pkg.SourceFor(pkg.Manifest.Packs[0]), Path.Combine(d.Path, "p.zip"),
            pkg.Manifest.Packs[0].Size, pkg.Manifest.Packs[0].Sha256, _ => { }, default));
    }

    [E2EFact] // 13: GitHub refusing the request (bad credentials, the same path as rate limiting: a clear message, no crash)
    public async Task E13_github_refusals_are_reported()
    {
        var client = new GitHubReleaseClient(gh.Http());
        var r = await client.GetReleasesAsync(gh.RepoRef, null, "ghu_not_a_real_token", default);
        Assert.Equal(FetchOutcome.Unauthorized, r.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(r.Message));
        // Real rate-limit headers from GitHub are parsed by the unit tests (ReleaseServiceTests); forcing a real 403 here
        // would use up the hour's limit for everyone on this connection.
        using var res = await gh.Http().GetAsync("https://api.github.com/rate_limit");
        Assert.True(res.Headers.Contains("x-ratelimit-remaining"));
    }

    [E2EFact] // 14: the game is running: an update downloads but waits, then finishes once the game is closed
    public async Task E14_update_waits_while_the_game_is_running()
    {
        var dir = await Installed("v1.0.0");
        var exe = Path.Combine(dir, "DMTVR.exe");
        using var game = GameLauncher.Start(exe, dir, new[] { "-n", "60", "127.0.0.1" });
        try
        {
            Assert.True(GameLauncher.IsRunning(exe));
            var e = await Assert.ThrowsAsync<IntegrityException>(async () =>
                await gh.Installer().UpdateAsync(await gh.Load("v1.1.0"), dir, null, default, isGameRunning: () => GameLauncher.IsRunning(exe)));
            Assert.Contains("Close D.M.TVR", e.Message);
            AssertSame(gh.V1Snap, dir);
        }
        finally { game.Kill(); game.WaitForExit(); }
        await gh.Installer().UpdateAsync(await gh.Load("v1.1.0"), dir, null, default, isGameRunning: () => GameLauncher.IsRunning(exe));
        AssertSame(gh.V2Snap, dir);
    }

    [E2EFact] // 15 + 16: missing and damaged files are found and repaired from GitHub
    public async Task E15_E16_missing_files_found_and_repaired()
    {
        var dir = await Installed("v1.1.0");
        File.Delete(Path.Combine(dir, "DMTVR.exe"));
        var b = File.ReadAllBytes(Path.Combine(dir, "DMTVR_Data", "resources.assets")); b[5] ^= 1;
        File.WriteAllBytes(Path.Combine(dir, "DMTVR_Data", "resources.assets"), b);
        Assert.Equal(InstallStatus.Damaged, Status(dir));

        var installed = gh.Installer().ReadInstalledManifest(dir)!;
        var bad = await gh.Installer().VerifyAsync(installed, dir, null, default);
        Assert.Equal(new[] { "DMTVR.exe", "DMTVR_Data/resources.assets" }, bad.Select(x => x.Path).Order(StringComparer.Ordinal));
        await gh.Installer().RepairAsync(await gh.Load("v1.1.0"), dir, bad, null, default);
        Assert.Empty(await gh.Installer().VerifyAsync(installed, dir, null, default));
        AssertSame(gh.V2Snap, dir);
        Assert.Equal(InstallStatus.Installed, Status(dir));
    }

    [E2EFact] // 18: launcher self-update from a real release, replacing a running program
    public async Task E18_launcher_self_update_from_github()
    {
        using var dir = new TempDir();
        // The real launcher repo is public (no token); this test release sits in the private test repo, hence the token.
        var updater = new LauncherUpdater(gh.Http(), new FileDownloader(gh.Http()), new[] { gh.Trusted }, new MemoryLog(), dir.Path, gh.Token);
        var release = gh.Releases["v9.9.9-launcher"];
        Assert.Null(await updater.FindAsync(release, SemVersion.Parse("9.9.9-launcher"), default));
        var update = await updater.FindAsync(release, SemVersion.Parse("1.0.0"), default);
        Assert.NotNull(update);
        var file = await updater.DownloadAsync(update!, null, default);

        // The "current launcher" is running while it gets replaced.
        var current = Path.Combine(dir.Path, "app", "DMTVR Launcher.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(current)!);
        File.WriteAllText(current, "old launcher");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), current, overwrite: true);
        using var running = Process.Start(new ProcessStartInfo(current, "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        try
        {
            var expected = File.ReadAllBytes(file);
            LauncherUpdater.Apply(current, file);
            Assert.Equal(expected, File.ReadAllBytes(current));
            Assert.Equal(update!.Manifest.Sha256, PackBuilder.HashFile(current));
        }
        finally { running.Kill(); running.WaitForExit(); }
        LauncherUpdater.CleanUp(current);
        Assert.False(File.Exists(current + ".old"));
    }
}
