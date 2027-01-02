using System.Text;
using HutaoLauncher.Core.Accounts;
using HutaoLauncher.Core.Storage;
using Microsoft.Win32;

namespace HutaoLauncher.Core.Tests;

public sealed class GameAccountTests : IDisposable
{
    private const string China = "hk4e_cn";

    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;
    private readonly FakeLogin _source = new();
    private bool _running;

    public void Dispose() => Directory.Delete(_dir, true);

    private sealed class FakeLogin : IGameLoginSource
    {
        public GameLogin? Value { get; set; }
        public GameLogin? Read(string biz) => Value;
        public void Write(string biz, GameLogin login) => Value = login;
    }

    private GameAccounts Accounts => new(new Database(Path.Combine(_dir, "data.db")), _source) { IsGameRunning = () => _running };

    private static GameLogin Login(string token, string uid) => new(Encoding.UTF8.GetBytes(token), uid);

    private string Token => Encoding.UTF8.GetString(_source.Value!.Token);

    [Fact]
    public void Switches_and_keeps_latest_login_encrypted()
    {
        _source.Value = Login("token-a1", "100000001");
        Assert.Equal("100000001", Accounts.SaveCurrent(China));
        Accounts.Rename(Accounts.Load(China)[0], " 大号 ");
        _source.Value = Login("token-b1", "200000002");
        Accounts.SaveCurrent(China);
        var (a, b) = (Accounts.Load(China)[0], Accounts.Load(China)[1]);
        Assert.Equal(("大号（100000001）", "200000002"), (a.DisplayName, b.DisplayName));

        // 游戏换过 b 的登录信息，切换走时要保存新的
        _source.Value = Login("token-b2", "200000002");
        Accounts.Switch(a);
        Assert.Equal(("token-a1", "100000001"), (Token, _source.Value.Uid));
        Accounts.Switch(b);
        Assert.Equal("token-b2", Token);
        Assert.Equal("大号", Accounts.Load(China)[0].Name);

        foreach (var file in Directory.GetFiles(_dir))
            Assert.DoesNotContain("token-", Encoding.Latin1.GetString(File.ReadAllBytes(file)));
    }

    [Fact]
    public void Switching_to_same_character_restores_saved_login()
    {
        _source.Value = Login("saved", "100000001");
        Accounts.SaveCurrent(China);
        _source.Value = Login("logged-out", "100000001");
        Accounts.Switch(Accounts.Load(China)[0]);
        Assert.Equal("saved", Token);
    }

    [Fact]
    public void Restores_login_overwritten_by_another_account()
    {
        _source.Value = Login("token-c", "300000003");
        Accounts.SaveCurrent(China);
        _source.Value = Login("token-a", "100000001");
        Accounts.SaveCurrent(China);
        // 没有变化时再保存，不能把上一份也换掉
        Accounts.SaveCurrent(China);
        var c = Accounts.Load(China)[0];
        Assert.All(Accounts.Load(China), x => Assert.False(x.HasPrevious));

        // 在游戏里登录了另一个账号，但没有进入世界，游戏记录的角色还是 a
        _source.Value = Login("token-other", "100000001");
        Accounts.Switch(c);
        var a = Accounts.Load(China)[1];
        Assert.True(a.HasPrevious);
        Accounts.Switch(a);
        Assert.Equal("token-other", Token);

        // 没有变化时切换走，上一份仍然保留
        Accounts.Switch(c);
        Accounts.RestorePrevious(a);
        Assert.Equal(("token-a", "100000001"), (Token, _source.Value!.Uid));
        Accounts.Switch(c);
        Accounts.Switch(a);
        Assert.Equal("token-a", Token);
        // 换错了可以再换回来
        Accounts.RestorePrevious(a);
        Assert.Equal("token-other", Token);

        Assert.Throws<InvalidOperationException>(() => Accounts.RestorePrevious(c));
        _running = true;
        Assert.Throws<InvalidOperationException>(() => Accounts.RestorePrevious(a));
        foreach (var file in Directory.GetFiles(_dir))
            Assert.DoesNotContain("token-", Encoding.Latin1.GetString(File.ReadAllBytes(file)));
    }

    [Fact]
    public void Refuses_to_switch_while_game_is_running()
    {
        _source.Value = Login("a", "100000001");
        Accounts.SaveCurrent(China);
        _source.Value = Login("b", "200000002");
        _running = true;
        Assert.Throws<InvalidOperationException>(() => Accounts.Switch(Accounts.Load(China)[0]));
        Assert.Equal("b", Token);
    }

    [Fact]
    public void Does_not_save_unknown_character()
    {
        Assert.Throws<InvalidOperationException>(() => Accounts.SaveCurrent(China));
        _source.Value = Login("a", "");
        Assert.Throws<InvalidOperationException>(() => Accounts.SaveCurrent(China));
        // 最后玩的是 B 服，国服的登录信息不属于这个角色
        _source.Value = Login("a", "500000001");
        Assert.Throws<InvalidOperationException>(() => Accounts.SaveCurrent(China));
        Assert.Equal("", Accounts.CurrentUid(China));
        Assert.Empty(Accounts.Load(China));
    }

    [Fact]
    public void Unreadable_or_deleted_login_leaves_game_untouched()
    {
        _source.Value = Login("a", "100000001");
        new GameAccounts(new Database(Path.Combine(_dir, "data.db")), _source) { Protect = x => x }.SaveCurrent(China);
        var account = Accounts.Load(China)[0];
        _source.Value = Login("b", "200000002");
        Assert.Throws<InvalidOperationException>(() => Accounts.Switch(account));
        Accounts.Delete(account);
        Assert.Throws<InvalidOperationException>(() => Accounts.Switch(account));
        Assert.Equal("b", Token);
    }

    [Theory]
    [InlineData(China)]
    [InlineData("hk4e_global")]
    public void Registry_roundtrip(string biz)
    {
        var root = $@"Software\HutaoLauncher.Tests\{Guid.NewGuid():N}";
        try
        {
            var registry = new RegistryGameLogin(root);
            Assert.Null(registry.Read(biz));
            registry.Write(biz, Login("token", "100000001"));
            Assert.Equal(("token", "100000001"), (Encoding.UTF8.GetString(registry.Read(biz)!.Token), registry.Read(biz)!.Uid));
            Assert.Throws<NotSupportedException>(() => registry.Read("hk4e_bilibili"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void Login_never_prints_token() => Assert.DoesNotContain("116", Login("t", "100000001").ToString());
}
