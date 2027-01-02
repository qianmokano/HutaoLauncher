using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HutaoLauncher.Core.Storage;
using HutaoLauncher.Core.Update;
using HutaoLauncher.Core.Web;

namespace HutaoLauncher.Core.Tests;

public sealed class UpdateTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly UpdateLayout _layout;

    public UpdateTests()
    {
        _layout = new UpdateLayout(Path.Combine(_dir, "app"));
        Write(_layout.Target, new() { ["HutaoLauncher.exe"] = "old", ["shared.dll"] = "old", ["sub/gone.dll"] = "old" });
        File.WriteAllText(Path.Combine(_layout.Target, "user.txt"), "user");
    }

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_dir, true);
    }

    private static readonly Dictionary<string, string> NewFiles = new() { ["HutaoLauncher.exe"] = "new", ["shared.dll"] = "new", ["lib/added.dll"] = "new" };

    private static void Write(string folder, Dictionary<string, string> files)
    {
        foreach (var (name, text) in files.Append(new("files.txt", string.Join("\r\n", files.Keys))))
        {
            var path = Path.Combine(folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
    }

    private string Read(string name) => File.ReadAllText(Path.Combine(_layout.Target, name));

    private bool Exists(string name) => File.Exists(Path.Combine(_layout.Target, name));

    // ---- 更新信息 ----
    private string Sign(object payload, ECDsa? key = null)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonSerializerOptions.Web);
        var signature = (key ?? _key).SignData(bytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return JsonSerializer.Serialize(new { payload = Convert.ToBase64String(bytes), signature = Convert.ToBase64String(signature) });
    }

    private IReadOnlyList<string> Keys => [_key.ExportSubjectPublicKeyInfoPem()];

    private static UpdateManifest Manifest(string version = "0.3.0", byte[]? zip = null)
        => new(version, "https://example.com/a.zip", zip?.Length ?? 1, Convert.ToHexString(SHA256.HashData(zip ?? [0])), "说明");

    [Fact]
    public void Accepts_any_trusted_key()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Equal(Manifest(), UpdateManifest.Parse(Sign(Manifest()), [other.ExportSubjectPublicKeyInfoPem(), .. Keys]));
    }

    [Fact]
    public void Rejects_untrusted_or_modified_manifest()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Throws<InvalidDataException>(() => UpdateManifest.Parse(Sign(Manifest(), other), Keys));

        var signature = JsonDocument.Parse(Sign(Manifest())).RootElement.GetProperty("signature").GetString();
        var payload = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(Manifest("9.0.0"), JsonSerializerOptions.Web));
        Assert.Throws<InvalidDataException>(() => UpdateManifest.Parse(JsonSerializer.Serialize(new { payload, signature }), Keys));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"payload":"!","signature":"!"}""")]
    [InlineData("""{"payload":"e30=","signature":"AAAA"}""")]
    [InlineData("<html>")]
    public void Rejects_malformed_manifest(string text) => Assert.Throws<InvalidDataException>(() => UpdateManifest.Parse(text, Keys));

    [Fact]
    public void Rejects_signed_but_invalid_content()
    {
        Assert.Throws<InvalidDataException>(() => UpdateManifest.Parse(Sign(new { }), Keys));
        Assert.Throws<InvalidDataException>(() => UpdateManifest.Parse(Sign(Manifest() with { Url = "http://example.com/a.zip" }), Keys));
        Assert.Throws<InvalidDataException>(() => UpdateManifest.Parse(Sign(Manifest("latest")), Keys));
    }

    [Theory]
    [InlineData("0.2.0", false)]
    [InlineData("0.2", false)]
    [InlineData("0.1.9", false)]
    [InlineData("0.2.1", true)]
    [InlineData("0.10.0", true)]
    public void Only_offers_newer_versions(string version, bool newer) => Assert.Equal(newer, Manifest(version).IsNewerThan(new Version(0, 2, 0, 0)));

    /// <summary>由 tools/sign-release.sh 同样的 openssl 命令用正式私钥签名，确认脚本与程序的格式一致。</summary>
    [Fact]
    public void Verifies_openssl_signature_with_embedded_key()
        => Assert.Equal("0.0.1", UpdateManifest.Parse(OpenSslSample, UpdateManifest.TrustedKeys).Version);

    private const string OpenSslSample = """{"payload":"ewogICJ2ZXJzaW9uIjogIjAuMC4xIiwKICAidXJsIjogImh0dHBzOi8vZXhhbXBsZS5jb20vYS56aXAiLAogICJzaXplIjogMSwKICAic2hhMjU2IjogIjJkNzExNjQyYjcyNmIwNDQwMTYyN2NhOWZiYWMzMmY1Yzg1MzBmYjE5MDNjYzRkYjAyMjU4NzE3OTIxYTQ4ODEiLAogICJub3RlcyI6ICLmtYvor5UiCn0K","signature":"MEUCIBudT0sUPoxkf8dTdXWaliM4ks8JDnmbd3vWzr+PwagcAiEAsxP+zjzjkxLqsTkSnAcA0nXgpjsyg/AyXHA6EYa+woY="}""";

    // ---- 检查和下载 ----
    private sealed class Handler(HttpStatusCode status, byte[] content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent(content) });
    }

    private UpdateClient Client(byte[] content, HttpStatusCode status = HttpStatusCode.OK) => new(new HttpClient(new Handler(status, content)), Keys);

    private static byte[] Zip(Dictionary<string, string> files, string? list = null)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create))
        {
            foreach (var (name, text) in files.Append(new("files.txt", list ?? string.Join('\n', files.Keys))))
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(Encoding.UTF8.GetBytes(text));
            }
        }
        return buffer.ToArray();
    }

    [Fact]
    public async Task Checks_for_newer_version()
    {
        var content = Encoding.UTF8.GetBytes(Sign(Manifest()));
        Assert.Equal("0.3.0", (await Client(content).CheckAsync(new Version(0, 2, 0)))?.Version);
        Assert.Null(await Client(content).CheckAsync(new Version(0, 3, 0)));
        await Assert.ThrowsAsync<ApiException>(() => Client([], HttpStatusCode.NotFound).CheckAsync(new Version(0, 2, 0)));
    }

    [Fact]
    public async Task Downloads_and_extracts()
    {
        var zip = Zip(NewFiles);
        await Client(zip).DownloadAsync(Manifest(zip: zip), _layout);
        Assert.Equal("new", File.ReadAllText(Path.Combine(_layout.New, "lib", "added.dll")));
        Assert.False(File.Exists(_layout.Package));
        Assert.Equal("old", Read("HutaoLauncher.exe"));
    }

    [Fact]
    public async Task Rejects_damaged_truncated_or_oversized_download()
    {
        var zip = Zip(NewFiles);
        var damaged = zip.ToArray();
        damaged[^1] ^= 1;
        foreach (var content in new[] { damaged, zip[..^1], [.. zip, 0] })
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => Client(content).DownloadAsync(Manifest(zip: zip), _layout));
            Assert.False(Directory.Exists(_layout.New));
        }
    }

    [Theory]
    [InlineData("HutaoLauncher.exe\nmissing.dll")]
    [InlineData("shared.dll")]
    [InlineData("HutaoLauncher.exe\n../user.txt")]
    public async Task Rejects_incomplete_package(string list)
    {
        var zip = Zip(NewFiles, list);
        await Assert.ThrowsAsync<InvalidDataException>(() => Client(zip).DownloadAsync(Manifest(zip: zip), _layout));
    }

    // ---- 替换 ----
    [Fact]
    public void Replaces_listed_files_only()
    {
        Write(_layout.New, NewFiles);
        new FileSwap(_layout).Apply();
        Assert.Equal("new", Read("HutaoLauncher.exe"));
        Assert.Equal("new", Read("lib/added.dll"));
        Assert.False(Exists("sub/gone.dll"));
        Assert.Equal("user", Read("user.txt"));
        Assert.Contains("lib/added.dll", Read("files.txt"));
    }

    [Fact]
    public void Rolls_back_everything()
    {
        Write(_layout.New, NewFiles);
        var swap = new FileSwap(_layout);
        swap.Apply();
        swap.Rollback();
        AssertOld();
    }

    [Fact]
    public void Rolls_back_after_failing_midway()
    {
        Write(_layout.New, NewFiles);
        // 同名目录挡住新文件，复制到这里会失败
        Directory.CreateDirectory(Path.Combine(_layout.Target, "lib", "added.dll"));
        var swap = new FileSwap(_layout);
        Assert.Throws<IOException>(swap.Apply);
        swap.Rollback();
        Assert.True(Directory.Exists(Path.Combine(_layout.Target, "lib", "added.dll")));
        AssertOld();
    }

    [Fact]
    public void Rolls_back_file_and_directory_transitions()
    {
        Write(_layout.New, new() { ["HutaoLauncher.exe"] = "new", ["shared.dll/a/b"] = "nested", ["sub"] = "new" });
        var swap = new FileSwap(_layout);
        swap.Apply();
        Assert.Equal("nested", Read("shared.dll/a/b"));
        Assert.Equal("new", Read("sub"));
        swap.Rollback();
        AssertOld();
    }

    [Fact]
    public void Rollback_tolerates_files_written_into_new_folders()
    {
        Write(_layout.New, new() { ["HutaoLauncher.exe"] = "new", ["added/a.dll"] = "new" });
        var swap = new FileSwap(_layout);
        swap.Apply();
        File.WriteAllText(Path.Combine(_layout.Target, "added", "cache.txt"), "cache");
        swap.Rollback();
        Assert.Equal("cache", Read("added/cache.txt"));
        Assert.False(File.Exists(Path.Combine(_layout.Target, "added", "a.dll")));
        Assert.Equal("old", Read("HutaoLauncher.exe"));
    }

    [Fact]
    public void Directory_transition_preserves_unlisted_files()
    {
        File.WriteAllText(Path.Combine(_layout.Target, "sub", "extra.txt"), "user");
        Write(_layout.New, new() { ["HutaoLauncher.exe"] = "new", ["sub"] = "new" });
        var swap = new FileSwap(_layout);
        Assert.ThrowsAny<IOException>(swap.Apply);
        swap.Rollback();
        Assert.Equal("user", Read("sub/extra.txt"));
        AssertOld();
    }

    private void AssertOld()
    {
        Assert.Equal("old", Read("HutaoLauncher.exe"));
        Assert.Equal("old", Read("shared.dll"));
        Assert.Equal("old", Read("sub/gone.dll"));
        Assert.False(Exists("lib/added.dll"));
        Assert.DoesNotContain("added", Read("files.txt"));
        Assert.Equal("user", Read("user.txt"));
    }

    [Fact]
    public void Update_test_uses_one_private_data_folder()
    {
        var folder = Path.Combine(_layout.Target, ".test-data");
        Assert.Equal(folder, AppData.Resolve(_layout.New, true));
        Assert.Equal(folder, AppData.Resolve(_layout.Target, true));
        Assert.NotEqual(folder, AppData.Resolve(_layout.New, false));
    }

    [Fact]
    public void Finds_target_only_from_update_folder()
    {
        Assert.Equal(_layout.Target, UpdateLayout.FromNew(_layout.New + Path.DirectorySeparatorChar)?.Target);
        Assert.Null(UpdateLayout.FromNew(_layout.Target));
        Assert.Null(UpdateLayout.FromNew(Path.Combine(_dir, ".update", "new")));
    }

    [Fact]
    public void Lock_is_detected_until_released()
    {
        Assert.False(_layout.IsLocked());
        using (_layout.Lock())
            Assert.True(_layout.IsLocked());
        Assert.False(_layout.IsLocked());
        _layout.CleanUp();
        Assert.False(Exists(".update/lock"));
    }

    // ---- 安装期间 ----
    [Fact]
    public void Maintenance_is_detected_until_it_ends()
    {
        var name = $@"Local\HutaoLauncher.Test.{Guid.NewGuid():N}";
        Assert.False(Updater.IsUnderMaintenance(TimeSpan.Zero, name));

        using var mutex = new Mutex(false, name);
        Assert.False(Updater.IsUnderMaintenance(TimeSpan.Zero, name));
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        // 不释放就退出，与安装程序结束时一样
        var installer = new Thread(() =>
        {
            mutex.WaitOne();
            held.Set();
            release.Wait();
        });
        installer.Start();
        held.Wait();
        Assert.True(Updater.IsUnderMaintenance(TimeSpan.FromMilliseconds(50), name));

        release.Set();
        Assert.False(Updater.IsUnderMaintenance(TimeSpan.FromSeconds(10), name));
        installer.Join();
        // 检查后已经释放，别的线程可以取得
        var acquired = false;
        var next = new Thread(() =>
        {
            acquired = mutex.WaitOne(0);
            if (acquired)
                mutex.ReleaseMutex();
        });
        next.Start();
        next.Join();
        Assert.True(acquired);
    }

    // ---- 数据库 ----
    [Fact]
    public void Backup_skips_missing_data_folder()
    {
        var database = new Database(Path.Combine(_dir, "missing", "data.db"));
        database.Backup();
        database.RestoreIfUpgraded();
        database.DeleteBackup();
        Assert.False(Directory.Exists(Path.Combine(_dir, "missing")));
    }

    [Fact]
    public void Failed_file_rollback_still_restores_database_and_preserves_backup()
    {
        var path = Path.Combine(_dir, "data.db");
        var database = new Database(path);
        database.Open().Dispose();
        database.Backup();
        database.BeginUpdate();
        using (var connection = database.Open())
            connection.Execute("PRAGMA user_version = 999");
        Assert.Throws<AggregateException>(() => Updater.Rollback(() => throw new IOException(), database));
        using (var restored = new Database(path).Open())
            Assert.Equal(Database.LatestVersion, Database.Version(restored));
        Assert.True(new Database(path).UpdatePending);
        Assert.Throws<IOException>(database.Backup);
        Assert.True(File.Exists(path + ".bak"));
        Updater.Rollback(() => { }, database);
        Assert.False(database.UpdatePending);
    }

    [Fact]
    public void Interrupted_update_ends_once_files_are_complete()
    {
        var path = Path.Combine(_dir, "data.db");
        var database = new Database(path);
        database.Open().Dispose();
        database.Backup();
        database.BeginUpdate();

        // 断电时只移走了一部分旧文件
        var file = Path.Combine(_layout.Target, "shared.dll");
        File.Move(file, file + ".moved");
        Assert.False(Updater.TryFinishInterrupted(_layout, database));
        File.Move(file + ".moved", file);

        // 程序完整，但数据已经被新版升级
        using (var connection = database.Open())
            connection.Execute("PRAGMA user_version = 999");
        Assert.False(Updater.TryFinishInterrupted(_layout, database));
        Assert.True(database.UpdatePending);
        using (var connection = Database.OpenRaw(path))
            connection.Execute($"PRAGMA user_version = {Database.LatestVersion}");

        Assert.True(Updater.TryFinishInterrupted(_layout, database));
        Assert.False(database.UpdatePending);
        database.DeleteBackup();
        Assert.False(File.Exists(path + ".bak"));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("empty")]
    [InlineData("damaged")]
    public void Interrupted_update_keeps_backup_when_database_is_lost(string state)
    {
        var path = Path.Combine(_dir, "data.db");
        var database = new Database(path);
        using (var connection = database.Open())
            for (var i = 0; i < 200; i++)
                connection.Execute("INSERT INTO kv VALUES ($key, $value)", ("$key", $"{i}"), ("$value", new string('x', 500)));
        database.Backup();
        database.BeginUpdate();

        var content = File.ReadAllBytes(path);
        if (state == "missing")
            File.Delete(path);
        else if (state == "empty")
            File.WriteAllBytes(path, []);
        else
        {
            // 复制到一半时断电：大小不变，后面都是 0，仍能读出版本号
            Array.Clear(content, 4096 * 2, content.Length - 4096 * 2);
            File.WriteAllBytes(path, content);
        }
        Assert.False(Updater.TryFinishInterrupted(_layout, database));
        Assert.True(database.UpdatePending);
        Assert.True(File.Exists(path + ".bak"));
    }

    [Fact]
    public void Restores_database_only_when_schema_changed()
    {
        var path = Path.Combine(_dir, "data.db");
        var database = new Database(path);
        database.Backup();
        using (var connection = database.Open())
            connection.Execute("INSERT INTO kv VALUES ('a', '1')");
        database.Backup();

        using (var connection = database.Open())
            connection.Execute("INSERT INTO kv VALUES ('b', '2')");
        database.RestoreIfUpgraded();
        Assert.Equal(2, Count());

        using (var connection = database.Open())
            connection.Execute("PRAGMA user_version = 999");
        database.RestoreIfUpgraded();
        Assert.Equal(1, Count());
        Assert.False(File.Exists(path + ".restore"));

        database.DeleteBackup();
        Assert.False(File.Exists(path + ".bak"));

        int Count()
        {
            using var connection = new Database(path).Open();
            return connection.Query("SELECT COUNT(*) FROM kv", x => x.GetInt32(0))[0];
        }
    }
}
