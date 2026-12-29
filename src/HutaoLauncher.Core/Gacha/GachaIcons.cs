using System.Collections.Concurrent;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Gacha;

/// <summary>物品头像：从官方地址下载一次，之后使用本地缓存。</summary>
public sealed class GachaIcons(HttpClient http, GachaStore store, GachaClient client, string folder)
{
    private const int MaxBytes = 2 * 1024 * 1024;

    private readonly ConcurrentDictionary<string, byte> _failed = [];
    private readonly SemaphoreSlim _lock = new(1);
    private GachaMetadata? _metadata;
    private bool _updated;

    public static string DefaultFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HutaoLauncher", "icons");

    /// <summary>返回本地图片路径；没有头像或下载失败时返回 null，本次运行不再重试。</summary>
    public async Task<string?> GetAsync(string itemId, CancellationToken ct = default)
    {
        // ID 用作文件名，只接受数字
        if (itemId.Length is 0 or > 12 || !itemId.All(char.IsAsciiDigit) || _failed.ContainsKey(itemId))
            return null;
        var file = Path.Combine(folder, itemId + ".img");
        if (File.Exists(file))
            return file;
        try
        {
            if (!Uri.TryCreate(await FindUrlAsync(itemId, ct).ConfigureAwait(false), UriKind.Absolute, out var uri) || !IsOfficial(uri))
                return Fail();
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxBytes)
                return Fail();
            await response.Content.LoadIntoBufferAsync(MaxBytes, ct).ConfigureAwait(false);
            var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            if (!IsImage(bytes))
                return Fail();
            Directory.CreateDirectory(folder);
            // 先写临时文件，避免中断后留下半张图
            var temp = $"{file}.{Guid.NewGuid():N}.tmp";
            await File.WriteAllBytesAsync(temp, bytes, ct).ConfigureAwait(false);
            File.Move(temp, file, overwrite: true);
            return file;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or ApiException
            || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return Fail();
        }

        string? Fail()
        {
            _failed.TryAdd(itemId, 0);
            return null;
        }
    }

    /// <summary>本地对照表没有头像地址时更新一次，每次运行最多一次。</summary>
    private async Task<string> FindUrlAsync(string itemId, CancellationToken ct)
    {
        await _lock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _metadata ??= store.LoadMetadata();
            if (_metadata.IconOf(itemId).Length == 0 && !_updated)
            {
                _updated = true;
                _metadata = await client.UpdateMetadataAsync(ct).ConfigureAwait(false);
            }
            return _metadata.IconOf(itemId);
        }
        finally
        {
            _lock.Release();
        }
    }

    private static bool IsOfficial(Uri uri)
        => uri.Scheme == Uri.UriSchemeHttps && uri.Host.EndsWith(".mihoyo.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>PNG、JPEG 或 WebP。</summary>
    private static bool IsImage(ReadOnlySpan<byte> x)
        => x.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])
        || x.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) || x.StartsWith("RIFF"u8);
}
