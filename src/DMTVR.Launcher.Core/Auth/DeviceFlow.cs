using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DMTVR.Launcher.Core.Auth;

/// <summary>A GitHub user token for the private playtest channel. Lives only on the player's PC (encrypted by the app).</summary>
public sealed record GitHubToken(string AccessToken, DateTimeOffset? ExpiresUtc, string? RefreshToken, DateTimeOffset? RefreshExpiresUtc)
{
    public bool NeedsRefresh(DateTimeOffset now) => ExpiresUtc is { } e && e - now < TimeSpan.FromMinutes(5);
    public bool CanRefresh(DateTimeOffset now) => RefreshToken is not null && (RefreshExpiresUtc is null || RefreshExpiresUtc > now);
}

public sealed record DeviceCode(string Code, string UserCode, string VerificationUri, DateTimeOffset ExpiresUtc, TimeSpan Interval);

public sealed class DeviceFlowException(string message) : Exception(message);

/// <summary>
/// GitHub's OAuth device flow for a GitHub App: the launcher shows a short code, the player approves it on
/// github.com, and the launcher receives a token limited to what the app and the player can both see.
/// Needs only the app's public client ID: no client secret ships in the launcher. Device-flow tokens can be
/// refreshed without a secret too.
/// </summary>
public sealed class DeviceFlow
{
    const string CodeUrl = "https://github.com/login/device/code";
    const string TokenUrl = "https://github.com/login/oauth/access_token";
    readonly HttpClient m_Http;
    readonly string m_ClientId;
    readonly Func<DateTimeOffset> m_Now;
    readonly Func<TimeSpan, CancellationToken, Task> m_Delay;

    public DeviceFlow(HttpClient http, string clientId, Func<DateTimeOffset>? now = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        if (string.IsNullOrWhiteSpace(clientId)) throw new ArgumentException("A GitHub App client ID is required.", nameof(clientId));
        m_Http = http; m_ClientId = clientId;
        m_Now = now ?? (() => DateTimeOffset.UtcNow);
        m_Delay = delay ?? Task.Delay;
    }

    sealed record CodeResponse(
        [property: JsonPropertyName("device_code")] string? DeviceCode,
        [property: JsonPropertyName("user_code")] string? UserCode,
        [property: JsonPropertyName("verification_uri")] string? VerificationUri,
        [property: JsonPropertyName("expires_in")] int ExpiresIn,
        [property: JsonPropertyName("interval")] int Interval);

    sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int? ExpiresIn,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("refresh_token_expires_in")] int? RefreshExpiresIn,
        [property: JsonPropertyName("error")] string? Error,
        [property: JsonPropertyName("error_description")] string? ErrorDescription,
        [property: JsonPropertyName("interval")] int? Interval);

    async Task<T> PostAsync<T>(string url, Dictionary<string, string> form, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(form) };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var res = await m_Http.SendAsync(req, ct).ConfigureAwait(false);
        var body = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) throw new DeviceFlowException($"GitHub sign-in failed ({(int)res.StatusCode}).");
        try { return JsonSerializer.Deserialize<T>(body) ?? throw new DeviceFlowException("Empty answer from GitHub."); }
        catch (JsonException) { throw new DeviceFlowException("GitHub's sign-in answer could not be read."); }
    }

    public async Task<DeviceCode> StartAsync(CancellationToken ct)
    {
        var r = await PostAsync<CodeResponse>(CodeUrl, new() { ["client_id"] = m_ClientId }, ct).ConfigureAwait(false);
        if (r.DeviceCode is null || r.UserCode is null || r.VerificationUri is null)
            throw new DeviceFlowException("GitHub did not return a sign-in code. Is device flow enabled for the app?");
        if (!r.VerificationUri.StartsWith("https://github.com/", StringComparison.Ordinal))
            throw new DeviceFlowException("Unexpected sign-in address from GitHub.");
        return new DeviceCode(r.DeviceCode, r.UserCode, r.VerificationUri, m_Now().AddSeconds(r.ExpiresIn), TimeSpan.FromSeconds(Math.Max(5, r.Interval)));
    }

    /// <summary>Waits until the player approves (or denies, or the code expires) and returns the token.</summary>
    public async Task<GitHubToken> WaitForApprovalAsync(DeviceCode code, CancellationToken ct)
    {
        var interval = code.Interval;
        while (true)
        {
            if (m_Now() >= code.ExpiresUtc) throw new DeviceFlowException("The sign-in code expired. Try again.");
            await m_Delay(interval, ct).ConfigureAwait(false);
            var r = await PostAsync<TokenResponse>(TokenUrl, new()
            {
                ["client_id"] = m_ClientId,
                ["device_code"] = code.Code,
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
            }, ct).ConfigureAwait(false);
            switch (r.Error)
            {
                case null when r.AccessToken is not null: return ToToken(r);
                case "authorization_pending": continue;
                case "slow_down": interval = TimeSpan.FromSeconds(r.Interval ?? interval.TotalSeconds + 5); continue;
                case "expired_token": throw new DeviceFlowException("The sign-in code expired. Try again.");
                case "access_denied": throw new DeviceFlowException("Sign-in was cancelled on GitHub.");
                default: throw new DeviceFlowException(r.ErrorDescription ?? $"GitHub sign-in failed ({r.Error ?? "no token"}).");
            }
        }
    }

    public async Task<GitHubToken> RefreshAsync(GitHubToken token, CancellationToken ct)
    {
        if (!token.CanRefresh(m_Now())) throw new DeviceFlowException("Please sign in again.");
        var r = await PostAsync<TokenResponse>(TokenUrl, new()
        {
            ["client_id"] = m_ClientId,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = token.RefreshToken!,
        }, ct).ConfigureAwait(false);
        if (r.Error is not null || r.AccessToken is null) throw new DeviceFlowException("Please sign in again.");
        return ToToken(r);
    }

    GitHubToken ToToken(TokenResponse r)
    {
        var now = m_Now();
        return new GitHubToken(r.AccessToken!,
            r.ExpiresIn is > 0 ? now.AddSeconds(r.ExpiresIn.Value) : null,
            r.RefreshToken,
            r.RefreshExpiresIn is > 0 ? now.AddSeconds(r.RefreshExpiresIn.Value) : null);
    }
}
