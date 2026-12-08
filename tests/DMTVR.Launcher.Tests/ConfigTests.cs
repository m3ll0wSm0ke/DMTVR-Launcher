using System.Text;
using DMTVR.Launcher.Core.Config;

namespace DMTVR.Launcher.Tests;

public class ConfigTests
{
    static string ShippedConfig()
    {
        // The real file the app embeds: tests check what actually ships.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DMTVR.Launcher.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src", "DMTVR.Launcher.App", "launcher.config.json");
    }

    [Fact]
    public void Shipped_config_is_valid_and_has_no_invented_links()
    {
        using var f = File.OpenRead(ShippedConfig());
        var c = LauncherConfig.Load(f);
        Assert.Equal("DMTVR.exe", c.GameExecutable);
        Assert.Equal("DMTVR-Releases", c.Channels["stable"].Repo);
        Assert.True(c.Channels["playtest"].RequiresSignIn);
        Assert.Null(c.Links.Discord);   // owner has not given one yet
        Assert.Null(c.Links.Website);
        Assert.True(c.CanSignIn);       // the owner's "D.M.TVR Launcher" GitHub App
    }

    [Fact]
    public void Client_id_must_look_like_one()
    {
        var bad = ShippedText().Replace("\"githubAppClientId\": \"Iv23lixN6sgj0A6w6Ugw\"", "\"githubAppClientId\": \"<script>\"");
        Assert.Throws<InvalidDataException>(() => LauncherConfig.Load(new MemoryStream(Encoding.UTF8.GetBytes(bad))));
        var good = ShippedText().Replace("\"githubAppClientId\": \"Iv23lixN6sgj0A6w6Ugw\"", "\"githubAppClientId\": \"Iv23liAbCdEf123456\"");
        Assert.True(LauncherConfig.Load(new MemoryStream(Encoding.UTF8.GetBytes(good))).CanSignIn);
    }

    [Fact]
    public void Non_https_links_and_unsafe_paths_are_refused()
    {
        var bad = ShippedText().Replace("\"discord\": null", "\"discord\": \"http://example.com\"");
        Assert.Throws<InvalidDataException>(() => LauncherConfig.Load(new MemoryStream(Encoding.UTF8.GetBytes(bad))));
        var bad2 = ShippedText().Replace("\"gameExecutable\": \"DMTVR.exe\"", "\"gameExecutable\": \"../x.exe\"");
        Assert.Throws<InvalidDataException>(() => LauncherConfig.Load(new MemoryStream(Encoding.UTF8.GetBytes(bad2))));
    }

    static string ShippedText() => File.ReadAllText(ShippedConfig());
}
