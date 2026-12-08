using System.Text.Json;
using DMTVR.Launcher.Core.Config;
using DMTVR.Launcher.Core.Install;

namespace DMTVR.Launcher.Tests;

public class InstallDetectorTests
{
    internal static LauncherConfig Config() => new()
    {
        GameId = "dmtvr", GameName = "D.M.TVR", Publisher = "m3ll0w", Description = "test",
        GameExecutable = "DMTVR.exe", GameDataFolder = "DMTVR_Data",
        ProtectedPaths = new[] { "Saves/", "Logs/" },
        Channels = new Dictionary<string, RepositoryRef> { ["stable"] = new("o", "r") },
        LauncherRepository = new("o", "l"),
        Links = new LinkSet("https://github.com/o/r", null, null),
    };

    static void FakeBuild(TempDir t) { t.File("DMTVR.exe"); t.File("DMTVR_Data/app.info", "m3ll0w"); }

    [Fact]
    public void No_folder_or_empty_folder_is_not_installed()
    {
        Assert.Equal(InstallStatus.NotInstalled, InstallDetector.Inspect(null, Config()).Status);
        using var t = new TempDir();
        Assert.Equal(InstallStatus.NotInstalled, InstallDetector.Inspect(t.Path, Config()).Status);
        Assert.Equal(InstallStatus.NotInstalled, InstallDetector.Inspect(Path.Combine(t.Path, "missing"), Config()).Status);
    }

    [Fact]
    public void A_build_without_a_record_is_unmanaged()
    {
        using var t = new TempDir();
        FakeBuild(t);
        var s = InstallDetector.Inspect(t.Path, Config());
        Assert.Equal(InstallStatus.Unmanaged, s.Status);
        Assert.EndsWith("DMTVR.exe", s.ExecutablePath);
    }

    [Fact]
    public void Exe_without_data_folder_is_not_a_build()
    {
        using var t = new TempDir();
        t.File("DMTVR.exe");
        Assert.Equal(InstallStatus.NotInstalled, InstallDetector.Inspect(t.Path, Config()).Status);
    }

    [Fact]
    public void A_record_with_files_is_installed_and_without_files_is_damaged()
    {
        using var t = new TempDir();
        t.File(InstallRecord.FileName, JsonSerializer.Serialize(new InstallRecord("0.9.0", "stable", DateTimeOffset.UtcNow, "DMTVR.exe")));
        Assert.Equal(InstallStatus.Damaged, InstallDetector.Inspect(t.Path, Config()).Status);
        FakeBuild(t);
        var s = InstallDetector.Inspect(t.Path, Config());
        Assert.Equal(InstallStatus.Installed, s.Status);
        Assert.Equal("0.9.0", s.Version!.ToString());
    }

    [Fact]
    public void A_record_pointing_outside_the_folder_is_rejected()
    {
        using var t = new TempDir();
        FakeBuild(t);
        t.File(InstallRecord.FileName, JsonSerializer.Serialize(new InstallRecord("0.9.0", "stable", DateTimeOffset.UtcNow, "../../evil.exe")));
        var s = InstallDetector.Inspect(t.Path, Config());
        Assert.Equal(InstallStatus.Damaged, s.Status);
        Assert.DoesNotContain("evil", s.ExecutablePath ?? "");
    }
}
