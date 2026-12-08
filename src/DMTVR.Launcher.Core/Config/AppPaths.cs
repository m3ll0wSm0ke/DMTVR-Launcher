namespace DMTVR.Launcher.Core.Config;

/// <summary>
/// Where the launcher keeps its own files. Per-user, no administrator rights needed.
/// DMTVR_LAUNCHER_HOME overrides the root (used by tests and for development on another drive).
/// </summary>
public sealed class AppPaths
{
    public string Root { get; }
    public string Logs => Path.Combine(Root, "logs");
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string DefaultInstallDirectory { get; }

    public AppPaths(string root, string defaultInstallDirectory)
    {
        Root = root;
        DefaultInstallDirectory = defaultInstallDirectory;
    }

    public static AppPaths FromEnvironment()
    {
        var home = Environment.GetEnvironmentVariable("DMTVR_LAUNCHER_HOME");
        if (!string.IsNullOrWhiteSpace(home) && Path.IsPathFullyQualified(home))
            return new AppPaths(Path.Combine(home, "Launcher"), Path.Combine(home, "Game"));
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new AppPaths(Path.Combine(local, "D.M.TVR Launcher"), Path.Combine(local, "D.M.TVR", "Game"));
    }

    public void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Logs);
    }
}
