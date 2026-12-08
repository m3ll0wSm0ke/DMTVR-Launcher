using DMTVR.Launcher.Core.Install;

namespace DMTVR.Launcher.Core.Releases;

/// <summary>
/// Optional artwork the owner attaches to a release (no launcher rebuild needed): <c>launcher-background.jpg</c>
/// replaces the built-in background. Only from the channel's own repository over HTTPS, at most 8 MB, and only if it
/// really is a JPEG or PNG. Cached per release; anything wrong just means the built-in art.
/// </summary>
public static class ReleaseArtwork
{
    public const string BackgroundAsset = "launcher-background.jpg";
    public const long MaxBytes = 8L * 1024 * 1024;

    public static async Task<string?> BackgroundAsync(ReleaseInfo release, HttpClient http, string? token, string cacheDir, CancellationToken ct)
    {
        var asset = release.Assets.FirstOrDefault(a => a.Name == BackgroundAsset);
        if (asset is null || asset.Size <= 0 || asset.Size > MaxBytes) return null;
        var safeTag = new string(release.Tag.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' ? c : '_').ToArray());
        var file = Path.Combine(cacheDir, $"background-{safeTag}.img");
        if (File.Exists(file) && new FileInfo(file).Length == asset.Size) return file;

        var bytes = await ReleasePackageLoader.FetchSmallAsync(http, ReleasePackageLoader.SourceFor(asset, token), MaxBytes, ct).ConfigureAwait(false);
        if (!IsImage(bytes)) throw new InvalidDataException($"{BackgroundAsset} on {release.Tag} isn't a JPEG or PNG image.");
        Directory.CreateDirectory(cacheDir);
        foreach (var old in Directory.GetFiles(cacheDir, "background-*.img")) File.Delete(old);   // only the current one is kept
        var tmp = file + ".tmp";
        await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
        File.Move(tmp, file, overwrite: true);
        return file;
    }

    public static bool IsImage(ReadOnlySpan<byte> b) =>
        (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)                                    // JPEG
        || (b.Length > 8 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }));   // PNG
}
