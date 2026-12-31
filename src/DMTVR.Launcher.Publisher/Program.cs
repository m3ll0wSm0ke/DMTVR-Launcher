using System.Security.Cryptography;
using DMTVR.Launcher.Core.Config;
using DMTVR.Launcher.Core.Manifest;
using DMTVR.Launcher.Core.SelfUpdate;
using DMTVR.Launcher.Core.Versioning;

// D.M.TVR release publisher (runs on the publisher's PC, never shipped to players).
//   keygen  --out <folder> --id <key-id>        create the manifest signing key pair (private key stays in <folder>)
//   pack    --build <folder> --version <semver> --channel <stable|playtest> --out <folder> --key <private.pem> --key-id <id>
//   verify  --dir <folder>                      check packs + manifest + signature against launcher.config.json
//   sign-launcher --exe <DMTVR Launcher.exe> --out <folder> --key <private.pem> --key-id <id>
//                                               copy the published launcher as DMTVR-Launcher.exe + signed launcher manifest

static string Arg(string[] a, string name, string? fallback = null)
{
    int i = Array.IndexOf(a, name);
    if (i >= 0 && i + 1 < a.Length) return a[i + 1];
    return fallback ?? throw new ArgumentException($"Missing {name}");
}

static LauncherConfig LoadConfig()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DMTVR.Launcher.slnx"))) dir = dir.Parent;
    if (dir is null) throw new InvalidOperationException("Run from inside the launcher repository.");
    using var f = File.OpenRead(Path.Combine(dir.FullName, "src", "DMTVR.Launcher.App", "launcher.config.json"));
    return LauncherConfig.Load(f);
}

try
{
    var cmd = args.FirstOrDefault() ?? "";
    switch (cmd)
    {
        case "keygen":
        {
            var outDir = Arg(args, "--out");
            var id = Arg(args, "--id");
            var file = Path.Combine(outDir, $"{id}.private.pem");
            if (File.Exists(file)) throw new InvalidOperationException($"{file} already exists; refusing to overwrite a signing key.");
            Directory.CreateDirectory(outDir);
            var (pem, pub) = ManifestSignature.CreateKeyPair();
            File.WriteAllText(file, pem);
            File.WriteAllText(Path.Combine(outDir, $"{id}.public.txt"), pub);
            Console.WriteLine($"private key: {file}  (keep it secret, never commit it)");
            Console.WriteLine($"public key ({id}): {pub}");
            return 0;
        }
        case "pack":
        {
            var config = LoadConfig();
            var version = Arg(args, "--version");
            if (!SemVersion.TryParse(version, out var v)) throw new ArgumentException("--version must be a semantic version (e.g. 0.9.0).");
            var channel = Arg(args, "--channel");
            if (!config.Channels.ContainsKey(channel)) throw new ArgumentException($"Unknown channel '{channel}'.");
            var outDir = Arg(args, "--out");
            if (Directory.Exists(outDir) && Directory.EnumerateFileSystemEntries(outDir).Any()) throw new InvalidOperationException($"{outDir} must be empty.");
            var keyId = Arg(args, "--key-id");
            if (config.ManifestKeys.All(k => k.Id != keyId)) throw new ArgumentException($"Key '{keyId}' is not trusted by launcher.config.json.");
            using var key = ECDsa.Create();
            key.ImportFromPem(File.ReadAllText(Arg(args, "--key")));

            var manifest = PackBuilder.Build(Arg(args, "--build"), outDir,
                new PackBuilder.Options(config.GameId, v!.ToString(), channel, args.Contains("--executable") ? Arg(args, "--executable") : config.GameExecutable, config.ProtectedPaths),
                Console.WriteLine);
            var bytes = manifest.ToBytes();
            File.WriteAllBytes(Path.Combine(outDir, "dmtvr-manifest.json"), bytes);
            File.WriteAllBytes(Path.Combine(outDir, "dmtvr-manifest.json.sig"), ManifestSignature.Sign(bytes, key, keyId));
            ManifestSignature.Verify(bytes, File.ReadAllBytes(Path.Combine(outDir, "dmtvr-manifest.json.sig")), config.ManifestKeys);
            Console.WriteLine($"OK {manifest.Version}: {manifest.Files.Count} files, {manifest.InstalledSize / 1e6:0} MB installed, " +
                              $"{manifest.Packs.Count} packs, {manifest.DownloadSize / 1e6:0} MB download.");
            return 0;
        }
        case "verify":
        {
            var config = LoadConfig();
            var dir = Arg(args, "--dir");
            var bytes = File.ReadAllBytes(Path.Combine(dir, "dmtvr-manifest.json"));
            ManifestSignature.Verify(bytes, File.ReadAllBytes(Path.Combine(dir, "dmtvr-manifest.json.sig")), config.ManifestKeys);
            var m = GameManifest.Parse(bytes, config.GameId);
            foreach (var p in m.Packs)
            {
                var path = Path.Combine(dir, p.Name);
                if (new FileInfo(path).Length != p.Size || PackBuilder.HashFile(path) != p.Sha256) throw new InvalidDataException($"{p.Name} does not match the manifest.");
            }
            Console.WriteLine($"verified {m.Version}: signature OK, {m.Packs.Count} packs OK.");
            return 0;
        }
        case "sign-launcher":
        {
            var config = LoadConfig();
            var exe = Arg(args, "--exe");
            var outDir = Arg(args, "--out");
            if (Directory.Exists(outDir) && Directory.EnumerateFileSystemEntries(outDir).Any()) throw new InvalidOperationException($"{outDir} must be empty.");
            var keyId = Arg(args, "--key-id");
            if (config.ManifestKeys.All(k => k.Id != keyId)) throw new ArgumentException($"Key '{keyId}' is not trusted by launcher.config.json.");
            // The version comes from the exe itself, so the manifest can never claim a different build.
            var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe);
            var version = (info.ProductVersion ?? "").Split('+')[0];
            if (!SemVersion.TryParse(version, out var v)) throw new InvalidDataException($"{exe} has no semantic product version ('{info.ProductVersion}').");
            using var key = ECDsa.Create();
            key.ImportFromPem(File.ReadAllText(Arg(args, "--key")));
            Directory.CreateDirectory(outDir);
            var target = Path.Combine(outDir, LauncherAssets.Exe);
            File.Copy(exe, target);
            var m = new LauncherManifest { Version = v!.ToString(), Size = new FileInfo(target).Length, Sha256 = PackBuilder.HashFile(target), Created = DateTimeOffset.UtcNow };
            var bytes = m.ToBytes();
            File.WriteAllBytes(Path.Combine(outDir, LauncherAssets.Manifest), bytes);
            File.WriteAllBytes(Path.Combine(outDir, LauncherAssets.ManifestSignature), ManifestSignature.Sign(bytes, key, keyId));
            ManifestSignature.Verify(bytes, File.ReadAllBytes(Path.Combine(outDir, LauncherAssets.ManifestSignature)), config.ManifestKeys);
            LauncherManifest.Parse(bytes);
            Console.WriteLine($"OK launcher {m.Version}: {m.Size / 1e6:0.0} MB, sha256 {m.Sha256[..12]}...");
            return 0;
        }
        default:
            Console.Error.WriteLine("usage: keygen | pack | verify | sign-launcher (see the comment at the top of Program.cs)");
            return 2;
    }
}
catch (Exception e) when (e is ArgumentException or InvalidOperationException or InvalidDataException or IOException or CryptographicException)
{
    Console.Error.WriteLine("error: " + e.Message);
    return 1;
}
