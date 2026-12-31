using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DMTVR.Launcher.Core.Auth;
using DMTVR.Launcher.Core.Config;
using DMTVR.Launcher.Core.Install;
using DMTVR.Launcher.Core.Releases;

namespace DMTVR.Launcher.App.ViewModels;

/// <summary>Release discovery, update checks and the playtest sign-in.</summary>
public sealed partial class MainViewModel
{
    ReleaseService? m_Releases;
    Services.TokenStore? m_Tokens;
    HttpClient? m_Http;
    ReleaseCheck? m_LastCheck;
    GitHubToken? m_Token;
    CancellationTokenSource? m_SignInCts;

    public ObservableCollection<NoteLine> ReleaseNotesLines { get; } = new();
    [ObservableProperty] string latestVersionText = "Not checked";
    [ObservableProperty] string releaseTitle = "";
    [ObservableProperty] string releaseDate = "";
    [ObservableProperty] bool hasRelease;
    [ObservableProperty] string releaseMessage = "";
    [ObservableProperty] bool releaseMessageIsError;
    [ObservableProperty] bool isChecking;
    [ObservableProperty] string lastCheckedText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanPickVersion))] bool isSignedIn;
    [ObservableProperty] bool isSigningIn;
    [ObservableProperty] string signInCode = "";
    [ObservableProperty] string signInMessage = "";

    public bool CanUsePrivateChannels => m_Config.CanSignIn;
    /// <summary>More than one channel to pick from (today the game has one: the game repo's releases).</summary>
    /// <summary>The switch on the main screen: both versions need the sign-in.</summary>
    public bool CanPickVersion => HasChannelChoice && IsSignedIn;
    public bool HasChannelChoice => m_Config.Channels.Count > 1;
    /// <summary>The game's releases are private and the player isn't signed in yet.</summary>
    [ObservableProperty] bool needsSignIn;
    /// <summary>Signed in, but the launcher's GitHub App can't see the game repo: one button opens the page that fixes it.</summary>
    [ObservableProperty] bool needsAppAccess;
    public bool IsStableChannel { get => Channel == "stable"; set { if (value) SetChannel("stable"); } }
    public bool IsPlaytestChannel { get => Channel == "playtest"; set { if (value) SetChannel("playtest"); } }
    public string ChannelLabel => Channel == "stable" ? "Stable" : "Playtest";

    /// <summary>The channel actually in use: a sign-in channel falls back to stable when sign-in isn't set up.</summary>
    string Channel => m_Config.Channels.TryGetValue(m_Settings.Channel, out var r) && (!r.RequiresSignIn || m_Config.CanSignIn)
        ? m_Settings.Channel : "stable";

    public void AttachReleases(ReleaseService releases, Services.TokenStore tokens, HttpClient http)
    {
        m_Releases = releases; m_Tokens = tokens; m_Http = http;
        m_Token ??= m_Config.CanSignIn ? tokens.Load() : null;
        IsSignedIn = m_Token is not null;
        // Owner 2026-12-09: every launch checks GitHub for a new game build and a new launcher (ETag: cheap when nothing changed).
        _ = CheckAsync(force: true);
    }

    void SetChannel(string channel)
    {
        if (m_Settings.Channel == channel) return;
        if (IsInstalling)   // one thing at a time: a download belongs to the channel it was started on
        {
            OnPropertyChanged(nameof(IsStableChannel)); OnPropertyChanged(nameof(IsPlaytestChannel));
            return;
        }
        m_Settings.Channel = channel;
        m_LastCheck = null;               // the other channel's release must never be offered for this folder
        Save();
        Say(null);
        Refresh();
        OnPropertyChanged(nameof(IsStableChannel)); OnPropertyChanged(nameof(IsPlaytestChannel)); OnPropertyChanged(nameof(ChannelLabel));
        m_Log.Info($"Channel: {channel}");
        _ = CheckAsync(force: false);
    }

    [RelayCommand]
    Task CheckForUpdates() => CheckAsync(force: true);

    async Task CheckAsync(bool force)
    {
        if (m_Releases is null || IsChecking) return;
        var channel = Channel;
        var repo = m_Config.Channels[channel];
        IsChecking = true;
        try
        {
            string? token = null;
            if (repo.RequiresSignIn)
            {
                token = await ValidTokenAsync();
                NeedsSignIn = token is null;
                if (token is null) { ShowRelease(null, "D.M.TVR's builds are private on GitHub. Sign in with a GitHub account that has access to download them.", false); return; }
            }
            var check = await m_Releases.CheckAsync(channel, repo, includePreReleases: channel != "stable", token, force, CancellationToken.None);
            if (channel != Channel) return;   // the player picked the other channel meanwhile: asked again below
            if (check.Problem == FetchOutcome.Unauthorized) SignOut();
            m_LastCheck = check;
            NeedsAppAccess = check.Problem == FetchOutcome.NotFound && token is not null;
            if (check.Failed) ShowRelease(null, check.ProblemMessage, true);
            else if (check.Latest is null) ShowRelease(null, "No releases published on this channel yet.", false);
            else ShowRelease(check.Latest, check.Problem is null ? "" : $"Showing the last known release. {check.ProblemMessage}", check.Problem is not null);
            if (check.Latest is { HasWindowsBuild: false } && !check.Failed)
                m_Log.Info($"Latest release {check.Latest.Tag} has no launcher packages; it can't be installed from here.");
            await ShowNewerPlaytestAsync(channel, check, token, force);
        }
        finally
        {
            IsChecking = false;
            Refresh();
            if (channel != Channel) _ = CheckAsync(force: false);
        }
        MaybeAutoUpdate();
        await RefreshArtworkAsync();
        await CheckLauncherAsync(force);
    }

    /// <summary>
    /// The newest version comes up by itself (owner 2026-12-31): the first time a playtest build is newer than the stable one, the
    /// launcher goes to PLAYTEST. It has its own folder, so nothing is replaced, and going back to STABLE sticks.
    /// </summary>
    async Task ShowNewerPlaytestAsync(string channel, ReleaseCheck check, string? token, bool force)
    {
        if (channel != "stable" || m_Settings.PlaytestShown || token is null || check.Failed || IsInstalling
            || !m_Config.Channels.TryGetValue("playtest", out var repo)) return;
        var pre = await m_Releases!.CheckAsync("playtest", repo, includePreReleases: true, token, force, CancellationToken.None);
        if (Channel != "stable" || pre.Latest is not { IsPreRelease: true, HasWindowsBuild: true } newer
            || (check.Latest is { } old && !(newer.Version > old.Version))) return;
        m_Settings.PlaytestShown = true;
        SetChannel("playtest");
    }

    void ShowRelease(ReleaseInfo? r, string message, bool isError)
    {
        HasRelease = r is not null;
        ReleaseMessage = message;
        ReleaseMessageIsError = isError;
        ReleaseNotesLines.Clear();
        if (r is null) { LatestVersionText = isError ? "Unknown" : "None yet"; ReleaseTitle = ""; ReleaseDate = ""; return; }
        LatestVersionText = "v" + r.Version;
        // A version-number title reads "Version X"; a build name (the game repo's tags) is shown as it is.
        ReleaseTitle = r.Title.TrimStart('v', 'V') == r.Version.ToString() ? $"Version {r.Version}" : r.Title;
        ReleaseDate = (r.Published?.ToLocalTime().ToString("MMMM d, yyyy") ?? "") + (r.IsPreRelease ? "  ·  PLAYTEST" : "") + $"  ·  v{r.Version}";
        foreach (var line in ReleaseNotes.Parse(r.Notes, maxLines: 80)) ReleaseNotesLines.Add(line);
        if (ReleaseNotesLines.Count == 0) ReleaseNotesLines.Add(new NoteLine(NoteKind.Paragraph, "No release notes."));
    }

    /// <summary>Update-related part of the status line (called from Refresh).</summary>
    (string text, StatusTone tone)? UpdateStatus()
    {
        var latest = m_LastCheck?.Latest;
        LastCheckedText = m_LastCheck?.CheckedUtc is { } t ? "Checked " + Ago(DateTimeOffset.UtcNow - t) : "";
        if (latest is null) return null;
        if (m_Install.Status == InstallStatus.Installed && m_Install.Version is { } mine)
            return latest.Version > mine
                ? ($"Version {latest.Version} is available (you have {mine}).", StatusTone.Warn)
                : ("Ready to play. You have the latest version.", StatusTone.Good);
        if (m_Install.Status == InstallStatus.Unmanaged)
            return latest.HasWindowsBuild
                ? ($"This build was added by hand. Update checks every file against v{latest.Version} and downloads only what's different.", StatusTone.Warn)
                : ($"Ready to play. Latest release is v{latest.Version}; this hand-added build isn't verified yet.", StatusTone.Good);
        return null;
    }

    static string Ago(TimeSpan d) =>
        d.TotalSeconds < 60 ? "just now" : d.TotalMinutes < 60 ? $"{(int)d.TotalMinutes} min ago" : d.TotalHours < 24 ? $"{(int)d.TotalHours} h ago" : $"{(int)d.TotalDays} d ago";

    [RelayCommand]
    void OpenReleasePage()
    {
        var url = m_LastCheck?.Latest?.WebUrl;
        if (url is not null && url.StartsWith("https://github.com/", StringComparison.Ordinal)) m_Shell.OpenUrl(url);
    }

    // ---- playtest sign-in (GitHub device flow) --------------------------------------------------

    async Task<string?> ValidTokenAsync()
    {
        if (m_Token is null || m_Http is null || !m_Config.CanSignIn) return null;
        if (!m_Token.NeedsRefresh(DateTimeOffset.UtcNow)) return m_Token.AccessToken;
        try
        {
            m_Token = await new DeviceFlow(m_Http, m_Config.GitHubAppClientId!).RefreshAsync(m_Token, CancellationToken.None);
            m_Tokens!.Save(m_Token);
            return m_Token.AccessToken;
        }
        catch (Exception e) when (e is DeviceFlowException or HttpRequestException or TaskCanceledException)
        {
            m_Log.Warn($"Sign-in refresh failed: {e.Message}");
            if (e is DeviceFlowException) SignOut();
            return null;
        }
    }

    [RelayCommand]
    async Task SignIn()
    {
        if (!m_Config.CanSignIn || m_Http is null || IsSigningIn) return;
        IsSigningIn = true;
        SignInMessage = "";
        m_SignInCts = new CancellationTokenSource();
        try
        {
            var flow = new DeviceFlow(m_Http, m_Config.GitHubAppClientId!);
            var code = await flow.StartAsync(m_SignInCts.Token);
            SignInCode = code.UserCode;
            // Owner 2026-12-09: copy it so it can just be pasted on GitHub's page (Copy code puts it there again).
            var copied = m_Shell.CopyText(code.UserCode);
            SignInMessage = copied
                ? "The code is copied: paste it on the GitHub page that just opened, then approve D.M.TVR Launcher."
                : "Enter this code on the GitHub page that just opened, then approve D.M.TVR Launcher.";
            m_Shell.OpenUrl(code.VerificationUri);
            m_Token = await flow.WaitForApprovalAsync(code, m_SignInCts.Token);
            m_Tokens!.Save(m_Token);
            IsSignedIn = true;
            SignInMessage = "Signed in.";
            m_Log.Info("Signed in with GitHub (device flow).");
            await CheckAsync(force: true);
        }
        catch (OperationCanceledException) { SignInMessage = "Sign-in cancelled."; }
        catch (Exception e) when (e is DeviceFlowException or HttpRequestException)
        {
            SignInMessage = e.Message;
            m_Log.Warn($"Sign-in failed: {e.Message}");
        }
        finally { IsSigningIn = false; SignInCode = ""; m_SignInCts?.Dispose(); m_SignInCts = null; }
    }

    [RelayCommand]
    async Task SignInFromCard()
    {
        OpenSettings();
        await SignIn();
    }

    /// <summary>The controller reader failed (it stops; the launcher carries on).</summary>
    public void LogPadFailure(Exception e) => m_Log.Error("Controller navigation stopped after an error.", e);

    /// <summary>GitHub's page for the apps installed on your account (Configure, Repository access, add the game repo).</summary>
    [RelayCommand] void OpenAppAccess() => m_Shell.OpenUrl("https://github.com/settings/installations");

    [RelayCommand]
    void CopySignInCode()
    {
        if (string.IsNullOrEmpty(SignInCode)) return;
        SignInMessage = m_Shell.CopyText(SignInCode)
            ? "Copied. Paste it on the GitHub page, then approve D.M.TVR Launcher."
            : "Couldn't copy (the clipboard is busy); type the code instead.";
    }

    [RelayCommand] void CancelSignIn() => m_SignInCts?.Cancel();

    [RelayCommand]
    void SignOut()
    {
        m_Token = null;
        m_Tokens?.Clear();
        IsSignedIn = false;
        m_Log.Info("Signed out of GitHub.");
    }
}
