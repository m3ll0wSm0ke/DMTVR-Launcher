using DMTVR.Launcher.Core.Diagnostics;
using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.Releases;
using DMTVR.Launcher.Core.State;

namespace DMTVR.Launcher.Tests;

/// <summary>Verify every file, repair only what's damaged, and adopt builds the player unzipped by hand.</summary>
public class RepairTests
{
    sealed class World : IDisposable
    {
        public Fixture Fx { get; } = new();
        public FileServer Server { get; } = new();
        public string Install => Path.Combine(Fx.Dir.Path, "Games", "D.M.TVR");
        public string V1Snap;
        public ReleaseInfo R1;

        public World()
        {
            Fx.MakeBuild();
            var out1 = Path.Combine(Fx.Dir.Path, "out1");
            Fx.Pack("0.9.0", outDir: out1);
            V1Snap = Fx.Snapshot("v1");
            R1 = Fx.Serve("v0.9.0", out1, Server).release;
        }

        public GameInstaller Installer() =>
            new(new FileDownloader(new HttpClient(Server), (_, _) => Task.CompletedTask), new MemoryLog(), new[] { Fx.Trusted });

        public Task<InstallPackage> Load(ReleaseInfo r) =>
            new ReleasePackageLoader(new HttpClient(Server), new[] { Fx.Trusted }, "dmtvr").LoadAsync(r, "playtest", null, default);

        public int Requests(string pack) => Server.Requests.Count(r => r.RequestUri!.ToString().EndsWith("/" + pack));

        public void Dispose() => Fx.Dispose();
    }

    static void Flip(string file) { var b = File.ReadAllBytes(file); b[b.Length / 2] ^= 0x5A; File.WriteAllBytes(file, b); }

    [Fact]
    public async Task Verify_finds_changed_and_missing_files_and_ignores_the_players_own()
    {
        using var w = new World();
        await w.Installer().InstallAsync(await w.Load(w.R1), w.Install, null, default);
        Flip(Path.Combine(w.Install, "UnityPlayer.dll"));                   // same size, different bytes
        File.Delete(Path.Combine(w.Install, "DMTVR.exe"));
        Directory.CreateDirectory(Path.Combine(w.Install, "Saves"));
        File.WriteAllText(Path.Combine(w.Install, "Saves", "slot.json"), "mine");
        File.WriteAllText(Path.Combine(w.Install, "notes.txt"), "mine");

        var installed = w.Installer().ReadInstalledManifest(w.Install)!;
        var stages = new List<InstallProgress>();
        var bad = await w.Installer().VerifyAsync(installed, w.Install, new SyncProgress(stages.Add), default);
        Assert.Equal(new[] { "DMTVR.exe", "UnityPlayer.dll" }, bad.Select(b => b.Path).Order());
        Assert.Equal(InstallStatus.Damaged, InstallDetector.Inspect(w.Install, InstallDetectorTests.Config()).Status);
        Assert.Equal(installed.InstalledSize, stages[^1].BytesDone);
    }

    [Fact]
    public async Task Repair_fetches_only_the_packs_with_damaged_files_and_keeps_the_rollback()
    {
        using var w = new World();
        var pkg = await w.Load(w.R1);
        await w.Installer().InstallAsync(pkg, w.Install, null, default);
        File.WriteAllText(Path.Combine(w.Install, "keep.txt"), "mine");
        Directory.CreateDirectory(GameInstaller.BackupDir(w.Install));
        File.WriteAllText(Path.Combine(GameInstaller.BackupDir(w.Install), "marker"), "previous version files");
        Flip(Path.Combine(w.Install, "UnityPlayer.dll"));                   // in the last pack only
        var bad = await w.Installer().VerifyAsync(pkg.Manifest, w.Install, null, default);
        var before = pkg.Manifest.Packs.Select(p => w.Requests(p.Name)).ToArray();

        await w.Installer().RepairAsync(pkg, w.Install, bad, null, default);

        var after = pkg.Manifest.Packs.Select(p => w.Requests(p.Name)).ToArray();
        var badPack = pkg.Manifest.Files.First(f => f.Path == "UnityPlayer.dll").Pack;
        for (int i = 0; i < after.Length; i++)
            Assert.Equal(before[i] + (pkg.Manifest.Packs[i].Name == badPack ? 1 : 0), after[i]);
        Assert.Empty(await w.Installer().VerifyAsync(pkg.Manifest, w.Install, null, default));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(w.Install, "keep.txt")));
        Assert.True(File.Exists(Path.Combine(GameInstaller.BackupDir(w.Install), "marker")));   // rollback copy untouched
        Assert.False(Directory.Exists(Path.Combine(GameInstaller.WorkDir(w.Install), "repair")));
    }

    [Fact]
    public async Task Hand_unzipped_build_is_adopted_when_every_file_matches()
    {
        using var w = new World();
        // The player unzipped the build themselves (with their saves and logs next to it).
        Directory.CreateDirectory(Path.GetDirectoryName(w.Install)!);
        CopyDir(w.V1Snap, w.Install);
        var cfg = InstallDetectorTests.Config();
        Assert.Equal(InstallStatus.Unmanaged, InstallDetector.Inspect(w.Install, cfg).Status);

        var pkg = await w.Load(w.R1);
        var installer = w.Installer();
        Assert.Null(installer.ReadInstalledManifest(w.Install));
        Assert.Empty(await installer.VerifyAsync(pkg.Manifest, w.Install, null, default));
        installer.Adopt(pkg, w.Install);
        var state = InstallDetector.Inspect(w.Install, cfg);
        Assert.Equal(InstallStatus.Installed, state.Status);
        Assert.Equal("0.9.0", state.Record!.Version);
        Assert.NotNull(installer.ReadInstalledManifest(w.Install));
        Assert.True(File.Exists(Path.Combine(w.Install, "Saves", "slot1.json")));   // the player's saves stay
    }

    [Fact]
    public async Task Hand_unzipped_build_with_a_bad_file_is_repaired_and_adopted()
    {
        using var w = new World();
        Directory.CreateDirectory(Path.GetDirectoryName(w.Install)!);
        CopyDir(w.V1Snap, w.Install);
        Flip(Path.Combine(w.Install, "DMTVR_Data", "resources.assets"));
        var pkg = await w.Load(w.R1);
        var bad = await w.Installer().VerifyAsync(pkg.Manifest, w.Install, null, default);
        Assert.Equal("DMTVR_Data/resources.assets", Assert.Single(bad).Path);
        await w.Installer().RepairAsync(pkg, w.Install, bad, null, default);
        Assert.Equal(InstallStatus.Installed, InstallDetector.Inspect(w.Install, InstallDetectorTests.Config()).Status);
        Assert.Empty(await w.Installer().VerifyAsync(pkg.Manifest, w.Install, null, default));
    }

    [Fact]
    public async Task Power_cut_during_repair_is_finished_on_next_start()
    {
        using var w = new World();
        var pkg = await w.Load(w.R1);
        for (int crashAt = 0; crashAt < 9; crashAt++)
        {
            if (Directory.Exists(w.Install)) Directory.Delete(w.Install, true);
            await w.Installer().InstallAsync(pkg, w.Install, null, default);
            Flip(Path.Combine(w.Install, "UnityPlayer.dll"));
            File.Delete(Path.Combine(w.Install, "DMTVR.exe"));
            var bad = await w.Installer().VerifyAsync(pkg.Manifest, w.Install, null, default);
            var dying = w.Installer();
            dying.CrashAfterMoves = crashAt;
            try { await dying.RepairAsync(pkg, w.Install, bad, null, default); } catch (IOException) { }
            w.Installer().Recover(w.Install);
            Assert.Empty(await w.Installer().VerifyAsync(pkg.Manifest, w.Install, null, default));
            Assert.Equal(InstallStatus.Installed, InstallDetector.Inspect(w.Install, InstallDetectorTests.Config()).Status);
        }
    }

    [Fact]
    public async Task Repair_list_from_another_release_is_refused()
    {
        using var w = new World();
        var pkg = await w.Load(w.R1);
        await w.Installer().InstallAsync(pkg, w.Install, null, default);
        var forged = new[] { pkg.Manifest.Files[0] with { Sha256 = new string('0', 64) } };
        await Assert.ThrowsAsync<IntegrityException>(() => w.Installer().RepairAsync(pkg, w.Install, forged, null, default));
    }

    [Fact]
    public void Damaged_files_turn_the_button_into_repair()
    {
        var s = new LauncherSnapshot(InstallStatus.Installed, false, CanRepair: true, NeedsRepair: true);
        Assert.Equal(PrimaryAction.Repair, PrimaryActionResolver.Resolve(s));
        Assert.Equal(PrimaryAction.Playing, PrimaryActionResolver.Resolve(s with { GameRunning = true }));
        Assert.Equal(PrimaryAction.Play, PrimaryActionResolver.Resolve(s with { NeedsRepair = false }));
        Assert.Equal(PrimaryAction.Repair, PrimaryActionResolver.Resolve(new LauncherSnapshot(InstallStatus.Damaged, false, CanRepair: true)));
    }

    static void CopyDir(string from, string to)
    {
        foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var t = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(t)!);
            File.Copy(f, t);
        }
    }
}
