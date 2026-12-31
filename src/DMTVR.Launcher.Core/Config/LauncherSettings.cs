using System.Text.Json;
using System.Text.Json.Serialization;
using DMTVR.Launcher.Core.Diagnostics;
using DMTVR.Launcher.Core.Install;

namespace DMTVR.Launcher.Core.Config;

public enum DisplayMode { VirtualReality, FlatScreen }

/// <summary>The player's settings (settings.json). Every field is validated on load.</summary>
public sealed class LauncherSettings
{
    public const int CurrentSchema = 1;
    public const int MaxLaunchArgumentsLength = 1024;

    public int Schema { get; set; } = CurrentSchema;
    /// <summary>Install folder; null until the player chooses one or the launcher installs the game.</summary>
    public string? InstallDirectory { get; set; }
    /// <summary>The playtest builds live in a folder of their own, so the stable game and its saves stay as they are.</summary>
    public string? PlaytestDirectory { get; set; }
    /// <summary>The game folder of a channel.</summary>
    public string? DirectoryFor(string channel) => channel == "stable" ? InstallDirectory : PlaytestDirectory;
    public void SetDirectoryFor(string channel, string? directory)
    {
        if (channel == "stable") InstallDirectory = directory;
        else PlaytestDirectory = directory;
    }
    public DisplayMode DisplayMode { get; set; } = DisplayMode.VirtualReality;
    /// <summary>Extra command-line arguments for the game, added after the launcher's own.</summary>
    public string LaunchArguments { get; set; } = "";
    /// <summary>"stable" (default) or another channel from the configuration, e.g. "playtest".</summary>
    public string Channel { get; set; } = "stable";
    /// <summary>The newest playtest version the launcher has switched to by itself: once per version line, then the player's choice counts.</summary>
    public bool PlaytestShown { get; set; }
    public bool AutoCheckForUpdates { get; set; } = true;
    /// <summary>When an update is found (and the game isn't running), start downloading it without a click.</summary>
    public bool AutoDownloadUpdates { get; set; }
    /// <summary>Download speed limit in MB/s; 0 = no limit.</summary>
    public int DownloadLimitMBps { get; set; }
    /// <summary>The player chose to keep running the launcher from where it is instead of installing it.</summary>
    public bool KeepLauncherPortable { get; set; }

    public static readonly int[] DownloadLimits = { 0, 1, 2, 5, 10, 25, 50, 100 };

    /// <summary>Fixes anything out of range; returns the list of corrections made (for the log).</summary>
    public List<string> Sanitize()
    {
        var fixes = new List<string>();
        if (Schema != CurrentSchema) { fixes.Add($"schema {Schema} -> {CurrentSchema}"); Schema = CurrentSchema; }
        if (InstallDirectory is not null && !PathGuard.IsUsableInstallDirectory(InstallDirectory, out var why))
        { fixes.Add($"install folder dropped ({why})"); InstallDirectory = null; }
        if (PlaytestDirectory is not null && !PathGuard.IsUsableInstallDirectory(PlaytestDirectory, out var whyNot))
        { fixes.Add($"playtest folder dropped ({whyNot})"); PlaytestDirectory = null; }
        if (!Enum.IsDefined(DisplayMode)) { fixes.Add("display mode reset"); DisplayMode = DisplayMode.VirtualReality; }
        LaunchArguments ??= "";
        if (LaunchArguments.Length > MaxLaunchArgumentsLength || LaunchArguments.Any(char.IsControl))
        { fixes.Add("launch arguments cleared (too long or control characters)"); LaunchArguments = ""; }
        if (string.IsNullOrWhiteSpace(Channel) || Channel.Length > 32 || !Channel.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'))
        { fixes.Add("channel reset to stable"); Channel = "stable"; }
        if (!DownloadLimits.Contains(DownloadLimitMBps)) { fixes.Add($"download limit {DownloadLimitMBps} reset to no limit"); DownloadLimitMBps = 0; }
        return fixes;
    }
}

/// <summary>Loads and saves settings.json; a damaged file is kept aside and replaced by defaults.</summary>
public sealed class SettingsStore
{
    readonly string m_File;
    readonly ILog m_Log;

    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
    };

    public SettingsStore(string file, ILog log) { m_File = file; m_Log = log; }

    public LauncherSettings Load()
    {
        if (!File.Exists(m_File)) return new LauncherSettings();
        try
        {
            var s = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(m_File), Json)
                    ?? throw new JsonException("null document");
            foreach (var fix in s.Sanitize()) m_Log.Warn($"Settings corrected: {fix}");
            return s;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            var aside = m_File + $".damaged-{DateTime.UtcNow:yyyyMMddHHmmss}";
            try { File.Move(m_File, aside); } catch (Exception) { /* keep going with defaults */ }
            m_Log.Error($"Settings file was damaged ({e.Message}); kept a copy at {aside} and started from defaults.");
            return new LauncherSettings();
        }
    }

    /// <summary>Writes to a temporary file first, then swaps it in, so a crash never leaves half a file.</summary>
    public void Save(LauncherSettings settings)
    {
        settings.Sanitize();
        Directory.CreateDirectory(Path.GetDirectoryName(m_File)!);
        var tmp = m_File + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Json));
        File.Move(tmp, m_File, overwrite: true);
    }

    public void Reset()
    {
        if (File.Exists(m_File)) File.Delete(m_File);
        m_Log.Info("Launcher configuration reset to defaults.");
    }
}
