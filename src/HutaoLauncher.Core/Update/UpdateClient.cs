using System.IO.Compression;
using System.Security.Cryptography;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Update;

/// <summary>从 GitHub 检查和下载新版本。请求里没有账号或设备信息。</summary>
public sealed class UpdateClient(HttpClient http, IReadOnlyList<string> keys)
{
    private const string Repository = "https://github.com/qianmokano/HutaoLauncher";
    public const string DownloadPage = $"{Repository}/releases/latest";
    private const string ManifestUrl = $"{Repository}/releases/latest/download/update.json";
    private const int MaxManifestLength = 256 * 1024;

    /// <summary>这段时间内没有收到数据就算超时；不限制总时长，慢速网络也能下完。</summary>
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);

    /// <summary>GitHub 下载需要跟随跳转，所以不能和米哈游接口共用。不允许从 https 跳到 http 是默认行为。</summary>
    public static HttpClient CreateHttp() => new(new SocketsHttpHandler { UseCookies = false })
    {
        Timeout = Timeout.InfiniteTimeSpan,
        DefaultRequestHeaders = { { "User-Agent", "HutaoLauncher" } },
    };

    /// <summary>没有更新的版本时返回 null。</summary>
    public async Task<UpdateManifest?> CheckAsync(Version current, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await ReadAsync(ManifestUrl, MaxManifestLength, (x, _) =>
        {
            buffer.Write(x.Span);
            return ValueTask.CompletedTask;
        }, ct).ConfigureAwait(false);
        var manifest = UpdateManifest.Parse(System.Text.Encoding.UTF8.GetString(buffer.ToArray()), keys);
        return manifest.IsNewerThan(current) ? manifest : null;
    }

    /// <summary>下载、校验并解压到 <see cref="UpdateLayout.New"/>。</summary>
    public async Task DownloadAsync(UpdateManifest manifest, UpdateLayout layout, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        layout.ResetDownload();
        // 从写入到解压一直独占打开，校验之后文件不会被换掉
        await using var file = new FileStream(layout.Package, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.DeleteOnClose);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long total = 0;
        await ReadAsync(manifest.Url, manifest.Size, async (x, token) =>
        {
            hash.AppendData(x.Span);
            await file.WriteAsync(x, token).ConfigureAwait(false);
            total += x.Length;
            progress?.Report((double)total / manifest.Size);
        }, ct).ConfigureAwait(false);
        if (total != manifest.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(manifest.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("安装包校验失败，请重试。");

        file.Position = 0;
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        await Task.Run(() => zip.ExtractToDirectory(layout.New), ct).ConfigureAwait(false);
        layout.CheckPackage();
    }

    private async Task ReadAsync(string url, long limit, Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> write, CancellationToken ct)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stall.CancelAfter(StallTimeout);
        try
        {
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new ApiException(ApiException.Network, $"GitHub 返回 HTTP {(int)response.StatusCode}，请稍后重试。");
            await using var stream = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
            var buffer = new byte[1 << 16];
            long total = 0;
            int count;
            while ((count = await stream.ReadAsync(buffer, stall.Token).ConfigureAwait(false)) > 0)
            {
                if ((total += count) > limit)
                    throw new InvalidDataException("下载的内容比预期大，已停止。");
                await write(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
                stall.CancelAfter(StallTimeout);
            }
        }
        catch (HttpRequestException e)
        {
            throw new ApiException(ApiException.Network, $"无法连接 GitHub：{e.HttpRequestError}");
        }
        catch (HttpIOException e)
        {
            throw new ApiException(ApiException.Network, $"下载中断：{e.HttpRequestError}");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ApiException(ApiException.Network, "连接 GitHub 超时。");
        }
    }
}
