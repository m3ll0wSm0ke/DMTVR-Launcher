using System.Text.Json;
using DMTVR.Launcher.Core.Config;
using DMTVR.Launcher.Core.Game;
using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.Releases;

namespace DMTVR.Launcher.Tests;

/// <summary>D.M.TVR 2.0 (Unreal): two programs, a playtest channel and a folder of its own.</summary>
public class UnrealBuildTests
{
    static void Build(TempDir t) { t.File("Headset/DMTVR.exe"); t.File("Flat/DMTVRFlat.exe"); }

    [Fact]
    public void Both_programs_make_a_build_and_the_mode_picks_one()
    {
        using var t = new TempDir();
        t.File("Headset/DMTVR.exe");
        Assert.Equal(InstallStatus.NotInstalled, InstallDetector.Inspect(t.Path, InstallDetectorTests.Config()).Status);
        Build(t);
        var s = InstallDetector.Inspect(t.Path, InstallDetectorTests.Config());
        Assert.Equal(InstallStatus.Unmanaged, s.Status);
        Assert.EndsWith("DMTVR.exe", GameLauncher.ExecutableFor(DisplayMode.VirtualReality, s.ExecutablePath!, t.Path));
        Assert.EndsWith("DMTVRFlat.exe", GameLauncher.ExecutableFor(DisplayMode.FlatScreen, s.ExecutablePath!, t.Path));
    }

    [Fact]
    public void An_installed_one_needs_no_unity_folder()
    {
        using var t = new TempDir();
        t.File(InstallRecord.FileName, JsonSerializer.Serialize(new InstallRecord("2.0.0-pre.1", "playtest", DateTimeOffset.UtcNow, GameLauncher.HeadsetExe)));
        Assert.Equal(InstallStatus.Damaged, InstallDetector.Inspect(t.Path, InstallDetectorTests.Config()).Status);
        Build(t);
        Assert.Equal(InstallStatus.Installed, InstallDetector.Inspect(t.Path, InstallDetectorTests.Config()).Status);
    }

    [Fact]
    public void Unity_arguments_are_not_given_to_unreal()
    {
        using var t = new TempDir();
        Build(t);
        var exe = GameLauncher.ExecutableFor(DisplayMode.FlatScreen, Path.Combine(t.Path, "Headset", "DMTVR.exe"), t.Path);
        Assert.Equal(new[] { "-x" }, GameLauncher.BuildArguments(DisplayMode.FlatScreen, t.Path, "-x", exe));
        Assert.Contains("-flat", GameLauncher.BuildArguments(DisplayMode.FlatScreen, t.Path, "", Path.Combine(t.Path, "DMTVR.exe")));
        Assert.Equal(Path.Combine(t.Path, "DMTVR.exe"), GameLauncher.ExecutableFor(DisplayMode.FlatScreen, Path.Combine(t.Path, "DMTVR.exe"), t.Path));
    }

    [Fact]
    public void Each_channel_has_its_own_folder()
    {
        var s = new LauncherSettings { InstallDirectory = @"E:\Games\D.M.TVR" };
        s.SetDirectoryFor("playtest", @"E:\Games\D.M.TVR Playtest");
        Assert.Equal(@"E:\Games\D.M.TVR", s.DirectoryFor("stable"));
        Assert.Equal(@"E:\Games\D.M.TVR Playtest", s.DirectoryFor("playtest"));
        s.PlaytestDirectory = @"E:\";
        Assert.NotEmpty(s.Sanitize());
        Assert.Null(s.PlaytestDirectory);
        Assert.Equal(@"E:\Games\D.M.TVR", s.InstallDirectory);
    }

    [Fact]
    public void A_pre_release_is_only_offered_to_those_who_picked_playtest()
    {
        GitHubRelease[] all = JsonSerializer.Deserialize<GitHubRelease[]>("""
            [ { "tag_name": "v2.0.0-pre.1", "prerelease": true, "assets": [] },
              { "tag_name": "aaaa-start", "assets": [ { "name": "dmtvr-version-0.10.0.txt", "size": 7 } ] } ]
            """)!;
        Assert.Equal("0.10.0", ReleaseSelector.Latest(all, includePreReleases: false)!.Version.ToString());
        Assert.Equal("2.0.0-pre.1", ReleaseSelector.Latest(all, includePreReleases: true)!.Version.ToString());
    }
}
