using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using DMTVR.Launcher.Core.Releases;

namespace DMTVR.Launcher.App.ViewModels;

/// <summary>The background: the built-in art, or the one the owner attached to the newest release.</summary>
public sealed partial class MainViewModel
{
    static readonly ImageSource BuiltInBackground = LoadImage(new Uri("pack://application:,,,/Assets/hero.jpg"));

    [ObservableProperty] ImageSource background = BuiltInBackground;
    string? m_BackgroundTag;

    async Task RefreshArtworkAsync()
    {
        var release = m_LastCheck?.Latest;
        if (release is null || m_Http is null || release.Tag == m_BackgroundTag) return;
        m_BackgroundTag = release.Tag;
        try
        {
            var token = m_Config.Channels[Channel].RequiresSignIn ? await ValidTokenAsync() : null;
            var file = await ReleaseArtwork.BackgroundAsync(release, m_Http, token, System.IO.Path.Combine(m_Paths.Root, "cache", "art"), CancellationToken.None);
            Background = file is null ? BuiltInBackground : LoadImage(new Uri(file));
            if (file is not null) m_Log.Info($"Background from release {release.Tag}.");
        }
        catch (Exception e) when (e is InvalidDataException or IOException or HttpRequestException or TaskCanceledException
                                       or NotSupportedException or FormatException or UnauthorizedAccessException or Core.Install.IntegrityException)
        {
            m_Log.Warn("Release background not used: " + e.Message);
            Background = BuiltInBackground;
        }
    }

    static ImageSource LoadImage(Uri uri)
    {
        var img = new BitmapImage();
        img.BeginInit();
        img.UriSource = uri;
        img.CacheOption = BitmapCacheOption.OnLoad;      // reads the file now; it isn't kept open
        img.DecodePixelWidth = 2560;                      // caps memory whatever size the image is
        img.EndInit();
        img.Freeze();
        return img;
    }
}
