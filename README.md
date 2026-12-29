# HutaoLauncher

原神 PC 端启动器（WinUI 3）。直接启动游戏，并按需：

- 解锁 60 帧上限，运行中可实时调整
- 启动 BetterGI 并自动开始识别（`BetterGI.exe start`）
- 记录和统计游戏时长，可以导入 Starward 的历史时长
- 同步祈愿记录，统计保底和 UP，支持 [UIGF v4](https://uigf.org) 导入和导出
- 查看实时便笺、米游社签到（只支持国服，用米游社 App 扫码登录）
- 启动页概览今日时长、树脂和已垫抽数（只读本地数据，不联网）

支持国服、B 服和国际服，自动从米哈游启动器的注册表记录中查找，也可以手动选择。

> 帧率解锁会向游戏进程载入第三方组件，BetterGI 属于自动化工具。两者都可能违反用户协议，并导致掉线或账号处罚。

## 安装位置

启动器以管理员身份运行，请把整个目录放在普通用户没有写入权限的位置，例如 `C:\Program Files\HutaoLauncher`。放在下载目录或桌面时，本机的恶意程序可以替换其中的文件，借启动器取得管理员权限。

游戏和 BetterGI 的路径来自当前用户的设置和注册表，启动器会以管理员身份运行它们，这两个程序最好也装在受保护的目录。即使如此，能以你的身份运行的恶意程序仍可能改写这些路径，启动器无法完全防范。

## 数据和隐私

设置和数据都在 `%LocalAppData%\HutaoLauncher`：

| 文件 | 内容 |
|---|---|
| `settings.json` | 设置 |
| `data.db` | 时长、祈愿记录、米游社账号和上次查询的便笺（SQLite） |
| `icons` | 角色和武器头像，从米哈游官方地址下载后缓存，可以随时删除 |
| `error.log` | 程序异常，不含登录凭据 |

- 米游社凭据用 Windows DPAPI 加密，只有当前 Windows 用户能解开，而且只会发送给米哈游的域名。在“便笺”页退出账号会删除凭据。
- 便笺和签到使用非官方接口，可能触发账号风控。遇到人机验证时只会提示，不会绕过。
- 游戏运行时关闭窗口，启动器会留在后台继续记录时长，游戏退出后自动结束。关闭“记录游戏时长”后不会留在后台。

## 构建

需要 Windows 10 2004 以上、Visual Studio 2022（C++ x64 工具集）和 .NET 10 SDK。

```powershell
tools/build.ps1 -Test      # 编译上游组件并运行测试
tools/build.ps1 -Publish   # 输出到 artifacts/publish/HutaoLauncher
```

端到端测试使用 `tests/FakeGame` 里的假游戏，不会启动真游戏。它需要管理员权限和已登录的桌面，在 SSH 会话里会因为窗口不可见而超时。通过 SSH 测试时改用下面的脚本，它会在已登录的桌面会话里运行：

```powershell
tools/test-interactive.ps1
```

## 结构

| 目录 | 内容 |
|---|---|
| `src/HutaoLauncher` | WinUI 3 界面 |
| `src/HutaoLauncher.Core` | 查找游戏、启动流程、帧率解锁、联动 |
| `src/HutaoLauncher.Core/PlayTime`、`Gacha`、`Miyoushe` | 时长、祈愿记录、便笺和签到 |
| `external/genshin-fps-unlock` | 上游 `UnlockerStub` 源码，**不要修改** |
| `tests` | 单元测试、IPC 契约测试、端到端测试 |

## 跟进上游

游戏更新后，失效的通常是 `UnlockerStub` 里的特征码。等 [34736384/genshin-fps-unlock](https://github.com/34736384/genshin-fps-unlock) 适配后：

```bash
tools/sync-upstream.sh 7.4   # 参数是上游已适配的游戏版本
```

然后运行 `tools/build.ps1 -Test`。如果上游改了共享内存协议，`StubContractTests` 会失败，需要同步修改 `FpsUnlocker.cs`。

游戏版本比上游已适配的版本新时，界面会给出提示；关闭帧率解锁后仍可正常启动。

## 米游社接口失效时

版本号、salt 和活动 ID 都在 `src/HutaoLauncher.Core/Miyoushe/MiyousheProtocol.cs`，可以对照其中注明的项目更新。

## 有新的常驻五星角色时

抽卡页的“up!”标记靠常驻角色名单判断。官方把新角色加入常驻后，需要在 `src/HutaoLauncher.Core/Gacha/GachaUp.cs` 补上，否则会被误标为 UP。

## 许可证

第三方组件见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
