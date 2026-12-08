using System.Net;
using DMTVR.Launcher.Core.Auth;

namespace DMTVR.Launcher.Tests;

public class DeviceFlowTests
{
    DateTimeOffset m_Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
    readonly List<TimeSpan> m_Waits = new();

    DeviceFlow Flow(FakeHttp f) => new(f.Client(), "Iv23liTEST", () => m_Now, (d, _) => { m_Waits.Add(d); m_Now += d; return Task.CompletedTask; });

    const string Code = "{\"device_code\":\"dc\",\"user_code\":\"ABCD-1234\",\"verification_uri\":\"https://github.com/login/device\",\"expires_in\":900,\"interval\":5}";

    [Fact]
    public async Task Pending_then_slow_down_then_approved()
    {
        var fake = new FakeHttp().Then(HttpStatusCode.OK, Code)
            .Then(HttpStatusCode.OK, "{\"error\":\"authorization_pending\"}")
            .Then(HttpStatusCode.OK, "{\"error\":\"slow_down\",\"interval\":10}")
            .Then(HttpStatusCode.OK, "{\"access_token\":\"ghu_a\",\"expires_in\":28800,\"refresh_token\":\"ghr_b\",\"refresh_token_expires_in\":15897600,\"token_type\":\"bearer\"}");
        var flow = Flow(fake);
        var code = await flow.StartAsync(default);
        Assert.Equal("ABCD-1234", code.UserCode);
        var token = await flow.WaitForApprovalAsync(code, default);
        Assert.Equal("ghu_a", token.AccessToken);
        Assert.Equal("ghr_b", token.RefreshToken);
        Assert.Equal(new[] { 5.0, 5.0, 10.0 }, m_Waits.Select(w => w.TotalSeconds));
        Assert.Contains("client_id=Iv23liTEST", fake.Bodies[0]);
        Assert.DoesNotContain("client_secret", string.Join("", fake.Bodies));
        Assert.Contains("grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Adevice_code", fake.Bodies[1]);
    }

    [Theory]
    [InlineData("access_denied", "cancelled")]
    [InlineData("expired_token", "expired")]
    public async Task Denied_or_expired_codes_stop_with_a_clear_message(string error, string expect)
    {
        var fake = new FakeHttp().Then(HttpStatusCode.OK, Code).Then(HttpStatusCode.OK, $"{{\"error\":\"{error}\"}}");
        var flow = Flow(fake);
        var ex = await Assert.ThrowsAsync<DeviceFlowException>(async () => await flow.WaitForApprovalAsync(await flow.StartAsync(default), default));
        Assert.Contains(expect, ex.Message);
    }

    [Fact]
    public async Task Code_expiry_is_enforced_locally()
    {
        var fake = new FakeHttp().Then(HttpStatusCode.OK, Code.Replace("\"expires_in\":900", "\"expires_in\":7"));
        for (int i = 0; i < 3; i++) fake.Then(HttpStatusCode.OK, "{\"error\":\"authorization_pending\"}");
        var flow = Flow(fake);
        await Assert.ThrowsAsync<DeviceFlowException>(async () => await flow.WaitForApprovalAsync(await flow.StartAsync(default), default));
    }

    [Fact]
    public async Task Foreign_verification_address_is_refused()
    {
        var fake = new FakeHttp().Then(HttpStatusCode.OK, Code.Replace("https://github.com/login/device", "https://evil.example/login"));
        await Assert.ThrowsAsync<DeviceFlowException>(() => Flow(fake).StartAsync(default));
    }

    [Fact]
    public async Task Refresh_needs_no_secret_and_expired_refresh_asks_for_sign_in()
    {
        var fake = new FakeHttp().Then(HttpStatusCode.OK, "{\"access_token\":\"ghu_new\",\"expires_in\":28800,\"refresh_token\":\"ghr_new\",\"refresh_token_expires_in\":15897600}");
        var old = new GitHubToken("ghu_old", m_Now.AddMinutes(1), "ghr_old", m_Now.AddDays(30));
        Assert.True(old.NeedsRefresh(m_Now));
        var fresh = await Flow(fake).RefreshAsync(old, default);
        Assert.Equal("ghu_new", fresh.AccessToken);
        Assert.Contains("grant_type=refresh_token", fake.Bodies[0]);
        Assert.DoesNotContain("client_secret", fake.Bodies[0]);

        var dead = new GitHubToken("x", m_Now.AddMinutes(-1), "ghr", m_Now.AddDays(-1));
        await Assert.ThrowsAsync<DeviceFlowException>(() => Flow(new FakeHttp()).RefreshAsync(dead, default));
    }
}
