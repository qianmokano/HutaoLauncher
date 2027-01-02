namespace HutaoLauncher.Core.Web;

/// <summary>从米哈游官方地址下载图片。</summary>
internal static class OfficialImage
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    /// <summary>不是官方域名、太大或不是图片时返回 false；网络和文件错误由调用方处理，超时抛出 <see cref="OperationCanceledException"/>。</summary>
    /// <param name="timeout">整个下载的时限，测试时缩短。</param>
    public static async Task<bool> DownloadAsync(HttpClient http, string? url, string file, int maxBytes, CancellationToken ct, TimeSpan? timeout = null)
    {
        if (!IsOfficial(url, out var uri))
            return false;
        // HttpClient 的超时只管到响应头，连接中途静默断开时会一直等下去
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout ?? Timeout);
        using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > maxBytes)
            return false;
        await response.Content.LoadIntoBufferAsync(maxBytes, limit.Token).ConfigureAwait(false);
        var bytes = await response.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(false);
        if (!IsImage(bytes))
            return false;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        // 先写临时文件，避免中断后留下半张图
        var temp = $"{file}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, bytes, ct).ConfigureAwait(false);
            File.Move(temp, file, overwrite: true);
            return true;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public static bool IsOfficial(string? url, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? uri)
        => Uri.TryCreate(url, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps
            && (uri.Host.EndsWith(".mihoyo.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".hoyoverse.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>PNG、JPEG 或 WebP。</summary>
    private static bool IsImage(ReadOnlySpan<byte> x)
        => x.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])
        || x.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) || x.StartsWith("RIFF"u8);
}
