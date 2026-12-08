using DMTVR.Launcher.Core.Diagnostics;
using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.Releases;

namespace DMTVR.Launcher.Tests;

/// <summary>Updates (only changed packs), rollback, crash recovery and resuming across launcher restarts.</summary>
public class UpdateTests
{
    sealed class Two : IDisposable
    {
        public Fixture Fx { get; } = new();
        public string Install => Path.Combine(Fx.Dir.Path, "Games", "D.M.TVR");
        public string V1Snap = "", V2Snap = "";
        public FileServer Server { get; } = new();
        public ReleaseInfo R1 = null!, R2 = null!;

        public Two()
        {
            Fx.MakeBuild();
            Fx.Pack("0.9.0", outDir: Path.Combine(Fx.Dir.Path, "out1"));
            V1Snap = Fx.Snapshot("v1");
            // 0.9.1: one changed file, one new file, one removed file. Everything else is byte-identical.
            Fx.Put("DMTVR_Data/Managed/Assembly-CSharp.dll", 1300, 40);
            Fx.Put("DMTVR_Data/Managed/NewMod.dll", 100, 41);
            File.Delete(Path.Combine(Fx.Build, "MonoBleedingEdge/etc/config"));
            Fx.Pack("0.9.1", outDir: Path.Combine(Fx.Dir.Path, "out2"));
            V2Snap = Fx.Snapshot("v2");
            R1 = Fx.Serve("v0.9.0", Path.Combine(Fx.Dir.Path, "out1"), Server).release;
            R2 = Fx.Serve("v0.9.1", Path.Combine(Fx.Dir.Path, "out2"), Server).release;
        }

        public GameInstaller Installer() =>
            new(new FileDownloader(new HttpClient(Server), (_, _) => Task.CompletedTask), new MemoryLog(), new[] { Fx.Trusted });

        public Task<InstallPackage> Load(ReleaseInfo r) =>
            new ReleasePackageLoader(new HttpClient(Server), new[] { Fx.Trusted }, "dmtvr").LoadAsync(r, "playtest", null, default);

        public async Task InstallV1()
        {
            await Installer().InstallAsync(await Load(R1), Install, null, default);
            // The player's own things: saves, logs, a mod they dropped in. None of it may be touched.
            Directory.CreateDirectory(Path.Combine(Install, "Saves"));
            File.WriteAllText(Path.Combine(Install, "Saves", "slot1.json"), "my save");
            Directory.CreateDirectory(Path.Combine(Install, "Mods"));
            File.WriteAllText(Path.Combine(Install, "Mods", "mine.txt"), "my mod");
        }

        public int PackRequests(string tag) => Server.Requests.Count(r => r.RequestUri!.ToString().Contains($"/{tag}/win64-pack-"));

        public void Dispose() => Fx.Dispose();
    }

    static void AssertGameEquals(string snapshot, string install)
    {
        foreach (var f in Directory.GetFiles(snapshot, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(snapshot, f).Replace('\\', '/');
            if (rel.StartsWith("Saves/") || rel.StartsWith("Logs/") || rel.Contains("UWBCache") || rel.Contains("Burst") || rel.StartsWith("DevKey")) continue;
            Assert.True(File.Exists(Path.Combine(install, rel)), $"{rel} missing");
            Assert.Equal(File.ReadAllBytes(f), File.ReadAllBytes(Path.Combine(install, rel)));
        }
        foreach (var f in Directory.GetFiles(install, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(install, f).Replace('\\', '/');
            if (rel.StartsWith(".dmtvr") || rel.StartsWith("Saves/") || rel.StartsWith("Mods/")) continue;
            Assert.True(File.Exists(Path.Combine(snapshot, rel)), $"{rel} should not be there");
        }
    }

    static void AssertPlayerDataKept(string install)
    {
        Assert.Equal("my save", File.ReadAllText(Path.Combine(install, "Saves", "slot1.json")));
        Assert.Equal("my mod", File.ReadAllText(Path.Combine(install, "Mods", "mine.txt")));
    }

    static string? InstalledVersion(string dir) => InstallDetector.Inspect(dir, InstallDetectorTests.Config()).Record?.Version;

    [Fact]
    public async Task Update_downloads_only_the_changed_pack_and_keeps_player_files()
    {
        using var t = new Two();
        await t.InstallV1();
        var pkg = await t.Load(t.R2);
        var plan = t.Installer().PlanUpdate(pkg, t.Install);
        Assert.Equal(new[] { "DMTVR_Data/Managed/Assembly-CSharp.dll", "DMTVR_Data/Managed/NewMod.dll" }, plan.Needed.Select(f => f.Path).Order());
        Assert.Equal(new[] { "MonoBleedingEdge/etc/config" }, plan.Removed);
        Assert.Single(plan.Packs);
        Assert.True(plan.DownloadSize < pkg.Manifest.DownloadSize / 2);

        await t.Installer().UpdateAsync(pkg, t.Install, null, default);
        AssertGameEquals(t.V2Snap, t.Install);
        AssertPlayerDataKept(t.Install);
        Assert.Equal("0.9.1", InstalledVersion(t.Install));
        Assert.Equal(1, t.PackRequests("v0.9.1"));
        Assert.False(Directory.Exists(Path.Combine(t.Install, "MonoBleedingEdge")));   // emptied folders go too
        Assert.True(new DirectoryInfo(GameInstaller.WorkDir(t.Install)).Attributes.HasFlag(FileAttributes.Hidden));
        Assert.Equal("0.9.0", t.Installer().RollbackVersion(t.Install));
    }

    [Fact]
    public async Task Rollback_puts_the_previous_version_back_exactly()
    {
        using var t = new Two();
        await t.InstallV1();
        await t.Installer().UpdateAsync(await t.Load(t.R2), t.Install, null, default);

        Assert.Equal("0.9.0", t.Installer().Rollback(t.Install));
        AssertGameEquals(t.V1Snap, t.Install);
        AssertPlayerDataKept(t.Install);
        Assert.Equal("0.9.0", InstalledVersion(t.Install));
        Assert.Null(t.Installer().RollbackVersion(t.Install));             // one step back only
        Assert.Throws<IntegrityException>(() => t.Installer().Rollback(t.Install));

        // And forward again: the update still only fetches what differs.
        await t.Installer().UpdateAsync(await t.Load(t.R2), t.Install, null, default);
        AssertGameEquals(t.V2Snap, t.Install);
    }

    [Fact]
    public async Task Power_cut_at_any_point_of_applying_an_update_is_finished_on_next_start()
    {
        using var t = new Two();
        var pkg = await t.Load(t.R2);
        for (int crashAt = 0; crashAt < 12; crashAt++)
        {
            if (Directory.Exists(t.Install)) Directory.Delete(t.Install, true);
            await t.InstallV1();
            var dying = t.Installer();
            dying.CrashAfterMoves = crashAt;
            var crashed = false;
            try { await dying.UpdateAsync(pkg, t.Install, null, default); }
            catch (IOException) { crashed = true; }

            var next = t.Installer();   // the launcher's next start
            var finished = next.Recover(t.Install);
            Assert.Equal(crashed, finished is not null);
            AssertGameEquals(t.V2Snap, t.Install);
            AssertPlayerDataKept(t.Install);
            Assert.Equal("0.9.1", InstalledVersion(t.Install));
            Assert.Equal("0.9.0", next.RollbackVersion(t.Install));
        }
    }

    [Fact]
    public async Task Power_cut_during_rollback_is_finished_too()
    {
        using var t = new Two();
        var pkg = await t.Load(t.R2);
        for (int crashAt = 0; crashAt < 8; crashAt++)
        {
            if (Directory.Exists(t.Install)) Directory.Delete(t.Install, true);
            await t.InstallV1();
            await t.Installer().UpdateAsync(pkg, t.Install, null, default);
            var dying = t.Installer();
            dying.CrashAfterMoves = crashAt;
            try { dying.Rollback(t.Install); } catch (IOException) { }
            t.Installer().Recover(t.Install);
            AssertGameEquals(t.V1Snap, t.Install);
            Assert.Equal("0.9.0", InstalledVersion(t.Install));
        }
    }

    [Fact]
    public async Task Update_waits_for_the_game_to_close_without_downloading_again()
    {
        using var t = new Two();
        await t.InstallV1();
        var pkg = await t.Load(t.R2);
        var e = await Assert.ThrowsAsync<IntegrityException>(() => t.Installer().UpdateAsync(pkg, t.Install, null, default, isGameRunning: () => true));
        Assert.Contains("Close D.M.TVR", e.Message);
        AssertGameEquals(t.V1Snap, t.Install);                       // nothing moved while the game ran
        Assert.True(GameInstaller.HasSavedWork(t.Install, "0.9.1"));
        var before = t.PackRequests("v0.9.1");
        await t.Installer().UpdateAsync(pkg, t.Install, null, default, isGameRunning: () => false);
        Assert.Equal(before, t.PackRequests("v0.9.1"));               // reused what was already verified
        AssertGameEquals(t.V2Snap, t.Install);
    }

    [Fact]
    public async Task Install_cancelled_midway_resumes_in_a_new_session_without_refetching_finished_packs()
    {
        using var t = new Two();
        var pkg = await t.Load(t.R1);
        using (var cts = new CancellationTokenSource())
        {
            int unpacked = 0;
            var p = new SyncProgress(x => { if (x.Stage == InstallStage.Extracting && ++unpacked == 2) cts.Cancel(); });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => t.Installer().InstallAsync(pkg, t.Install, p, cts.Token));
        }
        Assert.False(Directory.Exists(t.Install));
        Assert.True(GameInstaller.HasSavedWork(t.Install, "0.9.0"));
        var firstPack = t.Server.Requests.Count(r => r.RequestUri!.ToString().EndsWith("/v0.9.0/win64-pack-000.zip"));

        long firstReport = -1;
        var resumed = new SyncProgress(x => { if (firstReport < 0 && x.Stage == InstallStage.Downloading) firstReport = x.BytesDone; });
        await t.Installer().InstallAsync(await t.Load(t.R1), t.Install, resumed, default);   // "next launcher start"
        Assert.Equal(firstPack, t.Server.Requests.Count(r => r.RequestUri!.ToString().EndsWith("/v0.9.0/win64-pack-000.zip")));
        Assert.True(firstReport > 0);                                  // progress starts where it left off
        AssertGameEquals(t.V1Snap, t.Install);
        Assert.False(GameInstaller.HasSavedWork(t.Install, "0.9.0"));
    }

    [Fact]
    public async Task Untrusted_installed_manifest_means_everything_is_fetched_again()
    {
        using var t = new Two();
        await t.InstallV1();
        File.WriteAllText(Path.Combine(t.Install, GameInstaller.SignatureFileName), "{\"keyId\":\"test\",\"signature\":\"AAAA\"}");
        var pkg = await t.Load(t.R2);
        var plan = t.Installer().PlanUpdate(pkg, t.Install);
        Assert.Null(plan.From);
        Assert.Equal(pkg.Manifest.Files.Count, plan.Needed.Count);
        await t.Installer().UpdateAsync(pkg, t.Install, null, default);
        // A full re-fetch can't know the old version had MonoBleedingEdge/etc/config, so it stays (harmless, unlisted).
        foreach (var f in pkg.Manifest.Files)
            Assert.Equal(f.Sha256, Core.Manifest.PackBuilder.HashFile(Path.Combine(t.Install, f.Path)));
        AssertPlayerDataKept(t.Install);
        Assert.Equal("0.9.1", InstalledVersion(t.Install));
    }

    [Fact]
    public void Pending_job_store_round_trips_and_ignores_junk()
    {
        using var dir = new TempDir();
        var store = new PendingJobStore(Path.Combine(dir.Path, "pending-job.json"));
        Assert.Null(store.Load());
        var job = new PendingJob(PendingJob.Update, "0.9.1", "playtest", @"E:\Games\D.M.TVR");
        store.Save(job);
        Assert.Equal(job, store.Load());
        File.WriteAllText(Path.Combine(dir.Path, "pending-job.json"), "{\"Kind\":\"format-c\",\"Version\":\"1.0.0\",\"Channel\":\"x\",\"InstallDirectory\":\"C:\\\\\"}");
        Assert.Null(store.Load());
        store.Save(job with { InstallDirectory = @"C:\Windows\System32" });   // never an install target
        Assert.Null(store.Load());
        store.Clear();
        Assert.False(File.Exists(Path.Combine(dir.Path, "pending-job.json")));
    }
}
