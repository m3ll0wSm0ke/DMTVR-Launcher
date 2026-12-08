using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DMTVR.Launcher.Core.Setup;
using DMTVR.Launcher.Core.State;

namespace DMTVR.Launcher.App.ViewModels;

/// <summary>Installing the launcher itself for this user (no admin rights), and uninstalling it.</summary>
public sealed partial class MainViewModel
{
    LauncherSetup? m_Setup;
    string? m_SetupExe;
    DispatcherTimer? m_UninstallDisarm;

    [ObservableProperty] bool showInstallOffer;
    [ObservableProperty] bool desktopShortcut = true;
    [ObservableProperty] bool uninstallArmed;

    public bool IsLauncherInstalled => m_Setup is not null && m_Setup.IsRunningInstalled(m_SetupExe);
    public string LauncherInstallFolder => m_Setup?.Where.InstallDirectory ?? "";

    public void AttachSetup(LauncherSetup setup, string? currentExe)
    {
        m_Setup = setup;
        m_SetupExe = currentExe;
        // Not under Proton (Steam Deck): Steam's shortcut points at this exe, and Start menu/Apps entries mean nothing there.
        ShowInstallOffer = currentExe is not null && !setup.IsRunningInstalled(currentExe) && !m_Settings.KeepLauncherPortable
                           && !SetupLocations.IsWine();
        OnPropertyChanged(nameof(IsLauncherInstalled));
    }

    [RelayCommand]
    void InstallLauncher()
    {
        if (m_Setup is null || m_SetupExe is null) return;
        if (IsInstalling) { Say("Finish or pause the current download first.", StatusTone.Warn); Refresh(); return; }
        try
        {
            var exe = m_Setup.Install(m_SetupExe, LauncherVersion, m_Config.Publisher, m_Config.Links.Website ?? m_Config.Links.GitHub, DesktopShortcut);
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose();
            Application.Current?.Shutdown();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.COMException)
        {
            m_Log.Error("Launcher install failed.", e);
            Say("Couldn't install the launcher: " + e.Message + " You can keep using it from here.", StatusTone.Error);
            Refresh();
        }
    }

    [RelayCommand]
    void KeepPortable()
    {
        m_Settings.KeepLauncherPortable = true;
        Save();
        ShowInstallOffer = false;
        m_Log.Info("Player chose to run the launcher without installing it.");
    }

    /// <summary>Two clicks (the first arms it for 5 seconds), like the other things that can't be undone.</summary>
    [RelayCommand]
    void UninstallLauncher()
    {
        if (m_Setup is null || !IsLauncherInstalled) return;
        if (!UninstallArmed)
        {
            UninstallArmed = true;
            m_UninstallDisarm ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            m_UninstallDisarm.Tick -= Disarm;
            m_UninstallDisarm.Tick += Disarm;
            m_UninstallDisarm.Start();
            return;
        }
        UninstallArmed = false;
        if (IsInstalling) { Say("Finish or pause the current download first.", StatusTone.Warn); Refresh(); return; }
        m_Setup.Uninstall();
        Application.Current?.Shutdown();
    }

    void Disarm(object? sender, EventArgs e) { UninstallArmed = false; m_UninstallDisarm?.Stop(); }
}
