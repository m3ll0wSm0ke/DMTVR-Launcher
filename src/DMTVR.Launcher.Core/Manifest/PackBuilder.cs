using System.IO.Compression;
using System.Security.Cryptography;
using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.Releases;

namespace DMTVR.Launcher.Core.Manifest;

/// <summary>Turns a Unity build folder into release packs + manifest (publisher side).</summary>
public static class PackBuilder
{
    /// <summary>Never shipped, whatever the build folder contains: player data, debug info, the owner's dev key.</summary>
    public static readonly string[] AlwaysExcluded =
    {
        "Saves/", "Logs/", "DMTVR_Data/UWBCache*", "DMTVR_BurstDebugInformation_DoNotShip/", "DMTVR_BackUpThisFolder_ButDontShipItWithYourGame/",
        InstallRecord.FileName, ".dmtvr-manifest.json*", ".dmtvr-staging/", ".dmtvr/",
    };

    /// <summary>Packs hold about this much (uncompressed) so updates and retries re-fetch small pieces.</summary>
    public const long DefaultTargetPackBytes = 384L * 1024 * 1024;

    public sealed record Options(string GameId, string Version, string Channel, string Executable, IReadOnlyList<string> Protected,
                                 long TargetPackBytes = DefaultTargetPackBytes);

    public static GameManifest Build(string buildDir, string outDir, Options o, Action<string>? progress = null)
    {
        buildDir = Path.GetFullPath(buildDir);
        Directory.CreateDirectory(outDir);
        var files = Directory.EnumerateFiles(buildDir, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(buildDir, f).Replace('\\', '/'))
            .Where(p => !ProtectedPaths.Matches(AlwaysExcluded, p) && !ProtectedPaths.Matches(o.Protected, p))
            .Where(p => !Path.GetFileName(p).StartsWith("DevKey", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();
        foreach (var p in files)
            if (!PathGuard.IsSafeRelativePath(p)) throw new InvalidDataException($"Unsupported file name in the build: {p}");
        if (!files.Contains(o.Executable)) throw new InvalidDataException($"{o.Executable} is not in {buildDir}.");

        // Group files into packs in path order (stable between versions, which keeps updates small).
        var groups = new List<List<string>>();
        long current = 0;
        foreach (var p in files)
        {
            long size = new FileInfo(Path.Combine(buildDir, p)).Length;
            // A new pack when none is open yet, when this file would overfill the open one, or when the file is big on its own.
            if (groups.Count == 0 || (current > 0 && current + size > o.TargetPackBytes) || size > o.TargetPackBytes) { groups.Add(new()); current = 0; }
            groups[^1].Add(p);
            current += size;
        }

        var manifestFiles = new List<ManifestFile>();
        var packs = new List<ManifestPack>();
        for (int i = 0; i < groups.Count; i++)
        {
            var name = $"{ReleaseAssets.WindowsPackPrefix}{i:D3}.zip";
            var zipPath = Path.Combine(outDir, name);
            progress?.Invoke($"pack {i + 1}/{groups.Count}: {name} ({groups[i].Count} files)");
            using (var zip = new ZipArchive(File.Create(zipPath), ZipArchiveMode.Create))
            {
                foreach (var p in groups[i])
                {
                    var src = Path.Combine(buildDir, p);
                    var entry = zip.CreateEntry(p, CompressionLevel.Optimal);
                    entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    using var input = File.OpenRead(src);
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    using (var output = entry.Open())
                    {
                        var buf = new byte[1 << 20];
                        int n;
                        while ((n = input.Read(buf)) > 0) { hash.AppendData(buf, 0, n); output.Write(buf, 0, n); }
                    }
                    manifestFiles.Add(new ManifestFile(p, input.Length, Convert.ToHexStringLower(hash.GetHashAndReset()), name));
                }
            }
            var info = new FileInfo(zipPath);
            if (info.Length > GameManifest.MaxPackSize)
                throw new InvalidDataException($"{name} is {info.Length / 1e9:0.00} GB, over the per-pack limit (a single game file is too large).");
            packs.Add(new ManifestPack(name, info.Length, HashFile(zipPath)));
        }

        return new GameManifest
        {
            GameId = o.GameId, Version = o.Version, Channel = o.Channel, Created = DateTimeOffset.UtcNow,
            Executable = o.Executable, Protected = o.Protected, Packs = packs, Files = manifestFiles,
        };
    }

    public static string HashFile(string path)
    {
        using var f = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(f));
    }
}
