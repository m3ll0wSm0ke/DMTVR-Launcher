using System.Text.Json;
using System.Text.Json.Serialization;
using DMTVR.Launcher.Core.Diagnostics;
using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.Manifest;
using DMTVR.Launcher.Core.Releases;
using DMTVR.Launcher.Core.Versioning;

namespace DMTVR.Launcher.Core.SelfUpdate;

/// <summary>Asset names of a launcher release on the launcher's own GitHub repository.</summary>
public static class LauncherAssets
{
    public const string Exe = "DMTVR-Launcher.exe";
    public const string Manifest = "launcher-manifest.json";
    public const string ManifestSignature = "launcher-manifest.json.sig";
}

/// <summary>Signed description of one launcher build: which file, how big, and its SHA-256.</summary>
public sealed record LauncherManifest
{
    public const string ProductId = "dmtvr-launcher";
    public const long MaxExeSize = 512L * 1024 * 1024;
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    [JsonPropertyName("schema")] public int Schema { get; init; } = 1;
    [JsonPropertyName("product")] public string Product { get; init; } = ProductId;
    [JsonPropertyName("version")] public string Version { get; init; } = "";
    [JsonPropertyName("file")] public string File { get; init; } = LauncherAssets.Exe;
    [JsonPropertyName("size")] public long Size { get; init; }
    [JsonPropertyName("sha256")] public string Sha256 { get; init; } = "";
    [JsonPropertyName("created")] public DateTimeOffset Created { get; init; }

    public byte[] ToBytes() => JsonSerializer.SerializeToUtf8Bytes(this, Json);

    public static LauncherManifest Parse(ReadOnlySpan<byte> json)
    {
        LauncherManifest? m;
        try { m = JsonSerializer.Deserialize<LauncherManifest>(json); }
        catch (JsonException e) { throw new InvalidDataException("Invalid launcher manifest: " + e.Message); }
        if (m is null) throw new InvalidDataException("Invalid launcher manifest: empty.");
        void Fail(string why) => throw new InvalidDataException("Invalid launcher manifest: " + why);
        if (m.Schema != 1) Fail($"schema {m.Schema} is not supported.");
        if (m.Product != ProductId) Fail($"it is for '{m.Product}'.");
        if (!SemVersion.TryParse(m.Version, out _)) Fail("version is not a semantic version.");
        if (m.File != LauncherAssets.Exe) Fail($"unexpected file '{m.File}'.");
        if (m.Size <= 0 || m.Size > MaxExeSize) Fail("bad size.");
        if (m.Sha256.Length != 64 || !m.Sha256.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')) Fail("bad checksum.");
        return m;
    }
}

/// <summary>A newer launcher, verified (signed manifest matches the release) and ready to download.</summary>
public sealed record LauncherUpdate(LauncherManifest Manifest, ReleaseInfo Release, DownloadSource Source)
{
    public SemVersion Version => SemVersion.Parse(Manifest.Version);
}

/// <summary>
/// Finds, downloads and installs a newer launcher from the launcher's public GitHub releases. The new exe is only used
/// after its size and SHA-256 match a manifest signed with a trusted key, so a swapped file on GitHub can't get in.
/// </summary>
public sealed class LauncherUpdater
{
    readonly HttpClient m_Http;
    readonly FileDownloader m_Downloader;
    readonly IReadOnlyList<TrustedKey> m_Keys;
    readonly ILog m_Log;
    readonly string m_WorkDir;
    readonly string? m_Token;

    /// <param name="token">Only for a private launcher repository (tests); the real one is public and needs none.</param>
    public LauncherUpdater(HttpClient http, FileDownloader downloader, IReadOnlyList<TrustedKey> keys, ILog log, string workDir, string? token = null)
    {
        m_Http = http; m_Downloader = downloader; m_Keys = keys; m_Log = log; m_WorkDir = workDir; m_Token = token;
    }

    /// <summary>The newer launcher in <paramref name="latest"/>, or null if it isn't newer than <paramref name="current"/>.</summary>
    public async Task<LauncherUpdate?> FindAsync(ReleaseInfo? latest, SemVersion current, CancellationToken ct)
    {
        if (latest is null || latest.Version.CompareTo(current) <= 0) return null;
        GitHubAsset Asset(string name) => latest.Assets.FirstOrDefault(a => a.Name == name)
            ?? throw new IntegrityException($"Launcher release {latest.Tag} has no {name}.");
        var exe = Asset(LauncherAssets.Exe);
        var bytes = await ReleasePackageLoader.FetchSmallAsync(m_Http, ReleasePackageLoader.SourceFor(Asset(LauncherAssets.Manifest), m_Token), 1 << 20, ct).ConfigureAwait(false);
        var sig = await ReleasePackageLoader.FetchSmallAsync(m_Http, ReleasePackageLoader.SourceFor(Asset(LauncherAssets.ManifestSignature), m_Token), 1 << 16, ct).ConfigureAwait(false);
        ManifestSignature.Verify(bytes, sig, m_Keys);
        var m = LauncherManifest.Parse(bytes);
        if (SemVersion.Parse(m.Version).CompareTo(latest.Version) != 0)
            throw new IntegrityException($"Launcher release {latest.Tag} carries the manifest of version {m.Version}.");
        if (exe.Size != m.Size) throw new IntegrityException("The launcher file on GitHub doesn't match its signed size.");
        return new LauncherUpdate(m, latest, ReleasePackageLoader.SourceFor(exe, m_Token));
    }

    /// <summary>Downloads the new launcher next to the launcher's data (resumable) and returns its verified path.</summary>
    public async Task<string> DownloadAsync(LauncherUpdate update, Action<double>? fraction, CancellationToken ct)
    {
        var dir = Path.Combine(m_WorkDir, "launcher-update", update.Manifest.Version);
        if (Directory.Exists(Path.GetDirectoryName(dir)!))
            foreach (var other in Directory.GetDirectories(Path.GetDirectoryName(dir)!))
                if (!string.Equals(other, dir, StringComparison.OrdinalIgnoreCase)) TryDelete(other);
        var file = Path.Combine(dir, LauncherAssets.Exe);
        long done = File.Exists(file + ".part") ? new FileInfo(file + ".part").Length : 0;
        await m_Downloader.DownloadAsync(update.Source, file, update.Manifest.Size, update.Manifest.Sha256,
            n => { done = Math.Max(0, done + n); fraction?.Invoke(Math.Min(1, (double)done / update.Manifest.Size)); }, ct).ConfigureAwait(false);
        m_Log.Info($"Launcher {update.Manifest.Version} downloaded and verified.");
        return file;
    }

    /// <summary>
    /// Puts <paramref name="newExe"/> where <paramref name="currentExe"/> is. The new exe is first copied next to the old
    /// one (<c>.new</c>, same folder, so what follows are two instant renames). Windows lets a running program be renamed,
    /// so the running launcher moves aside to <c>.old</c> (deleted on the next start) and the new one takes its name.
    /// If the new file can't be placed, the old one goes back.
    /// </summary>
    public static void Apply(string currentExe, string newExe)
    {
        var staged = currentExe + ".new";
        var old = currentExe + ".old";
        File.Copy(newExe, staged, overwrite: true);   // the slow part, while the current launcher is still in place
        if (File.Exists(old)) File.Delete(old);
        File.Move(currentExe, old);
        try { File.Move(staged, currentExe); }
        catch
        {
            File.Move(old, currentExe);
            throw;
        }
        try { File.Delete(newExe); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Puts the previous launcher back if the new one couldn't be started.</summary>
    public static bool Revert(string currentExe)
    {
        var old = currentExe + ".old";
        if (!File.Exists(old)) return false;
        File.Move(old, currentExe, overwrite: true);
        return true;
    }

    /// <summary>Removes the previous launcher left by an update (it can't be deleted while it is still running).</summary>
    public static void CleanUp(string currentExe)
    {
        foreach (var leftover in new[] { currentExe + ".old", currentExe + ".new" })
        {
            try { if (File.Exists(leftover)) File.Delete(leftover); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    static void TryDelete(string dir)
    {
        try { Directory.Delete(dir, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
