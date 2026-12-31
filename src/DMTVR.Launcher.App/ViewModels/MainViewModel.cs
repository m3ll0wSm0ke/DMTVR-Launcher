using System.Reflection;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DMTVR.Launcher.App.Services;
using DMTVR.Launcher.Core.Config;
using DMTVR.Launcher.Core.Diagnostics;
using DMTVR.Launcher.Core.Game;
using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.State;

namespace DMTVR.Launcher.App.ViewModels;

public enum StatusTone { Neutral, Good, Warn, Error }

public sealed partial class MainViewModel : ObservableObject
{
    readonly LauncherConfig m_Config;
    readonly LauncherSettings m_Settings;
    readonly SettingsStore m_Store;
    readonly AppPaths m_Paths;
    readonly ILog m_Log;
    readonly IShell m_Shell;
    readonly DispatcherTimer m_Poll;
    readonly DispatcherTimer m_ResetConfirmTimer;
    InstallState m_Install;
    PrimaryAction m_Action;
    bool m_GameRunning;
    string? m_Message;
    StatusTone m_MessageTone;

    public MainViewModel(LauncherConfig config, LauncherSettings settings, SettingsStore store, AppPaths paths, ILog log, IShell shell)
    {
        m_Config = config; m_Settings = settings; m_Store = store; m_Paths = paths; m_Log = log; m_Shell = shell;
        m_Install = InstallDetector.Inspect(settings.DirectoryFor(settings.Channel), config);
        launchArguments = settings.LaunchArguments;

        m_Poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        m_Poll.Tick += (_, _) => Refresh();
        m_Poll.Start();
        m_ResetConfirmTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        m_ResetConfirmTimer.Tick += (_, _) => { m_ResetConfirmTimer.Stop(); ResetArmed = false; };
        Refresh();
    }

    // ---- static text -------------------------------------------------------------------------
    public string GameName => m_Config.GameName;
    public string Description => m_Config.Description;
    public string Publisher => m_Config.Publisher;
    public string LauncherVersion { get; } =
        typeof(MainViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";
    public string Copyright => $"© {DateTime.Now.Year} {m_Config.Publisher}";
    public bool HasGitHub => m_Config.Links.GitHub is not null;
    public bool HasDiscord => m_Config.Links.Discord is not null;
    public bool HasWebsite => m_Config.Links.Website is not null;

    // ---- live state ---------------------------------------------------------------------------
    [ObservableProperty] string primaryLabel = "";
    [ObservableProperty] bool primaryEnabled;
    [ObservableProperty] string statusText = "";
    [ObservableProperty] StatusTone statusTone;
    [ObservableProperty] string installedVersionText = "";
    [ObservableProperty] string installFolderText = "";
    [ObservableProperty] string freeSpaceText = "";
    [ObservableProperty] bool canOpenGameFolder;
    [ObservableProperty] bool isSettingsOpen;
    [ObservableProperty] string launchArguments;
    [ObservableProperty] string? launchArgumentsError;
    [ObservableProperty] bool resetArmed;

    public bool IsVrMode
    {
        get => m_Settings.DisplayMode == DisplayMode.VirtualReality;
        set { if (value) SetMode(DisplayMode.VirtualReality); }
    }
    public bool IsFlatMode
    {
        get => m_Settings.DisplayMode == DisplayMode.FlatScreen;
        set { if (value) SetMode(DisplayMode.FlatScreen); }
    }

    /// <summary>The folder of the channel in use: stable and playtest builds never share one.</summary>
    string? GameDirectory { get => m_Settings.DirectoryFor(Channel); set => m_Settings.SetDirectoryFor(Channel, value); }
    string DefaultGameDirectory => Channel == "stable" ? m_Paths.DefaultInstallDirectory
        : m_Settings.InstallDirectory is { } stable && Path.GetPathRoot(stable) is { Length: 3 } drive && !SamePath(drive, Path.GetPathRoot(m_Paths.DefaultInstallDirectory))
            ? Path.Combine(drive, "D.M.TVR Playtest")   // the drive the player chose for the game, not the Windows one
            : m_Paths.DefaultInstallDirectory + " Playtest";

    void SetMode(DisplayMode mode)
    {
        if (m_Settings.DisplayMode == mode) return;
        m_Settings.DisplayMode = mode;
        Save();
        OnPropertyChanged(nameof(IsVrMode));
        OnPropertyChanged(nameof(IsFlatMode));
        m_Log.Info($"Display mode: {mode}");
    }

    public void Refresh()
    {
        m_Install = InstallDetector.Inspect(GameDirectory, m_Config);
        bool wasRunning = m_GameRunning;
        m_GameRunning = m_Install.ExecutablePath is not null && GameLauncher.IsAnyRunning(m_Install.ExecutablePath, m_Install.Directory);
        if (wasRunning && !m_GameRunning) { m_Log.Info("Game closed."); Say(null); }

        bool updateAvailable = UpdateAvailable || HandBuildUpdate;
        m_Action = PrimaryActionResolver.Resolve(new LauncherSnapshot(m_Install.Status, m_GameRunning,
            Busy: IsInstalling, UpdateAvailable: updateAvailable, DownloadPaused: ResumableJob is not null,
            CanInstall: CanInstallLatest, CanUpdate: updateAvailable, CanRepair: CanRepairNow, NeedsRepair: NeedsRepair));
        PrimaryLabel = m_Action == PrimaryAction.Busy ? m_BusyLabel : PrimaryActionResolver.Label(m_Action);
        PrimaryEnabled = m_Action is not (PrimaryAction.Playing or PrimaryAction.Busy);

        InstalledVersionText = m_Install.Status switch
        {
            InstallStatus.Installed => "v" + m_Install.Record!.Version,
            InstallStatus.Unmanaged => "Unverified build",
            InstallStatus.Damaged => "Needs attention",
            _ => "Not installed",
        };
        var dir = GameDirectory;
        InstallFolderText = dir ?? "No folder chosen";
        CanOpenGameFolder = dir is not null && Directory.Exists(dir);
        FreeSpaceText = FreeSpace(dir ?? DefaultGameDirectory);

        var update = UpdateStatus();
        if (IsInstalling) { StatusText = ProgressStageText; StatusTone = StatusTone.Good; }
        else if (m_Message is not null) { StatusText = m_Message; StatusTone = m_MessageTone; }
        else if (m_GameRunning) { StatusText = "D.M.TVR is running."; StatusTone = StatusTone.Good; }
        else if (JobStatus() is { } js) { StatusText = js.text; StatusTone = js.tone; }
        else if (update is { } u) { StatusText = u.text; StatusTone = u.tone; }
        else
        {
            StatusText = m_Install.Status switch
            {
                InstallStatus.Installed => "Ready to play.",
                InstallStatus.Unmanaged => "Ready to play. This build was added by hand, so its version isn't verified yet.",
                InstallStatus.Damaged => m_Install.Detail,
                _ => CanInstallLatest
                    ? $"D.M.TVR {m_LastCheck!.Latest!.Version} is ready to install."
                    : "Already have a D.M.TVR build? Locate its folder to play from the launcher.",
            };
            StatusTone = m_Install.Status switch
            {
                InstallStatus.Installed => StatusTone.Good,
                InstallStatus.Unmanaged => StatusTone.Good,
                InstallStatus.Damaged => StatusTone.Warn,
                _ => StatusTone.Neutral,
            };
        }
        RefreshInstallExtras();
    }

    static string FreeSpace(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrEmpty(root)) return "";
            var drive = new DriveInfo(root);
            return drive.IsReady ? $"{drive.AvailableFreeSpace / 1e9:0.#} GB free on {drive.Name.TrimEnd('\\')}" : "";
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { return ""; }
    }

    void Say(string? message, StatusTone tone = StatusTone.Neutral) { m_Message = message; m_MessageTone = tone; }

    // ---- commands -----------------------------------------------------------------------------
    [RelayCommand]
    void Primary()
    {
        switch (m_Action)
        {
            case PrimaryAction.Play: Play(); break;
            case PrimaryAction.LocateGame: LocateGame(); break;
            case PrimaryAction.Install: _ = OpenInstallAsync(); break;
            case PrimaryAction.DownloadUpdate:
                if (m_Install.Status == InstallStatus.Unmanaged) _ = VerifyAndRepairAsync(repair: true);
                else _ = StartUpdateAsync();
                break;
            case PrimaryAction.ResumeDownload: _ = ResumeAsync(); break;
            case PrimaryAction.Repair: _ = VerifyAndRepairAsync(repair: true); break;
        }
        Refresh();
    }

    void Play()
    {
        try
        {
            var exe = GameLauncher.ExecutableFor(m_Settings.DisplayMode, m_Install.ExecutablePath!, m_Install.Directory!);
            var args = GameLauncher.BuildArguments(m_Settings.DisplayMode, m_Install.Directory!, m_Settings.LaunchArguments, exe);
            using var p = GameLauncher.Start(exe, m_Install.Directory!, args);
            m_Log.Info($"Started game (pid {p.Id}) with: {string.Join(' ', args)}");
            Say(m_Settings.DisplayMode == DisplayMode.FlatScreen ? "Starting D.M.TVR on your monitor..." : "Starting D.M.TVR in VR...", StatusTone.Good);
            m_GameRunning = true;
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
        {
            m_Log.Error("Could not start the game.", e);
            Say($"Couldn't start the game: {e.Message}", StatusTone.Error);
        }
    }

    [RelayCommand]
    void LocateGame()
    {
        var picked = m_Shell.PickFolder("Choose the folder that contains DMTVR.exe", GameDirectory);
        if (picked is null) return;
        if (!PathGuard.IsUsableInstallDirectory(picked, out var why)) { Say(why, StatusTone.Error); Refresh(); return; }
        var state = InstallDetector.Inspect(picked, m_Config);
        if (state.Status == InstallStatus.NotInstalled)
        {
            Say($"That folder doesn't contain {m_Config.GameExecutable} and {m_Config.GameDataFolder}.", StatusTone.Error);
            Refresh();
            return;
        }
        GameDirectory = picked;
        Save();
        m_Log.Info($"Game folder set to {picked} ({state.Status}).");
        Say(null);
        Refresh();
    }

    [RelayCommand] void OpenSettings() { Refresh(); IsSettingsOpen = true; }
    [RelayCommand] void CloseSettings() { IsSettingsOpen = false; ResetArmed = false; RollbackArmed = false; }
    [RelayCommand] void OpenGitHub() { if (m_Config.Links.GitHub is { } u) m_Shell.OpenUrl(u); }
    [RelayCommand] void OpenDiscord() { if (m_Config.Links.Discord is { } u) m_Shell.OpenUrl(u); }
    [RelayCommand] void OpenWebsite() { if (m_Config.Links.Website is { } u) m_Shell.OpenUrl(u); }
    [RelayCommand] void OpenGameFolder() { if (GameDirectory is { } d) m_Shell.OpenFolder(d); }
    [RelayCommand] void OpenLogs() => m_Shell.OpenFolder(m_Paths.Logs);

    partial void OnLaunchArgumentsChanged(string value)
    {
        try
        {
            if (value.Length > LauncherSettings.MaxLaunchArgumentsLength) throw new ArgumentException("Too long.");
            GameLauncher.Tokenize(value);
            LaunchArgumentsError = null;
            m_Settings.LaunchArguments = value;
            Save();
        }
        catch (ArgumentException e) { LaunchArgumentsError = e.Message; }
    }

    [RelayCommand]
    void ResetConfiguration()
    {
        if (!ResetArmed) { ResetArmed = true; m_ResetConfirmTimer.Start(); return; }
        m_ResetConfirmTimer.Stop();
        ResetArmed = false;
        m_Store.Reset();
        var defaults = new LauncherSettings();
        m_Settings.InstallDirectory = defaults.InstallDirectory;
        m_Settings.PlaytestDirectory = defaults.PlaytestDirectory;
        m_Settings.DisplayMode = defaults.DisplayMode;
        m_Settings.LaunchArguments = defaults.LaunchArguments;
        LaunchArguments = "";
        OnPropertyChanged(nameof(IsVrMode));
        OnPropertyChanged(nameof(IsFlatMode));
        Say("Launcher settings were reset. Your game files were not touched.", StatusTone.Neutral);
        Refresh();
    }

    void Save()
    {
        try { m_Store.Save(m_Settings); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            m_Log.Error("Could not save settings.", e);
            Say("Couldn't save your settings (see the logs).", StatusTone.Error);
        }
    }
}
