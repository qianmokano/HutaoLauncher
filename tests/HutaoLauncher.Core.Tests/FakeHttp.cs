using System.Net;
using System.Text;

namespace HutaoLauncher.Core.Tests;

/// <summary>记录请求并返回预设的响应，不访问网络。</summary>
internal sealed class FakeHttp(Func<HttpRequestMessage, string, string> respond) : HttpMessageHandler
{
    public const string TraceId = "trace:test";

    public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

    public HttpClient Client => new(this);

    public static string Ok(string data) => $$"""{"retcode":0,"message":"OK","data":{{data}}}""";

    public static string Error(int code, string message = "error") => $$"""{"retcode":{{code}},"message":"{{message}}","data":null}""";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        lock (Requests)
            Requests.Add((request, body));
        return new HttpResponseMessage(HttpStatusCode.OK) { Headers = { { "x-trace-id", TraceId } }, Content = new StringContent(respond(request, body), Encoding.UTF8, "application/json") };
    }
}
