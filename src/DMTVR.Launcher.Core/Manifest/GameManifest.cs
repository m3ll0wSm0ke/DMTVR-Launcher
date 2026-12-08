using System.Text.Json;
using System.Text.Json.Serialization;
using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.Releases;
using DMTVR.Launcher.Core.Versioning;

namespace DMTVR.Launcher.Core.Manifest;

/// <summary>One game file: where it goes, how big it is, its SHA-256, and which pack carries it.</summary>
public sealed record ManifestFile(
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("pack")] string Pack);

/// <summary>A downloadable package (a zip of some of the files), uploaded as one release asset.</summary>
public sealed record ManifestPack(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("sha256")] string Sha256);

/// <summary>
/// dmtvr-manifest.json: the complete, signed description of one game version. The launcher trusts nothing
/// about a release that this file (and its signature) does not vouch for. Format: docs/UPDATE_SYSTEM.md.
/// </summary>
public sealed record GameManifest
{
    public const int CurrentSchema = 1;
    /// <summary>GitHub's per-asset limit is 2 GiB; packs stay well under it.</summary>
    public const long MaxPackSize = 1_900L * 1024 * 1024;

    [JsonPropertyName("schema")] public int Schema { get; init; } = CurrentSchema;
    [JsonPropertyName("gameId")] public string GameId { get; init; } = "";
    [JsonPropertyName("version")] public string Version { get; init; } = "";
    [JsonPropertyName("channel")] public string Channel { get; init; } = "";
    [JsonPropertyName("platform")] public string Platform { get; init; } = "win64";
    [JsonPropertyName("created")] public DateTimeOffset Created { get; init; }
    [JsonPropertyName("executable")] public string Executable { get; init; } = "";
    [JsonPropertyName("protected")] public IReadOnlyList<string> Protected { get; init; } = Array.Empty<string>();
    [JsonPropertyName("packs")] public IReadOnlyList<ManifestPack> Packs { get; init; } = Array.Empty<ManifestPack>();
    [JsonPropertyName("files")] public IReadOnlyList<ManifestFile> Files { get; init; } = Array.Empty<ManifestFile>();

    [JsonIgnore] public long InstalledSize => Files.Sum(f => f.Size);
    [JsonIgnore] public long DownloadSize => Packs.Sum(p => p.Size);
    [JsonIgnore] public SemVersion SemVer => SemVersion.Parse(Version);

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Json);

    public static GameManifest Parse(ReadOnlySpan<byte> json, string expectedGameId)
    {
        GameManifest m;
        try { m = JsonSerializer.Deserialize<GameManifest>(json) ?? throw new InvalidDataException("Empty manifest."); }
        catch (JsonException e) { throw new InvalidDataException("The release manifest could not be read: " + e.Message); }
        m.Validate(expectedGameId);
        return m;
    }

    static bool IsSha256(string s) => s.Length == 64 && s.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    public void Validate(string expectedGameId)
    {
        void Fail(string why) => throw new InvalidDataException("Invalid release manifest: " + why);
        if (Schema != CurrentSchema) Fail($"schema {Schema} is not supported by this launcher (update the launcher).");
        if (GameId != expectedGameId) Fail($"it is for '{GameId}', not this game.");
        if (!SemVersion.TryParse(Version, out _)) Fail("version is not a semantic version.");
        if (Platform != "win64") Fail($"platform '{Platform}' is not Windows x64.");
        if (Packs.Count == 0 || Files.Count == 0) Fail("it lists no files.");
        if (Packs.Count > 900) Fail("too many packs.");

        var packs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in Packs)
        {
            if (!p.Name.StartsWith(ReleaseAssets.WindowsPackPrefix, StringComparison.Ordinal) || !p.Name.EndsWith(".zip", StringComparison.Ordinal)
                || !PathGuard.IsSafeRelativePath(p.Name) || p.Name.Contains('/') || p.Name.Contains('\\')) Fail($"bad pack name '{p.Name}'.");
            if (p.Size <= 0 || p.Size > MaxPackSize) Fail($"bad size for {p.Name}.");
            if (!IsSha256(p.Sha256)) Fail($"bad checksum for {p.Name}.");
            if (!packs.Add(p.Name)) Fail($"pack {p.Name} listed twice.");
        }

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // Windows paths are case-insensitive
        foreach (var f in Files)
        {
            if (!PathGuard.IsSafeRelativePath(f.Path) || f.Path.Contains('\\')) Fail($"unsafe file path '{f.Path}'.");
            if (f.Size < 0) Fail($"bad size for {f.Path}.");
            if (!IsSha256(f.Sha256)) Fail($"bad checksum for {f.Path}.");
            if (!packs.Contains(f.Pack)) Fail($"{f.Path} is in an unknown pack.");
            if (!paths.Add(f.Path)) Fail($"{f.Path} listed twice.");
            if (IsProtected(f.Path)) Fail($"{f.Path} is inside a protected player-data folder.");
            if (f.Path.StartsWith(".dmtvr", StringComparison.OrdinalIgnoreCase)) Fail($"{f.Path} uses a name the launcher keeps for itself.");
        }
        // A file may not also be a folder of another file ("a" and "a/b").
        foreach (var f in Files)
            for (int i = f.Path.IndexOf('/'); i > 0; i = f.Path.IndexOf('/', i + 1))
                if (paths.Contains(f.Path[..i])) Fail($"{f.Path[..i]} is both a file and a folder.");
        if (!PathGuard.IsSafeRelativePath(Executable) || !paths.Contains(Executable)) Fail("the game executable is not in the file list.");
        foreach (var p in Protected) if (string.IsNullOrWhiteSpace(p) || p.Contains("..") || Path.IsPathRooted(p)) Fail($"bad protected path '{p}'.");
    }

    /// <summary>True for paths that belong to the player (saves, logs, browser sign-ins): never written, never deleted.</summary>
    public bool IsProtected(string path) => ProtectedPaths.Matches(Protected, path);
}

public static class ProtectedPaths
{
    /// <summary>"Saves/" protects a folder, "DMTVR_Data/UWBCache*" a name prefix inside a folder.</summary>
    public static bool Matches(IEnumerable<string> patterns, string path)
    {
        path = path.Replace('\\', '/');
        foreach (var raw in patterns)
        {
            var p = raw.Replace('\\', '/');
            if (p.EndsWith('*'))
            {
                if (path.StartsWith(p[..^1], StringComparison.OrdinalIgnoreCase)) return true;
            }
            else if (p.EndsWith('/'))
            {
                if (path.StartsWith(p, StringComparison.OrdinalIgnoreCase) || path.Equals(p[..^1], StringComparison.OrdinalIgnoreCase)) return true;
            }
            else if (path.Equals(p, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
