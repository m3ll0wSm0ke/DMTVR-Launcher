using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using DMTVR.Launcher.Core.Diagnostics;
using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.Manifest;
using DMTVR.Launcher.Core.Releases;

namespace DMTVR.Launcher.Tests;

/// <summary>Serves files by URL like a CDN, with HTTP Range support and optional faults.</summary>
public sealed class FileServer : HttpMessageHandler
{
    public Dictionary<string, byte[]> Files { get; } = new();
    public bool IgnoreRange { get; set; }
    /// <summary>Cut the connection after this many bytes of the next response (simulates a dropped download).</summary>
    public long? DropAfter { get; set; }
    public List<HttpRequestMessage> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        Requests.Add(req);
        if (!Files.TryGetValue(req.RequestUri!.ToString(), out var data))
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        long from = 0;
        var res = new HttpResponseMessage(HttpStatusCode.OK);
        if (req.Headers.Range?.Ranges.FirstOrDefault() is { From: { } f } && !IgnoreRange)
        {
            from = f;
            res.StatusCode = HttpStatusCode.PartialContent;
        }
        var slice = data.AsSpan((int)from).ToArray();
        Stream body = new MemoryStream(slice);
        if (DropAfter is { } drop) { body = new DroppingStream(slice, drop); DropAfter = null; }
        res.Content = new StreamContent(body);
        if (res.StatusCode == HttpStatusCode.PartialContent)
            res.Content.Headers.ContentRange = new ContentRangeHeaderValue(from, data.Length - 1, data.Length);
        return Task.FromResult(res);
    }

    sealed class DroppingStream(byte[] data, long dropAt) : MemoryStream(data)
    {
        // Every read path funnels into the array overload, which talks to MemoryStream directly (no recursion).
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (Position >= dropAt) throw new IOException("connection reset");
            return base.Read(buffer, offset, (int)Math.Min(count, dropAt - Position));
        }
        public override int Read(Span<byte> buffer)
        {
            var tmp = new byte[buffer.Length];
            int n = Read(tmp, 0, tmp.Length);
            tmp.AsSpan(0, n).CopyTo(buffer);
            return n;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => new(Read(buffer.Span));
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => Task.FromResult(Read(buffer, offset, count));
    }
}

public sealed class Fixture : IDisposable
{
    public TempDir Dir { get; } = new();
    public ECDsa Key { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    public TrustedKey Trusted => new("test", Convert.ToBase64String(Key.ExportSubjectPublicKeyInfo()));
    public string Build => Path.Combine(Dir.Path, "build");
    public string Out => Path.Combine(Dir.Path, "out");

    public static readonly string[] Protected = { "Saves/", "Logs/", "DMTVR_Data/UWBCache*" };

    /// <summary>A small fake Unity build, including things that must never ship.</summary>
    public void MakeBuild()
    {
        void F(string p, int size, byte seed)
        {
            var full = Path.Combine(Build, p);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            var b = new byte[size];
            new Random(seed).NextBytes(b);
            File.WriteAllBytes(full, b);
        }
        F("DMTVR.exe", 700, 1);
        F("UnityPlayer.dll", 3000, 2);
        F("DMTVR_Data/resources.assets", 5000, 3);
        F("DMTVR_Data/Managed/Assembly-CSharp.dll", 1200, 4);
        F("DMTVR_Data/StreamingAssets/empty.txt", 0, 5);
        F("MonoBleedingEdge/etc/config", 300, 6);
        F("Saves/slot1.json", 50, 7);                       // player data: never shipped
        F("Logs/Player.log", 50, 8);
        F("DMTVR_Data/UWBCache/Cookies", 50, 9);
        F("DMTVR_BurstDebugInformation_DoNotShip/x.txt", 50, 10);
        F("DevKey.txt", 50, 11);
    }

    public GameManifest Pack(string version = "0.9.0", long target = 4000, string? outDir = null)
    {
        outDir ??= Out;
        var m = PackBuilder.Build(Build, outDir, new PackBuilder.Options("dmtvr", version, "playtest", "DMTVR.exe", Protected, target));
        File.WriteAllBytes(Path.Combine(outDir, ReleaseAssets.Manifest), m.ToBytes());
        File.WriteAllBytes(Path.Combine(outDir, ReleaseAssets.ManifestSignature), ManifestSignature.Sign(m.ToBytes(), Key, "test"));
        return m;
    }

    /// <summary>Writes (or overwrites) one file of the fake build.</summary>
    public void Put(string rel, int size, byte seed)
    {
        var full = Path.Combine(Build, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var b = new byte[size];
        new Random(seed).NextBytes(b);
        File.WriteAllBytes(full, b);
    }

    /// <summary>Copy of the build as it is now, to compare an install against later.</summary>
    public string Snapshot(string name)
    {
        var dest = Path.Combine(Dir.Path, "snap-" + name);
        foreach (var f in Directory.GetFiles(Build, "*", SearchOption.AllDirectories))
        {
            var t = Path.Combine(dest, Path.GetRelativePath(Build, f));
            Directory.CreateDirectory(Path.GetDirectoryName(t)!);
            File.Copy(f, t);
        }
        return dest;
    }

    /// <summary>The packed release as GitHub would serve it (public browser_download_url).</summary>
    public (FileServer server, ReleaseInfo release) Serve(string tag = "v0.9.0", string? outDir = null, FileServer? server = null)
    {
        server ??= new FileServer();
        var assets = new List<GitHubAsset>();
        foreach (var f in Directory.GetFiles(outDir ?? Out))
        {
            var name = Path.GetFileName(f);
            var url = $"https://github.com/m3ll0wSm0ke/DMTVR-Playtest/releases/download/{tag}/{name}";
            server.Files[url] = File.ReadAllBytes(f);
            assets.Add(new GitHubAsset { Id = assets.Count + 1, Name = name, Size = server.Files[url].Length, State = "uploaded", BrowserDownloadUrl = url, ApiUrl = $"https://api.github.com/repos/x/y/releases/assets/{assets.Count + 1}" });
        }
        var release = new ReleaseInfo(DMTVR.Launcher.Core.Versioning.SemVersion.Parse(tag), tag, tag, "", DateTimeOffset.UtcNow, null, false, assets);
        return (server, release);
    }

    public void Dispose() { Key.Dispose(); Dir.Dispose(); }
}

public class ManifestTests
{
    [Fact]
    public void Signature_round_trips_and_detects_tampering()
    {
        using var fx = new Fixture();
        fx.MakeBuild();
        var m = fx.Pack();
        var bytes = m.ToBytes();
        var sig = ManifestSignature.Sign(bytes, fx.Key, "test");
        ManifestSignature.Verify(bytes, sig, new[] { fx.Trusted });

        var tampered = (byte[])bytes.Clone();
        tampered[bytes.Length / 2] ^= 1;
        Assert.Throws<InvalidDataException>(() => ManifestSignature.Verify(tampered, sig, new[] { fx.Trusted }));

        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var wrongKey = new TrustedKey("test", Convert.ToBase64String(other.ExportSubjectPublicKeyInfo()));
        Assert.Throws<InvalidDataException>(() => ManifestSignature.Verify(bytes, sig, new[] { wrongKey }));
        Assert.Throws<InvalidDataException>(() => ManifestSignature.Verify(bytes, ManifestSignature.Sign(bytes, fx.Key, "unknown"), new[] { fx.Trusted }));
        Assert.Throws<InvalidDataException>(() => ManifestSignature.Verify(bytes, Encoding.UTF8.GetBytes("junk"), new[] { fx.Trusted }));
    }

    [Fact]
    public void Packer_ships_the_game_but_never_player_data_debug_info_or_the_dev_key()
    {
        using var fx = new Fixture();
        fx.MakeBuild();
        var m = fx.Pack();
        var paths = m.Files.Select(f => f.Path).ToList();
        Assert.Contains("DMTVR.exe", paths);
        Assert.Contains("DMTVR_Data/StreamingAssets/empty.txt", paths);
        Assert.DoesNotContain(paths, p => p.StartsWith("Saves/") || p.StartsWith("Logs/") || p.Contains("UWBCache") || p.Contains("Burst") || p.StartsWith("DevKey"));
        Assert.Equal(6, paths.Count);
        Assert.True(m.Packs.Count >= 3);                             // 4000-byte target splits the 10 KB build
        Assert.Equal(700 + 3000 + 5000 + 1200 + 0 + 300, m.InstalledSize);
        Assert.All(m.Files, f => Assert.Equal(PackBuilder.HashFile(Path.Combine(fx.Build, f.Path)), f.Sha256));
        GameManifest.Parse(m.ToBytes(), "dmtvr");                    // what the packer writes, the launcher accepts
    }

    static GameManifest Valid() => new()
    {
        GameId = "dmtvr", Version = "1.0.0", Channel = "stable", Executable = "DMTVR.exe", Protected = Fixture.Protected,
        Packs = new[] { new ManifestPack("win64-pack-000.zip", 10, new string('a', 64)) },
        Files = new[] { new ManifestFile("DMTVR.exe", 5, new string('b', 64), "win64-pack-000.zip"),
                        new ManifestFile("DMTVR_Data/x", 5, new string('c', 64), "win64-pack-000.zip") },
    };

    public static TheoryData<string, Func<GameManifest, GameManifest>> Broken => new()
    {
        { "other game", m => m with { GameId = "other" } },
        { "future schema", m => m with { Schema = 2 } },
        { "bad version", m => m with { Version = "latest" } },
        { "traversal", m => m with { Files = m.Files.Append(new ManifestFile("../evil.dll", 1, new string('d', 64), "win64-pack-000.zip")).ToArray() } },
        { "backslash", m => m with { Files = m.Files.Append(new ManifestFile("a\\b", 1, new string('d', 64), "win64-pack-000.zip")).ToArray() } },
        { "case duplicate", m => m with { Files = m.Files.Append(new ManifestFile("dmtvr.EXE", 1, new string('d', 64), "win64-pack-000.zip")).ToArray() } },
        { "writes saves", m => m with { Files = m.Files.Append(new ManifestFile("Saves/slot.json", 1, new string('d', 64), "win64-pack-000.zip")).ToArray() } },
        { "file and folder", m => m with { Files = m.Files.Append(new ManifestFile("DMTVR.exe/x", 1, new string('d', 64), "win64-pack-000.zip")).ToArray() } },
        { "unknown pack", m => m with { Files = m.Files.Append(new ManifestFile("y", 1, new string('d', 64), "win64-pack-009.zip")).ToArray() } },
        { "bad hash", m => m with { Files = new[] { m.Files[0] with { Sha256 = "XYZ" } } } },
        { "exe missing", m => m with { Executable = "Other.exe" } },
        { "pack too big", m => m with { Packs = new[] { m.Packs[0] with { Size = GameManifest.MaxPackSize + 1 } } } },
        { "pack name", m => m with { Packs = new[] { m.Packs[0] with { Name = "evil.exe" } } } },
    };

    [Theory]
    [MemberData(nameof(Broken))]
    public void Invalid_manifests_are_refused(string why, Func<GameManifest, GameManifest> breakIt)
    {
        GameManifest.Parse(Valid().ToBytes(), "dmtvr");
        var ex = Assert.Throws<InvalidDataException>(() => GameManifest.Parse(breakIt(Valid()).ToBytes(), "dmtvr"));
        Assert.False(string.IsNullOrEmpty(ex.Message), why);
    }
}

public class DownloaderTests
{
    static FileDownloader Downloader(FileServer s) => new(new HttpClient(s), (_, _) => Task.CompletedTask);

    [Fact]
    public async Task Dropped_download_resumes_with_a_range_request()
    {
        using var dir = new TempDir();
        var data = RandomNumberGenerator.GetBytes(50_000);
        var server = new FileServer { DropAfter = 20_000 };
        server.Files["https://github.com/f.zip"] = data;
        long reported = 0;
        var dest = Path.Combine(dir.Path, "f.zip");
        await Downloader(server).DownloadAsync(new DownloadSource(new Uri("https://github.com/f.zip"), null, false), dest, data.Length,
            Convert.ToHexStringLower(SHA256.HashData(data)), n => reported += n, default);
        Assert.Equal(data, File.ReadAllBytes(dest));
        Assert.Equal(data.Length, reported);
        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(20_000, server.Requests[1].Headers.Range!.Ranges.First().From);
        Assert.False(File.Exists(dest + ".part"));
    }

    [Fact]
    public async Task Server_that_ignores_range_starts_the_file_over_correctly()
    {
        using var dir = new TempDir();
        var data = RandomNumberGenerator.GetBytes(10_000);
        var dest = Path.Combine(dir.Path, "f.zip");
        File.WriteAllBytes(dest + ".part", data.AsSpan(0, 4000).ToArray());
        var server = new FileServer { IgnoreRange = true };
        server.Files["https://github.com/f.zip"] = data;
        await Downloader(server).DownloadAsync(new DownloadSource(new Uri("https://github.com/f.zip"), null, false), dest, data.Length,
            Convert.ToHexStringLower(SHA256.HashData(data)), _ => { }, default);
        Assert.Equal(data, File.ReadAllBytes(dest));
    }

    [Fact]
    public async Task Corrupt_download_is_deleted_and_reported()
    {
        using var dir = new TempDir();
        var data = RandomNumberGenerator.GetBytes(10_000);
        var server = new FileServer();
        server.Files["https://github.com/f.zip"] = data;
        var dest = Path.Combine(dir.Path, "f.zip");
        await Assert.ThrowsAsync<IntegrityException>(() => Downloader(server).DownloadAsync(
            new DownloadSource(new Uri("https://github.com/f.zip"), null, false), dest, data.Length, new string('0', 64), _ => { }, default));
        Assert.False(File.Exists(dest));
        Assert.False(File.Exists(dest + ".part"));
    }

    [Fact]
    public async Task Speed_limit_holds_the_download_to_the_chosen_rate()
    {
        using var dir = new TempDir();
        var data = RandomNumberGenerator.GetBytes(1_000_000);
        var server = new FileServer();
        server.Files["https://github.com/f.zip"] = data;
        var waits = new List<TimeSpan>();
        var d = new FileDownloader(new HttpClient(server), (t, _) => { waits.Add(t); return Task.CompletedTask; })
        { MaxBytesPerSecond = () => 250_000 };
        await d.DownloadAsync(new DownloadSource(new Uri("https://github.com/f.zip"), null, false), Path.Combine(dir.Path, "f.zip"), data.Length,
            Convert.ToHexStringLower(SHA256.HashData(data)), _ => { }, default);
        // 1 MB at 250 KB/s: by the last chunk the downloader has to be holding back to about 4 seconds in total.
        Assert.InRange(waits.Max().TotalSeconds, 3.0, 4.05);

        waits.Clear();
        var unlimited = new FileDownloader(new HttpClient(server), (t, _) => { waits.Add(t); return Task.CompletedTask; }) { MaxBytesPerSecond = () => 0 };
        await unlimited.DownloadAsync(new DownloadSource(new Uri("https://github.com/f.zip"), null, false), Path.Combine(dir.Path, "g.zip"), data.Length,
            Convert.ToHexStringLower(SHA256.HashData(data)), _ => { }, default);
        Assert.Empty(waits);
    }

    [Fact]
    public async Task Plain_http_is_refused()
    {
        await Assert.ThrowsAsync<IntegrityException>(() => Downloader(new FileServer()).DownloadAsync(
            new DownloadSource(new Uri("http://github.com/f.zip"), null, false), "x", 1, new string('0', 64), _ => { }, default));
    }

    [Fact]
    public void Meter_reports_speed_and_time_left()
    {
        var t = new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero);
        var m = new TransferMeter(10_000_000, () => t);
        t += TimeSpan.FromSeconds(1); m.Add(1_000_000);
        t += TimeSpan.FromSeconds(1); m.Add(1_000_000);
        Assert.Equal(1_000_000, m.BytesPerSecond, 0);
        Assert.Equal(8, m.Remaining!.Value.TotalSeconds, 0);
    }
}

public class InstallerTests
{
    static GameInstaller Installer(MemoryLog log) => new(new FileDownloader(new HttpClient(new FileServer()), (_, _) => Task.CompletedTask), log);

    static async Task<InstallPackage> Load(Fixture fx, FileServer server, ReleaseInfo release) =>
        await new ReleasePackageLoader(new HttpClient(server), new[] { fx.Trusted }, "dmtvr").LoadAsync(release, "playtest", null, default);

    static GameInstaller InstallerFor(FileServer server) =>
        new(new FileDownloader(new HttpClient(server), (_, _) => Task.CompletedTask), new MemoryLog());

    [Fact]
    public async Task Fresh_install_downloads_verifies_and_lands_in_one_step()
    {
        using var fx = new Fixture();
        fx.MakeBuild();
        var m = fx.Pack();
        var (server, release) = fx.Serve();
        var package = await Load(fx, server, release);
        var target = Path.Combine(fx.Dir.Path, "Games", "D.M.TVR");
        var stages = new List<InstallStage>();
        await InstallerFor(server).InstallAsync(package, target, new SyncProgress(p => stages.Add(p.Stage)), default);

        foreach (var f in m.Files)
            Assert.Equal(File.ReadAllBytes(Path.Combine(fx.Build, f.Path)), File.ReadAllBytes(Path.Combine(target, f.Path)));
        Assert.False(Directory.Exists(Path.Combine(target, "Saves")));
        Assert.False(Directory.Exists(GameInstaller.StagingFor(target)));
        var state = InstallDetector.Inspect(target, InstallDetectorTests.Config());
        Assert.Equal(InstallStatus.Installed, state.Status);
        Assert.Equal("0.9.0", state.Version!.ToString());
        Assert.Contains(InstallStage.Downloading, stages);
        Assert.Equal(InstallStage.Done, stages[^1]);
    }

    [Fact]
    public async Task Tampered_pack_on_the_server_is_caught_and_nothing_is_installed()
    {
        using var fx = new Fixture();
        fx.MakeBuild();
        fx.Pack();
        var (server, release) = fx.Serve();
        var package = await Load(fx, server, release);
        var packUrl = server.Files.Keys.First(k => k.EndsWith("win64-pack-001.zip"));
        server.Files[packUrl][100] ^= 0xFF;   // same size, different bytes
        var target = Path.Combine(fx.Dir.Path, "Game");
        await Assert.ThrowsAsync<IntegrityException>(() => InstallerFor(server).InstallAsync(package, target, null, default));
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public async Task Replaced_manifest_without_the_private_key_is_refused()
    {
        using var fx = new Fixture();
        fx.MakeBuild();
        fx.Pack();
        var (server, release) = fx.Serve();
        var url = server.Files.Keys.First(k => k.EndsWith("/" + ReleaseAssets.Manifest));
        server.Files[url] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(server.Files[url]).Replace("DMTVR.exe", "DMTVR.ex_"));
        await Assert.ThrowsAsync<InvalidDataException>(() => Load(fx, server, release));
    }

    [Fact]
    public async Task Release_tag_must_match_the_manifest_version()
    {
        using var fx = new Fixture();
        fx.MakeBuild();
        fx.Pack("0.9.0");
        var (server, release) = fx.Serve("v0.9.1");
        await Assert.ThrowsAsync<IntegrityException>(() => Load(fx, server, release));
    }

    [Fact]
    public async Task Pack_with_an_unlisted_or_escaping_entry_is_refused()
    {
        using var fx = new Fixture();
        fx.MakeBuild();
        var m = fx.Pack();
        // Rebuild pack 000 with an extra "../escape.dll" entry, then re-sign so only the zip content is malicious.
        var first = m.Packs[0];
        var zipPath = Path.Combine(fx.Out, first.Name);
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Update))
        using (var w = new StreamWriter(zip.CreateEntry("../escape.dll").Open())) w.Write("x");
        var fixedPacks = m.Packs.Select(p => p.Name == first.Name ? p with { Size = new FileInfo(zipPath).Length, Sha256 = PackBuilder.HashFile(zipPath) } : p).ToArray();
        var evil = m with { Packs = fixedPacks };
        File.WriteAllBytes(Path.Combine(fx.Out, ReleaseAssets.Manifest), evil.ToBytes());
        File.WriteAllBytes(Path.Combine(fx.Out, ReleaseAssets.ManifestSignature), ManifestSignature.Sign(evil.ToBytes(), fx.Key, "test"));
        var (server, release) = fx.Serve();
        var target = Path.Combine(fx.Dir.Path, "Game");
        var ex = await Assert.ThrowsAsync<IntegrityException>(async () => await InstallerFor(server).InstallAsync(await Load(fx, server, release), target, null, default));
        Assert.Contains("doesn't list", ex.Message);
        Assert.False(File.Exists(Path.Combine(fx.Dir.Path, "escape.dll")));
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public async Task Cancel_leaves_no_game_folder()
    {
        using var fx = new Fixture();
        fx.MakeBuild();
        fx.Pack();
        var (server, release) = fx.Serve();
        var package = await Load(fx, server, release);
        var target = Path.Combine(fx.Dir.Path, "Game");
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(p => { if (p.Stage == InstallStage.Extracting) cts.Cancel(); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => InstallerFor(server).InstallAsync(package, target, progress, cts.Token));
        Assert.False(Directory.Exists(target));
    }

    [Fact]
    public async Task Non_empty_folder_and_full_disk_are_refused_before_downloading()
    {
        using var fx = new Fixture();
        fx.MakeBuild();
        var m = fx.Pack();
        var (server, release) = fx.Serve();
        var package = await Load(fx, server, release);
        var busy = Path.Combine(fx.Dir.Path, "Busy");
        Directory.CreateDirectory(busy);
        File.WriteAllText(Path.Combine(busy, "homework.docx"), "keep me");
        var before = server.Requests.Count;
        var e1 = await Assert.ThrowsAsync<IntegrityException>(() => InstallerFor(server).InstallAsync(package, busy, null, default));
        Assert.Contains("isn't empty", e1.Message);
        Assert.True(File.Exists(Path.Combine(busy, "homework.docx")));
        var e2 = await Assert.ThrowsAsync<IntegrityException>(() => InstallerFor(server).InstallAsync(package, Path.Combine(fx.Dir.Path, "New"), null, default, _ => 1000));
        Assert.Contains("Not enough space", e2.Message);
        Assert.Equal(before, server.Requests.Count);
    }
}

/// <summary>IProgress that reports synchronously (Progress&lt;T&gt; posts to a sync context).</summary>
public sealed class SyncProgress(Action<InstallProgress> on) : IProgress<InstallProgress>
{
    public void Report(InstallProgress value) => on(value);
}
