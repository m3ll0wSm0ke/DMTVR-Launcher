using System.Security.Cryptography;
using System.Text;
using DMTVR.Launcher.Core.Diagnostics;
using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.Manifest;
using DMTVR.Launcher.Core.Releases;
using DMTVR.Launcher.Core.SelfUpdate;
using DMTVR.Launcher.Core.Versioning;

namespace DMTVR.Launcher.Tests;

public class SelfUpdateTests
{
    sealed class Rig : IDisposable
    {
        public TempDir Dir { get; } = new();
        public ECDsa Key { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        public TrustedKey Trusted => new("test", Convert.ToBase64String(Key.ExportSubjectPublicKeyInfo()));
        public FileServer Server { get; } = new();
        public byte[] Exe { get; } = RandomNumberGenerator.GetBytes(300_000);

        public ReleaseInfo Publish(string version, byte[]? exe = null, string? manifestVersion = null, ECDsa? signWith = null, long? claimSize = null)
        {
            exe ??= Exe;
            var m = new LauncherManifest { Version = manifestVersion ?? version, Size = claimSize ?? exe.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(exe)) };
            var bytes = m.ToBytes();
            var files = new Dictionary<string, byte[]>
            {
                [LauncherAssets.Exe] = exe,
                [LauncherAssets.Manifest] = bytes,
                [LauncherAssets.ManifestSignature] = ManifestSignature.Sign(bytes, signWith ?? Key, "test"),
            };
            var assets = new List<GitHubAsset>();
            foreach (var (name, data) in files)
            {
                var url = $"https://github.com/m3ll0wSm0ke/DMTVR-Launcher/releases/download/v{version}/{name}";
                Server.Files[url] = data;
                assets.Add(new GitHubAsset { Id = assets.Count + 1, Name = name, Size = data.Length, State = "uploaded", BrowserDownloadUrl = url, ApiUrl = "https://api.github.com/x" });
            }
            return new ReleaseInfo(SemVersion.Parse(version), "v" + version, "Launcher " + version, "", DateTimeOffset.UtcNow, null, false, assets);
        }

        public LauncherUpdater Updater() => new(new HttpClient(Server), new FileDownloader(new HttpClient(Server), (_, _) => Task.CompletedTask),
                                                new[] { Trusted }, new MemoryLog(), Dir.Path);

        public void Dispose() { Key.Dispose(); Dir.Dispose(); }
    }

    [Fact]
    public async Task Newer_signed_launcher_is_found_downloaded_and_verified()
    {
        using var r = new Rig();
        var release = r.Publish("1.1.0");
        var u = await r.Updater().FindAsync(release, SemVersion.Parse("1.0.0"), default);
        Assert.NotNull(u);
        double last = 0;
        var file = await r.Updater().DownloadAsync(u!, f => last = f, default);
        Assert.Equal(r.Exe, File.ReadAllBytes(file));
        Assert.Equal(1, last, 3);
    }

    [Fact]
    public async Task Same_or_older_launcher_is_not_offered()
    {
        using var r = new Rig();
        Assert.Null(await r.Updater().FindAsync(r.Publish("1.0.0"), SemVersion.Parse("1.0.0"), default));
        Assert.Null(await r.Updater().FindAsync(r.Publish("0.9.0"), SemVersion.Parse("1.0.0"), default));
        Assert.Null(await r.Updater().FindAsync(null, SemVersion.Parse("1.0.0"), default));
    }

    [Fact]
    public async Task Unsigned_mismatched_or_swapped_launchers_are_refused()
    {
        using var r = new Rig();
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        await Assert.ThrowsAsync<InvalidDataException>(() => r.Updater().FindAsync(r.Publish("1.1.0", signWith: stranger), SemVersion.Parse("1.0.0"), default));
        await Assert.ThrowsAsync<IntegrityException>(() => r.Updater().FindAsync(r.Publish("1.2.0", manifestVersion: "1.3.0"), SemVersion.Parse("1.0.0"), default));
        await Assert.ThrowsAsync<IntegrityException>(() => r.Updater().FindAsync(r.Publish("1.4.0", claimSize: 123), SemVersion.Parse("1.0.0"), default));

        // The exe on GitHub replaced after signing (same size): caught by the checksum, nothing kept.
        var release = r.Publish("1.5.0");
        var u = await r.Updater().FindAsync(release, SemVersion.Parse("1.0.0"), default);
        var url = r.Server.Files.Keys.Single(k => k.EndsWith("/v1.5.0/" + LauncherAssets.Exe));
        r.Server.Files[url] = RandomNumberGenerator.GetBytes(r.Exe.Length);
        await Assert.ThrowsAsync<IntegrityException>(() => r.Updater().DownloadAsync(u!, null, default));
        Assert.Empty(Directory.GetFiles(r.Dir.Path, LauncherAssets.Exe, SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("{\"schema\":1,\"product\":\"other\",\"version\":\"1.0.0\",\"file\":\"DMTVR-Launcher.exe\",\"size\":5,\"sha256\":\"" + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" + "\"}")]
    [InlineData("{\"schema\":1,\"product\":\"dmtvr-launcher\",\"version\":\"1.0.0\",\"file\":\"..\\\\evil.exe\",\"size\":5,\"sha256\":\"" + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" + "\"}")]
    [InlineData("{\"schema\":1,\"product\":\"dmtvr-launcher\",\"version\":\"latest\",\"file\":\"DMTVR-Launcher.exe\",\"size\":5,\"sha256\":\"" + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" + "\"}")]
    [InlineData("{\"schema\":1,\"product\":\"dmtvr-launcher\",\"version\":\"1.0.0\",\"file\":\"DMTVR-Launcher.exe\",\"size\":0,\"sha256\":\"" + "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" + "\"}")]
    [InlineData("not json")]
    public void Bad_launcher_manifests_are_refused(string json) =>
        Assert.Throws<InvalidDataException>(() => LauncherManifest.Parse(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void Apply_swaps_the_exe_keeps_the_old_one_aside_and_revert_restores_it()
    {
        using var dir = new TempDir();
        var current = Path.Combine(dir.Path, "DMTVR Launcher.exe");
        var fresh = Path.Combine(dir.Path, "new.exe");
        File.WriteAllText(current, "old");
        File.WriteAllText(fresh, "new");
        LauncherUpdater.Apply(current, fresh);
        Assert.Equal("new", File.ReadAllText(current));
        Assert.Equal("old", File.ReadAllText(current + ".old"));
        Assert.True(LauncherUpdater.Revert(current));
        Assert.Equal("old", File.ReadAllText(current));

        File.WriteAllText(fresh, "new");
        LauncherUpdater.Apply(current, fresh);
        LauncherUpdater.CleanUp(current);
        Assert.False(File.Exists(current + ".old"));
    }

    [Fact]
    public void Failed_apply_leaves_the_current_launcher_in_place()
    {
        using var dir = new TempDir();
        var current = Path.Combine(dir.Path, "DMTVR Launcher.exe");
        File.WriteAllText(current, "old");
        Assert.ThrowsAny<IOException>(() => LauncherUpdater.Apply(current, Path.Combine(dir.Path, "missing.exe")));
        Assert.Equal("old", File.ReadAllText(current));
    }

    [Fact]
    public void A_running_program_can_be_moved_aside_and_replaced()
    {
        // What self-update relies on: Windows allows renaming a running .exe. Uses a copy of a harmless system tool.
        using var dir = new TempDir();
        var exe = Path.Combine(dir.Path, "running.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe);
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-n 30 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        try
        {
            var fresh = Path.Combine(dir.Path, "fresh.exe");
            File.WriteAllText(fresh, "new launcher");
            LauncherUpdater.Apply(exe, fresh);
            Assert.Equal("new launcher", File.ReadAllText(exe));
            Assert.False(p.HasExited);
        }
        finally { p.Kill(); p.WaitForExit(); }
    }
}
