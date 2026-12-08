using DMTVR.Launcher.Core.Diagnostics;
using DMTVR.Launcher.Core.Setup;

namespace DMTVR.Launcher.Tests;

public class SetupTests
{
    sealed class FakeSystem : ISetupSystem
    {
        public readonly List<string> Shortcuts = new();
        public UninstallEntry? Entry;
        public readonly List<string> Deleted = new();
        public IReadOnlyList<string>? LaterFiles;
        public string? LaterFolder;
        public void CreateShortcut(string linkPath, string targetExe, string description) => Shortcuts.Add(linkPath);
        public void DeleteFile(string path) => Deleted.Add(path);
        public void WriteUninstallEntry(UninstallEntry entry) => Entry = entry;
        public void RemoveUninstallEntry(string key) { if (Entry?.Key == key) Entry = null; }
        public void DeleteAfterExit(IReadOnlyList<string> files, string folderIfEmpty) { LaterFiles = files; LaterFolder = folderIfEmpty; }
    }

    static (LauncherSetup, FakeSystem, SetupLocations, string) Make(TempDir dir)
    {
        var where = new SetupLocations(Path.Combine(dir.Path, "Programs", "D.M.TVR Launcher"), Path.Combine(dir.Path, "Start"), Path.Combine(dir.Path, "Desktop"));
        var sys = new FakeSystem();
        var download = dir.File("Downloads/DMTVR-Launcher.exe", new string('x', 5000));
        return (new LauncherSetup(where, sys, new MemoryLog()), sys, where, download);
    }

    [Fact]
    public void Install_copies_the_exe_adds_shortcuts_and_an_uninstall_entry_without_admin_paths()
    {
        using var dir = new TempDir();
        var (setup, sys, where, download) = Make(dir);
        Assert.False(setup.IsRunningInstalled(download));

        var exe = setup.Install(download, "1.0.0", "m3ll0w", "https://github.com/o/r", desktopShortcut: true);
        Assert.Equal(where.InstalledExe, exe);
        Assert.Equal(File.ReadAllBytes(download), File.ReadAllBytes(exe));
        Assert.False(File.Exists(exe + ".installing"));
        Assert.True(setup.IsRunningInstalled(exe));
        Assert.Equal(new[] { where.StartMenuShortcut, where.DesktopShortcut }, sys.Shortcuts);
        Assert.Equal("D.M.TVR Launcher", sys.Entry!.DisplayName);
        Assert.Equal("1.0.0", sys.Entry.DisplayVersion);
        Assert.Equal($"\"{exe}\" --uninstall", sys.Entry.UninstallString);

        // Running the installed copy and "installing" again makes no sense.
        Assert.Throws<InvalidOperationException>(() => setup.Install(exe, "1.0.0", "m3ll0w", null, false));
    }

    [Fact]
    public void Install_without_desktop_shortcut_and_reinstall_over_an_older_copy()
    {
        using var dir = new TempDir();
        var (setup, sys, where, download) = Make(dir);
        Directory.CreateDirectory(where.InstallDirectory);
        File.WriteAllText(where.InstalledExe, "older launcher");
        setup.Install(download, "1.1.0", "m3ll0w", null, desktopShortcut: false);
        Assert.Equal(File.ReadAllBytes(download), File.ReadAllBytes(where.InstalledExe));
        Assert.Equal(new[] { where.StartMenuShortcut }, sys.Shortcuts);
    }

    [Fact]
    public void Uninstall_removes_only_the_launchers_own_files_never_a_folder_tree()
    {
        using var dir = new TempDir();
        var (setup, sys, where, download) = Make(dir);
        setup.Install(download, "1.0.0", "m3ll0w", null, true);
        setup.Uninstall();
        Assert.Null(sys.Entry);
        Assert.Contains(where.StartMenuShortcut, sys.Deleted);
        Assert.Contains(where.DesktopShortcut, sys.Deleted);
        Assert.All(sys.LaterFiles!, f => Assert.StartsWith(where.InstalledExe, f));
        Assert.Equal(where.InstallDirectory, sys.LaterFolder);
    }
}
