using DMTVR.Launcher.Core.Config;
using DMTVR.Launcher.Core.Game;
using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.State;

namespace DMTVR.Launcher.Tests;

public class GameAndActionTests
{
    [Fact]
    public void Arguments_match_the_games_own_shortcuts()
    {
        var vr = GameLauncher.BuildArguments(DisplayMode.VirtualReality, @"E:\G", "");
        Assert.Equal(new[] { "-logFile", @"E:\G\Logs\Player.log" }, vr);
        var flat = GameLauncher.BuildArguments(DisplayMode.FlatScreen, @"E:\G", "-screen-width 1920 \"-x y\"");
        Assert.Equal(new[] { "-flat", "-logFile", @"E:\G\Logs\Player.log", "-screen-width", "1920", "-x y" }, flat);
    }

    [Fact]
    public void Tokenizer_rejects_broken_input()
    {
        Assert.Empty(GameLauncher.Tokenize("   "));
        Assert.Equal(new[] { "" }, GameLauncher.Tokenize("\"\""));
        Assert.Throws<ArgumentException>(() => GameLauncher.Tokenize("\"open"));
        Assert.Throws<ArgumentException>(() => GameLauncher.Tokenize("a\nb"));
    }

    [Fact]
    public void Running_check_ignores_other_paths() => Assert.False(GameLauncher.IsRunning(@"E:\nowhere\DMTVR.exe"));

    [Theory]
    [InlineData(InstallStatus.NotInstalled, PrimaryAction.LocateGame)]
    [InlineData(InstallStatus.Damaged, PrimaryAction.LocateGame)]
    [InlineData(InstallStatus.Unmanaged, PrimaryAction.Play)]
    [InlineData(InstallStatus.Installed, PrimaryAction.Play)]
    public void Without_download_features_only_real_actions_are_offered(InstallStatus install, PrimaryAction expected) =>
        Assert.Equal(expected, PrimaryActionResolver.Resolve(new LauncherSnapshot(install, false, UpdateAvailable: true, DownloadPaused: true)));

    [Fact]
    public void Running_game_wins_over_everything()
    {
        var s = new LauncherSnapshot(InstallStatus.Installed, true, Busy: true, UpdateAvailable: true, CanUpdate: true);
        Assert.Equal(PrimaryAction.Playing, PrimaryActionResolver.Resolve(s));
    }

    [Fact]
    public void With_capabilities_the_full_set_appears()
    {
        Assert.Equal(PrimaryAction.Install, PrimaryActionResolver.Resolve(new(InstallStatus.NotInstalled, false, CanInstall: true)));
        Assert.Equal(PrimaryAction.Repair, PrimaryActionResolver.Resolve(new(InstallStatus.Damaged, false, CanRepair: true)));
        Assert.Equal(PrimaryAction.DownloadUpdate, PrimaryActionResolver.Resolve(new(InstallStatus.Installed, false, UpdateAvailable: true, CanUpdate: true)));
        Assert.Equal(PrimaryAction.UpdateReady, PrimaryActionResolver.Resolve(new(InstallStatus.Installed, false, UpdateAvailable: true, UpdateStaged: true, CanUpdate: true)));
        Assert.Equal(PrimaryAction.ResumeDownload, PrimaryActionResolver.Resolve(new(InstallStatus.NotInstalled, false, DownloadPaused: true, CanInstall: true)));
        Assert.Equal(PrimaryAction.Busy, PrimaryActionResolver.Resolve(new(InstallStatus.Installed, false, Busy: true)));
    }
}
