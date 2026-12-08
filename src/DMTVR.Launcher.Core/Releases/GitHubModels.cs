using System.Text.Json.Serialization;

namespace DMTVR.Launcher.Core.Releases;

/// <summary>The fields of a GitHub release the launcher reads (REST "List releases").</summary>
public sealed record GitHubRelease
{
    [JsonPropertyName("id")] public long Id { get; init; }
    [JsonPropertyName("tag_name")] public string TagName { get; init; } = "";
    [JsonPropertyName("name")] public string? Name { get; init; }
    [JsonPropertyName("body")] public string? Body { get; init; }
    [JsonPropertyName("draft")] public bool Draft { get; init; }
    [JsonPropertyName("prerelease")] public bool Prerelease { get; init; }
    [JsonPropertyName("published_at")] public DateTimeOffset? PublishedAt { get; init; }
    [JsonPropertyName("html_url")] public string? HtmlUrl { get; init; }
    [JsonPropertyName("assets")] public List<GitHubAsset> Assets { get; init; } = new();
}

public sealed record GitHubAsset
{
    [JsonPropertyName("id")] public long Id { get; init; }
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("size")] public long Size { get; init; }
    [JsonPropertyName("state")] public string? State { get; init; }
    /// <summary>API URL; downloading it with Accept: application/octet-stream works for private repos with a token.</summary>
    [JsonPropertyName("url")] public string? ApiUrl { get; init; }
    [JsonPropertyName("browser_download_url")] public string? BrowserDownloadUrl { get; init; }
}
