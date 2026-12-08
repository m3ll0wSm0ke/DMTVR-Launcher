using DMTVR.Launcher.Core.Releases;
using DMTVR.Launcher.Core.Versioning;

namespace DMTVR.Launcher.Tests;

public class ArtworkTests
{
    static readonly byte[] Jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 5 };

    static ReleaseInfo Release(string tag, params (string name, long size)[] assets) =>
        new(SemVersion.Parse(tag.TrimStart('v')), tag, tag, "", DateTimeOffset.UtcNow, null, false,
            assets.Select((a, i) => new GitHubAsset { Id = i, Name = a.name, Size = a.size, BrowserDownloadUrl = $"https://github.com/o/r/releases/download/{tag}/{a.name}" }).ToList());

    [Fact]
    public async Task Background_comes_from_the_release_and_is_cached_and_replaced()
    {
        using var dir = new TempDir();
        var server = new FileServer();
        server.Files["https://github.com/o/r/releases/download/v1.0.0/launcher-background.jpg"] = Jpeg;
        var http = new HttpClient(server);
        var file = await ReleaseArtwork.BackgroundAsync(Release("v1.0.0", (ReleaseArtwork.BackgroundAsset, Jpeg.Length)), http, null, dir.Path, default);
        Assert.Equal(Jpeg, File.ReadAllBytes(file!));
        int requests = server.Requests.Count;
        Assert.Equal(file, await ReleaseArtwork.BackgroundAsync(Release("v1.0.0", (ReleaseArtwork.BackgroundAsset, Jpeg.Length)), http, null, dir.Path, default));
        Assert.Equal(requests, server.Requests.Count);                     // cached: no second download

        server.Files["https://github.com/o/r/releases/download/v1.1.0/launcher-background.jpg"] = Jpeg;
        var next = await ReleaseArtwork.BackgroundAsync(Release("v1.1.0", (ReleaseArtwork.BackgroundAsset, Jpeg.Length)), http, null, dir.Path, default);
        Assert.Single(Directory.GetFiles(dir.Path, "background-*"));       // the old one is removed
        Assert.True(File.Exists(next));
    }

    [Fact]
    public async Task No_asset_too_big_or_not_an_image_means_the_built_in_art()
    {
        using var dir = new TempDir();
        var server = new FileServer();
        var http = new HttpClient(server);
        Assert.Null(await ReleaseArtwork.BackgroundAsync(Release("v1.0.0", ("dmtvr-manifest.json", 10)), http, null, dir.Path, default));
        Assert.Null(await ReleaseArtwork.BackgroundAsync(Release("v1.0.0", (ReleaseArtwork.BackgroundAsset, ReleaseArtwork.MaxBytes + 1)), http, null, dir.Path, default));
        Assert.Empty(server.Requests);

        server.Files["https://github.com/o/r/releases/download/v2.0.0/launcher-background.jpg"] = "<script>"u8.ToArray();
        await Assert.ThrowsAsync<InvalidDataException>(() => ReleaseArtwork.BackgroundAsync(Release("v2.0.0", (ReleaseArtwork.BackgroundAsset, 8)), http, null, dir.Path, default));
        Assert.Empty(Directory.GetFiles(dir.Path));
    }
}
