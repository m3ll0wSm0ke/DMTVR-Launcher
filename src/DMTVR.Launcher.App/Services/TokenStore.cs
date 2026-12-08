using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DMTVR.Launcher.Core.Auth;
using DMTVR.Launcher.Core.Diagnostics;

namespace DMTVR.Launcher.App.Services;

/// <summary>
/// Keeps the player's GitHub sign-in on this PC only, encrypted with Windows DPAPI for the current Windows user
/// (another account or another PC cannot read it). Signing out deletes it.
/// </summary>
public sealed class TokenStore
{
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("m3ll0w.DMTVR.Launcher.github-token.v1");
    readonly string m_File;
    readonly ILog m_Log;

    public TokenStore(string folder, ILog log) { m_File = Path.Combine(folder, "github-signin.bin"); m_Log = log; }

    public GitHubToken? Load()
    {
        try
        {
            if (!File.Exists(m_File)) return null;
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(m_File), Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<GitHubToken>(plain);
        }
        catch (Exception e) when (e is CryptographicException or JsonException or IOException or UnauthorizedAccessException)
        {
            m_Log.Warn($"Saved GitHub sign-in could not be read ({e.GetType().Name}); signing out.");
            Clear();
            return null;
        }
    }

    public void Save(GitHubToken token)
    {
        var data = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(token), Entropy, DataProtectionScope.CurrentUser);
        var tmp = m_File + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, m_File, overwrite: true);
    }

    public void Clear()
    {
        try { if (File.Exists(m_File)) File.Delete(m_File); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
