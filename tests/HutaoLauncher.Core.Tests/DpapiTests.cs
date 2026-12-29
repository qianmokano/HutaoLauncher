using System.Text;
using HutaoLauncher.Core.Miyoushe;
using HutaoLauncher.Core.Storage;

namespace HutaoLauncher.Core.Tests;

/// <summary>用真实的 DPAPI 验证，只能在 Windows 上运行。</summary>
public sealed class DpapiTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("hutao").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Encrypts_and_restores()
    {
        var file = Path.Combine(_dir, "data.db");
        var credentials = new Credentials("42", "mid", "stoken-secret", "a", "b");
        new AccountStore(new Database(file)).Save(credentials, []);
        Assert.Equal(credentials, new AccountStore(new Database(file)).LoadCredentials("42"));
        Assert.DoesNotContain("stoken-secret", Encoding.Latin1.GetString(File.ReadAllBytes(file)));
    }

    [Fact]
    public void Undecryptable_credentials_mean_logged_out()
    {
        var database = new Database(Path.Combine(_dir, "data.db"));
        new AccountStore(database) { Protect = x => x }.Save(new Credentials("42", "mid", "x"), []);
        Assert.Null(new AccountStore(database).LoadCredentials("42"));
    }
}
