namespace HutaoLauncher.Core;

/// <summary>随程序打包的上游解锁组件的版本信息，由 tools/sync-upstream.sh 写入。</summary>
public sealed record UpstreamInfo(string Commit, string Date, string GameVersion)
{
    public static UpstreamInfo Current { get; } = Load();

    private static UpstreamInfo Load()
    {
        using var stream = typeof(UpstreamInfo).Assembly.GetManifestResourceStream("UPSTREAM")!;
        using var reader = new StreamReader(stream);
        var map = reader.ReadToEnd()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.Split('=', 2))
            .ToDictionary(x => x[0], x => x[1]);
        return new UpstreamInfo(map["commit"], map["date"], map["game_version"]);
    }

    /// <summary>游戏大版本比上游已适配的更新时，解锁组件可能失效。</summary>
    public bool IsOutdatedFor(string? gameVersion)
        => Version.TryParse(gameVersion, out var game)
        && Version.TryParse(GameVersion, out var supported)
        && (game.Major, game.Minor).CompareTo((supported.Major, supported.Minor)) > 0;
}
