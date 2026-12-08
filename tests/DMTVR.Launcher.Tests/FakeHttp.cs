using System.Net;

namespace DMTVR.Launcher.Tests;

/// <summary>An HttpMessageHandler that answers from a script and records every request.</summary>
public sealed class FakeHttp : HttpMessageHandler
{
    readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> m_Answers = new();
    public List<HttpRequestMessage> Requests { get; } = new();
    public List<string> Bodies { get; } = new();

    public FakeHttp Then(Func<HttpRequestMessage, HttpResponseMessage> answer) { m_Answers.Enqueue(answer); return this; }
    public FakeHttp Then(HttpStatusCode code, string body = "", Action<HttpResponseMessage>? edit = null) =>
        Then(_ => { var r = new HttpResponseMessage(code) { Content = new StringContent(body) }; edit?.Invoke(r); return r; });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add(request);
        Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct));
        if (m_Answers.Count == 0) throw new InvalidOperationException("Unexpected extra request: " + request.RequestUri);
        return m_Answers.Dequeue()(request);
    }

    public HttpClient Client(string version = "0.0.0-test")
    {
        var http = new HttpClient(this);
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"DMTVR-Launcher/{version}");
        return http;
    }
}

public static class Json
{
    public static string Release(string tag, bool draft = false, bool pre = false, string body = "Notes", params (string name, long size)[] assets)
    {
        var a = string.Join(",", assets.Select((x, i) =>
            $"{{\"id\":{i + 1},\"name\":\"{x.name}\",\"size\":{x.size},\"state\":\"uploaded\",\"url\":\"https://api.github.com/a/{i}\",\"browser_download_url\":\"https://github.com/d/{x.name}\"}}"));
        return $"{{\"id\":1,\"tag_name\":\"{tag}\",\"name\":\"{tag}\",\"body\":{System.Text.Json.JsonSerializer.Serialize(body)},\"draft\":{draft.ToString().ToLower()},\"prerelease\":{pre.ToString().ToLower()},\"published_at\":\"2026-12-08T18:00:00Z\",\"html_url\":\"https://github.com/o/r/releases/tag/{tag}\",\"assets\":[{a}]}}";
    }
    public static string List(params string[] releases) => "[" + string.Join(",", releases) + "]";
}
