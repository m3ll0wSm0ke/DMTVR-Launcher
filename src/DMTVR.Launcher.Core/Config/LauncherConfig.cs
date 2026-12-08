using System.Text.Json;
using System.Text.Json.Serialization;

namespace DMTVR.Launcher.Core.Config;

/// <summary>A GitHub repository that holds releases for one channel.</summary>
public sealed record RepositoryRef(string Owner, string Repo, bool RequiresSignIn = false)
{
    public string WebUrl => $"https://github.com/{Owner}/{Repo}";
}

/// <summary>Community / website links. A null link is simply not shown: nothing is invented.</summary>
public sealed record LinkSet(string? GitHub, string? Discord, string? Website);

/// <summary>
/// The launcher's built-in configuration (launcher.config.json, embedded in the app). All repository
/// names, the game executable name and the links come from here, never from scattered constants.
/// </summary>
public sealed record LauncherConfig
{
    public required string GameId { get; init; }
    public required string GameName { get; init; }
    public required string Publisher { get; init; }
    public required string Description { get; init; }
    /// <summary>Executable path relative to the install folder (the Unity player).</summary>
    public required string GameExecutable { get; init; }
    /// <summary>Folder that must exist beside the executable for the folder to count as a D.M.TVR build.</summary>
    public required string GameDataFolder { get; init; }
    /// <summary>Paths inside the install folder that belong to the player (saves, logs, browser sign-ins): never deleted or replaced.</summary>
    public required IReadOnlyList<string> ProtectedPaths { get; init; }
    public required IReadOnlyDictionary<string, RepositoryRef> Channels { get; init; }
    public required RepositoryRef LauncherRepository { get; init; }
    public required LinkSet Links { get; init; }
    /// <summary>Public client ID of the D.M.TVR GitHub App (device-flow sign-in for private channels). Not a secret. Null = no sign-in.</summary>
    public string? GitHubAppClientId { get; init; }

    public bool CanSignIn => !string.IsNullOrWhiteSpace(GitHubAppClientId);

    /// <summary>Public keys whose signatures on release manifests the launcher accepts (key rotation: list old + new).</summary>
    public IReadOnlyList<Manifest.TrustedKey> ManifestKeys { get; init; } = Array.Empty<Manifest.TrustedKey>();

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static LauncherConfig Load(Stream stream)
    {
        var cfg = JsonSerializer.Deserialize<LauncherConfig>(stream, Json)
                  ?? throw new InvalidDataException("launcher.config.json is empty.");
        cfg.Validate();
        return cfg;
    }

    public void Validate()
    {
        if (!Install.PathGuard.IsSafeRelativePath(GameExecutable)) throw new InvalidDataException("GameExecutable must be a safe relative path.");
        if (!Install.PathGuard.IsSafeRelativePath(GameDataFolder)) throw new InvalidDataException("GameDataFolder must be a safe relative path.");
        if (!Channels.ContainsKey("stable")) throw new InvalidDataException("A 'stable' channel is required.");
        if (GitHubAppClientId is { } id && (id.Length is < 8 or > 64 || !id.All(char.IsAsciiLetterOrDigit)))
            throw new InvalidDataException("githubAppClientId is not a GitHub client ID.");
        foreach (var key in ManifestKeys)
        {
            if (string.IsNullOrWhiteSpace(key.Id)) throw new InvalidDataException("Every manifest key needs an id.");
            try
            {
                using var ec = System.Security.Cryptography.ECDsa.Create();
                ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(key.PublicKey), out _);
            }
            catch (Exception e) when (e is FormatException or System.Security.Cryptography.CryptographicException)
            {
                throw new InvalidDataException($"Manifest key '{key.Id}' is not a valid ECDSA public key.");
            }
        }
        if (ManifestKeys.Select(k => k.Id).Distinct().Count() != ManifestKeys.Count)
            throw new InvalidDataException("Manifest key ids must be unique.");
        foreach (var link in new[] { Links.GitHub, Links.Discord, Links.Website })
            if (link is not null && !IsHttpsUrl(link)) throw new InvalidDataException($"Links must be https URLs: '{link}'.");
    }

    public static bool IsHttpsUrl(string? s) =>
        Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(u.Host);
}
