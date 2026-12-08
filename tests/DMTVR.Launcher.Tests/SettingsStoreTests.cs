using DMTVR.Launcher.Core.Config;
using DMTVR.Launcher.Core.Diagnostics;

namespace DMTVR.Launcher.Tests;

public class SettingsStoreTests
{
    [Fact]
    public void Missing_file_gives_defaults()
    {
        using var t = new TempDir();
        var s = new SettingsStore(Path.Combine(t.Path, "settings.json"), new MemoryLog()).Load();
        Assert.Null(s.InstallDirectory);
        Assert.Equal(DisplayMode.VirtualReality, s.DisplayMode);
    }

    [Fact]
    public void Settings_round_trip()
    {
        using var t = new TempDir();
        var file = Path.Combine(t.Path, "settings.json");
        var store = new SettingsStore(file, new MemoryLog());
        store.Save(new LauncherSettings { InstallDirectory = @"E:\Games\D.M.TVR", DisplayMode = DisplayMode.FlatScreen, LaunchArguments = "-screen-fullscreen 0" });
        var back = store.Load();
        Assert.Equal(@"E:\Games\D.M.TVR", back.InstallDirectory);
        Assert.Equal(DisplayMode.FlatScreen, back.DisplayMode);
        Assert.Equal("-screen-fullscreen 0", back.LaunchArguments);
        Assert.False(File.Exists(file + ".tmp"));
    }

    [Fact]
    public void Damaged_file_is_kept_aside_and_defaults_are_used()
    {
        using var t = new TempDir();
        var file = t.File("settings.json", "{ this is not json");
        var log = new MemoryLog();
        var s = new SettingsStore(file, log).Load();
        Assert.Null(s.InstallDirectory);
        Assert.False(File.Exists(file));
        Assert.Single(Directory.GetFiles(t.Path, "settings.json.damaged-*"));
        Assert.Contains(log.Lines, l => l.StartsWith("ERROR"));
    }

    [Fact]
    public void Bad_values_are_corrected_not_trusted()
    {
        using var t = new TempDir();
        var file = t.File("settings.json", "{\"InstallDirectory\":\"..\\\\..\\\\x\",\"DisplayMode\":\"FlatScreen\",\"LaunchArguments\":\"a\\u0007b\"}");
        var log = new MemoryLog();
        var s = new SettingsStore(file, log).Load();
        Assert.Null(s.InstallDirectory);
        Assert.Equal("", s.LaunchArguments);
        Assert.Equal(DisplayMode.FlatScreen, s.DisplayMode);
        Assert.Equal(2, log.Lines.Count(l => l.StartsWith("WARN")));
    }
}
