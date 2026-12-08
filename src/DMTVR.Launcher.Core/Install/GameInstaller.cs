using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using DMTVR.Launcher.Core.Diagnostics;
using DMTVR.Launcher.Core.Manifest;

namespace DMTVR.Launcher.Core.Install;

/// <summary>A verified release, ready to install: its signed manifest and where each pack comes from.</summary>
public sealed record InstallPackage(GameManifest Manifest, byte[] ManifestBytes, byte[] SignatureBytes, string Channel,
                                    Func<ManifestPack, DownloadSource> SourceFor);

/// <summary>
/// First-time install: download every pack (resumable, verified), extract into a staging folder beside the
/// install folder, verify every file against the manifest, then move the finished folder into place in one step.
/// A failure or cancel never leaves a half-installed game where the player expects one.
/// </summary>
public sealed class GameInstaller
{
    readonly FileDownloader m_Downloader;
    readonly ILog m_Log;
    public const long DiskMargin = 512L * 1024 * 1024;

    public GameInstaller(FileDownloader downloader, ILog log) { m_Downloader = downloader; m_Log = log; }

    public static string StagingFor(string installDir) => Path.GetFullPath(installDir).TrimEnd(Path.DirectorySeparatorChar) + ".dmtvr-staging";

    /// <summary>Bytes needed on the install drive (downloads + installed files + a margin).</summary>
    public static long SpaceNeeded(GameManifest m) => m.DownloadSize + m.InstalledSize + DiskMargin;

    /// <summary>Empty string if the folder can take a fresh install, otherwise why not.</summary>
    public static string CheckTarget(string installDir, GameManifest m, Func<string, long?>? freeSpace = null)
    {
        if (!PathGuard.IsUsableInstallDirectory(installDir, out var why)) return why;
        if (Directory.Exists(installDir) && Directory.EnumerateFileSystemEntries(installDir).Any())
            return "That folder isn't empty. Choose an empty folder, or a new one (the launcher creates it).";
        var free = (freeSpace ?? FreeBytes)(installDir);
        if (free is { } f && f < SpaceNeeded(m))
            return $"Not enough space: {Gb(SpaceNeeded(m))} needed, {Gb(f)} free.";
        return "";
    }

    static string Gb(long b) => $"{b / 1e9:0.0} GB";

    public static long? FreeBytes(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root)) return null;
            var d = new DriveInfo(root);
            return d.IsReady ? d.AvailableFreeSpace : null;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return null; }
    }

    public async Task InstallAsync(InstallPackage package, string installDir, IProgress<InstallProgress>? progress, CancellationToken ct,
                                   Func<string, long?>? freeSpace = null)
    {
        var m = package.Manifest;
        installDir = Path.GetFullPath(installDir);
        var problem = CheckTarget(installDir, m, freeSpace);
        if (problem.Length > 0) throw new IntegrityException(problem);

        var staging = StagingFor(installDir);
        var packsDir = Path.Combine(staging, "packs");
        var gameDir = Path.Combine(staging, "game");
        if (Directory.Exists(gameDir)) Directory.Delete(gameDir, recursive: true);   // an earlier attempt's half-extracted files
        Directory.CreateDirectory(packsDir);
        Directory.CreateDirectory(gameDir);
        m_Log.Info($"Installing {m.GameId} {m.Version} ({m.Packs.Count} packs, {m.DownloadSize / 1e6:0} MB) into {installDir}");

        var meter = new TransferMeter(m.DownloadSize);
        void Report(InstallStage stage, string detail) =>
            progress?.Report(new InstallProgress(stage, meter.Done, meter.Total, meter.BytesPerSecond, meter.Remaining, detail));
        Report(InstallStage.Preparing, "Preparing");

        var byPack = m.Files.GroupBy(f => f.Pack).ToDictionary(g => g.Key, g => g.ToList());
        for (int i = 0; i < m.Packs.Count; i++)
        {
            var pack = m.Packs[i];
            var packFile = Path.Combine(packsDir, pack.Name);
            var label = $"Downloading package {i + 1} of {m.Packs.Count}";
            Report(InstallStage.Downloading, label);
            await m_Downloader.DownloadAsync(package.SourceFor(pack), packFile, pack.Size, pack.Sha256,
                n => { meter.Add(n); Report(InstallStage.Downloading, label); }, ct).ConfigureAwait(false);

            Report(InstallStage.Extracting, $"Unpacking package {i + 1} of {m.Packs.Count}");
            await Task.Run(() => Extract(packFile, byPack.GetValueOrDefault(pack.Name) ?? new(), gameDir, ct), ct).ConfigureAwait(false);
            File.Delete(packFile);   // verified + unpacked: free the space
        }

        Report(InstallStage.Verifying, "Checking every file");
        foreach (var f in m.Files)
        {
            var path = PathGuard.ResolveUnder(gameDir, f.Path);
            if (!File.Exists(path) || new FileInfo(path).Length != f.Size) throw new IntegrityException($"{f.Path} is missing after unpacking.");
        }

        Report(InstallStage.Finishing, "Finishing");
        File.WriteAllBytes(Path.Combine(gameDir, ".dmtvr-manifest.json"), package.ManifestBytes);
        File.WriteAllBytes(Path.Combine(gameDir, ".dmtvr-manifest.json.sig"), package.SignatureBytes);
        File.WriteAllText(Path.Combine(gameDir, InstallRecord.FileName),
            JsonSerializer.Serialize(new InstallRecord(m.Version, package.Channel, DateTimeOffset.UtcNow, m.Executable)));

        ct.ThrowIfCancellationRequested();
        if (Directory.Exists(installDir)) Directory.Delete(installDir);   // empty (checked above)
        Directory.CreateDirectory(Path.GetDirectoryName(installDir)!);
        Directory.Move(gameDir, installDir);                                // same drive: one atomic rename
        TryDelete(staging);
        m_Log.Info($"Installed {m.Version} into {installDir}.");
        Report(InstallStage.Done, "Installed");
    }

    /// <summary>Unpacks one pack. Only entries the manifest lists for this pack are written, each checked by size and SHA-256.</summary>
    internal static void Extract(string packFile, List<ManifestFile> expected, string gameDir, CancellationToken ct)
    {
        var wanted = expected.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        using var zip = ZipFile.OpenRead(packFile);
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.FullName.EndsWith('/')) continue;   // folder entries carry no data
            if (!wanted.TryGetValue(entry.FullName, out var f))
                throw new IntegrityException($"Package {Path.GetFileName(packFile)} contains a file the manifest doesn't list: {entry.FullName}");
            if (!seen.Add(f.Path)) throw new IntegrityException($"{f.Path} appears twice in a package.");
            var target = PathGuard.ResolveUnder(gameDir, f.Path);   // never outside the staging folder
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using (var input = entry.Open())
            using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[1 << 20];
                long total = 0;
                int n;
                while ((n = input.Read(buffer)) > 0)
                {
                    total += n;
                    if (total > f.Size) throw new IntegrityException($"{f.Path} is larger than the manifest says.");
                    hash.AppendData(buffer, 0, n);
                    output.Write(buffer, 0, n);
                }
                if (total != f.Size) throw new IntegrityException($"{f.Path} is smaller than the manifest says.");
                if (Convert.ToHexStringLower(hash.GetHashAndReset()) != f.Sha256) throw new IntegrityException($"{f.Path} failed its checksum.");
            }
        }
        var missing = expected.FirstOrDefault(f => !seen.Contains(f.Path));
        if (missing is not null) throw new IntegrityException($"{missing.Path} is missing from {Path.GetFileName(packFile)}.");
    }

    static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
