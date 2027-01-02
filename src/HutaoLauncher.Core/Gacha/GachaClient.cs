using System.Collections.Concurrent;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Gacha;

public sealed class GachaClient(HttpClient http, GachaStore store)
{
    internal const int PageSize = 20;
    private const int TooFrequent = -110;
    private const int MaxAttempts = 4;
    private static readonly TimeSpan UnknownRetryDelay = TimeSpan.FromDays(1);

    /// <summary>最新的对照表里也没有的名称，和可以再次查询的时间（<see cref="Environment.TickCount64"/>）。</summary>
    private readonly ConcurrentDictionary<string, long> _unknown = [];

    private sealed record Entry(string Uid, long Id, int GachaType, string? ItemId, string Name, string ItemType, int RankType, string Time);

    private sealed record Result(List<Entry> List);

    private sealed record MetaEntry(string Id, string Name, int Level, string? Icon);

    private sealed record MetaResult(List<MetaEntry>? AllAvatar, List<MetaEntry>? AllWeapon);

    /// <summary>测试用：替换请求之间的等待。</summary>
    internal Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    /// <summary>
    /// 同步全部卡池，返回 UID 和新增数量；账号没有祈愿记录时 UID 为 null。
    /// 每个卡池完整取回后才保存：接口从新到旧返回，只存一半会让下次误以为更早的已经同步过。
    /// </summary>
    /// <param name="full">忽略本地进度，重新读取接口能提供的全部记录。</param>
    public async Task<(string? Uid, int Added)> SyncAsync(GachaUrl url, bool full = false, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        string? uid = null;
        var added = 0;
        try
        {
            foreach (var pool in GachaPools.All)
            {
                var items = await FetchAsync(url, pool, full, progress, ct).ConfigureAwait(false);
                if (items.Count == 0)
                    continue;
                uid ??= items[0].Uid;
                if (items.Any(x => x.ItemId.Length == 0))
                    items = (await LoadMetadataForSyncAsync(items, ct).ConfigureAwait(false)).Complete(items);
                added += store.Save(items, items[0]);
            }
            if (uid is not null)
                await RepairAsync(uid, ct).ConfigureAwait(false);
        }
        catch (ApiException e) when (e.Code is -100 or -101)
        {
            throw new ApiException(e.Code, "祈愿链接已过期。请在游戏内重新打开祈愿历史记录，然后再同步。");
        }
        return (uid, added);
    }

    /// <summary>以前没有取得对照表时，保存的记录缺少物品 ID，增量同步不会再读到它们。</summary>
    private async Task RepairAsync(string uid, CancellationToken ct)
    {
        var items = store.Load(uid).Where(x => x.ItemId.Length == 0).ToList();
        if (items.Count > 0)
            store.Save((await LoadMetadataForSyncAsync(items, ct).ConfigureAwait(false)).Complete(items));
    }

    /// <summary>同步时只为缺少物品 ID 的记录联网；已经确认查不到的，一天内不再查询。</summary>
    private async Task<GachaMetadata> LoadMetadataForSyncAsync(IEnumerable<GachaItem> items, CancellationToken ct)
    {
        var metadata = store.LoadMetadata();
        var missing = items.Where(x => x.ItemId.Length == 0 && !metadata.Contains(x)).ToList();
        if (missing.All(x => _unknown.TryGetValue(x.Name, out var next) && Environment.TickCount64 < next))
            return metadata;
        try
        {
            metadata = await UpdateMetadataAsync(ct).ConfigureAwait(false);
        }
        catch (ApiException)
        {
            return metadata;
        }
        foreach (var x in missing.Where(x => !metadata.Contains(x)))
            _unknown[x.Name] = Environment.TickCount64 + (long)UnknownRetryDelay.TotalMilliseconds;
        return metadata;
    }

    private async Task<List<GachaItem>> FetchAsync(GachaUrl url, int pool, bool full, IProgress<string>? progress, CancellationToken ct)
    {
        var items = new List<GachaItem>();
        long endId = 0, known = 0;
        for (var page = 1; ; page++)
        {
            progress?.Report($"正在读取{GachaPools.NameOf(pool)}第 {page} 页…");
            var list = await GetPageAsync(url.Page(pool, page, endId), ct).ConfigureAwait(false);
            if (page == 1 && list.Count > 0 && !full)
                known = store.LastId(list[0].Uid, pool);
            // 已同步过的也要返回，这样没有新记录时调用方仍能知道 UID
            items.AddRange(list.Select(x => new GachaItem(x.Uid, x.Id, x.GachaType, x.ItemId ?? "", x.Name, x.ItemType, x.RankType, x.Time)));
            if (list.Count < PageSize || list[^1].Id <= known)
                return items;
            endId = list[^1].Id;
        }
    }

    private async Task<List<Entry>> GetPageAsync(Uri uri, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            await Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(200, 300)), ct).ConfigureAwait(false);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                return (await MihoyoApi.SendAsync<Result>(http, request, ct).ConfigureAwait(false)).List ?? [];
            }
            catch (ApiException e) when (e.Code == TooFrequent && attempt < MaxAttempts)
            {
                await Delay(TimeSpan.FromSeconds(2 * attempt), ct).ConfigureAwait(false);
            }
        }
    }

    /// <summary>取得名称与 ID 的对照；本地已够用时不联网，失败时返回本地已有的部分。</summary>
    public async Task<GachaMetadata> TryLoadMetadataAsync(IReadOnlyCollection<GachaItem> items, CancellationToken ct = default)
    {
        var metadata = store.LoadMetadata();
        if (metadata.Covers(items))
            return metadata;
        try
        {
            return await UpdateMetadataAsync(ct).ConfigureAwait(false);
        }
        catch (ApiException)
        {
            return metadata;
        }
    }

    internal async Task<GachaMetadata> UpdateMetadataAsync(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api-takumi.mihoyo.com/event/platsimulator/config?gids=2&game=hk4e");
        var result = await MihoyoApi.SendAsync<MetaResult>(http, request, ct).ConfigureAwait(false);
        store.SaveMetadata(
        [
            .. (result.AllAvatar ?? []).Select(x => new GachaMetaItem(x.Id, x.Name, "角色", x.Level, x.Icon ?? "")),
            .. (result.AllWeapon ?? []).Select(x => new GachaMetaItem(x.Id, x.Name, "武器", x.Level, x.Icon ?? "")),
        ]);
        return store.LoadMetadata();
    }
}
