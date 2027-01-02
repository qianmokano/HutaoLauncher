using System.Net;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Tests;

public sealed class OfficialImageTests : IDisposable
{
    private const string Url = "https://launcher-webstatic.mihoyo.com/a.webp";

    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>响应头正常，正文一直不来，和切换网络后静默断开的连接一样。</summary>
    private sealed class StalledContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => SerializeToStreamAsync(stream, context, default);

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct) => Task.Delay(Timeout.Infinite, ct);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private sealed class StalledHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StalledContent() });
    }

    [Fact]
    public async Task Gives_up_when_the_body_stalls()
    {
        using var http = new HttpClient(new StalledHandler());
        var download = OfficialImage.DownloadAsync(http, Url, Path.Combine(_dir, "a.img"), 1000, default, TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Empty(Directory.GetFiles(_dir));
    }
}
