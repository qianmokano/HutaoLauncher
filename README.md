# HutaoLauncher

[![构建](https://github.com/qianmokano/HutaoLauncher/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/qianmokano/HutaoLauncher/actions/workflows/build.yml)
[![最新版本](https://img.shields.io/github/v/release/qianmokano/HutaoLauncher?label=%E7%89%88%E6%9C%AC)](https://github.com/qianmokano/HutaoLauncher/releases/latest)
[![许可证](https://img.shields.io/github/license/qianmokano/HutaoLauncher?label=%E8%AE%B8%E5%8F%AF%E8%AF%81)](LICENSE)

原神 PC 端启动器（WinUI 3）。直接启动游戏，并按需：

- 解锁 60 帧上限，运行中可实时调整
- 设置窗口模式和游戏窗口大小
- 启动 BetterGI 并自动开始识别（`BetterGI.exe start`）
- 记录和统计游戏时长，启动器打开时，从别处启动的游戏也会记录；可以导入 Starward 的历史时长
- 同步祈愿记录，统计大小保底、UP 和小保底不歪率，支持导入 [UIGF](https://uigf.org) v2 到 v4，导出为 v4
- 查看实时便笺、米游社签到（只支持国服，用米游社 App 扫码登录）
- 树脂恢复到设定数量、派遣全部完成、洞天宝钱存满、参量质变仪冷却完成时发送 Windows 通知，不需要启动器在后台运行
- 检查启动器的新版本，下载、校验后自动替换并重启，新版打不开时自动还原
- 启动页概览今日时长、树脂和已垫抽数（只读本地数据，不联网）

支持国服、B 服和国际服，自动从米哈游启动器的注册表记录中查找，也可以手动选择。

> 帧率解锁会向游戏进程载入第三方组件，BetterGI 属于自动化工具。两者都可能违反用户协议，并导致掉线或账号处罚。

## 安装

需要 64 位 Windows 10 2004 以上。在[发布页](https://github.com/qianmokano/HutaoLauncher/releases/latest)下载：

- `HutaoLauncher-版本号-Setup.exe`：安装程序，推荐使用。默认装到 `D:\HutaoLauncher`，没有 D 盘时装到 `C:\Program Files\HutaoLauncher`，也可以自己选择本机的 NTFS 硬盘。会创建开始菜单快捷方式，可以在 Windows 的“已安装的应用”里卸载。已经安装过的会沿用原来的位置；安装时选别的位置，会移除旧位置的程序，设置和数据不变。
- `HutaoLauncher-版本号-win-x64.zip`：压缩包，自动更新也用它。

安装程序没有购买代码签名证书，Windows 可能提示“已保护你的电脑”，点“更多信息”再点“仍要运行”。

卸载会保留设置、祈愿记录、时长和加密保存的米游社凭据，不再需要时请手动删除 `%LocalAppData%\HutaoLauncher`。

启动器以管理员身份运行，安装程序会把安装目录设为只有管理员能修改。最好直接放在磁盘根目录或 Program Files 下，否则本机的恶意程序可能替换它的上级文件夹。

使用压缩包时，启动器以管理员身份运行，请把整个目录放在普通用户没有写入权限的位置，例如 `C:\Program Files\HutaoLauncher`。放在下载目录或桌面时，本机的恶意程序可以替换其中的文件，借启动器取得管理员权限。

游戏和 BetterGI 的路径来自当前用户的设置和注册表，启动器会以管理员身份运行它们，这两个程序最好也装在受保护的目录。即使如此，能以你的身份运行的恶意程序仍可能改写这些路径，启动器无法完全防范。

## 数据和隐私

设置和数据都在 `%LocalAppData%\HutaoLauncher`：

| 文件 | 内容 |
|---|---|
| `settings.json` | 设置 |
| `data.db` | 时长、祈愿记录、米游社账号和上次查询的便笺（SQLite） |
| `icons` | 角色和武器头像，从米哈游官方地址下载后缓存，可以随时删除 |
| `data.db.bak` | 更新启动器时的临时备份，更新后再次打开启动器时删除 |
| `webview` | 人机验证页面的浏览器数据，可以随时删除 |
| `error.log` | 程序异常，不含登录凭据 |

- 米游社凭据用 Windows DPAPI 加密，只有当前 Windows 用户能解开，而且只会发送给米哈游的域名。在“便笺”页退出账号会删除凭据。
- 检查更新时访问 GitHub，每天最多自动检查一次，不发送账号或设备信息，可以在设置里关闭。
- 打开任意提醒后，每次游戏退出会查询一次便笺，按最新数据重新安排通知。在别的设备上玩过后，打开“便笺”页也会更新。到时间时电脑关机或睡眠，可能收不到通知。
- 参量质变仪的剩余时间官方只给出大致数值（例如“6 天”），通知按最晚的可能安排，最多可能晚一天。
- 打开自动签到后，启动器运行期间每 10 分钟检查一次，当天已有结果的角色不会再联网。断网、超时或服务器故障会重试，遇到人机验证等情况当天不再尝试。
- 从别处启动的游戏只记录时长，不会载入解锁组件或启动 BetterGI，需要时点“应用解锁和联动”。
- 首次查询便笺或签到时，会向米哈游登记这台设备并取得一个标识，否则便笺会被拒绝。提交的内容是随机生成的设备编号、时区、语言和处理器线程数。
- 便笺和签到使用非官方接口，可能触发账号风控。遇到人机验证时，可以在启动器里手动完成，启动器不会自动识别或绕过。验证组件从米游社使用的验证服务商极验（geetest.com）加载，需要 Windows 自带的 WebView2；网页里没有登录凭据。
- 游戏运行时关闭窗口，启动器会留在后台继续记录时长，游戏退出后自动结束。关闭“记录游戏时长”后不会留在后台。

## 构建

需要 Windows 10 2004 以上、Visual Studio 2022（C++ x64 工具集）和 .NET 10 SDK。

```powershell
tools/build.ps1 -Test      # 编译上游组件并运行测试
tools/build.ps1 -Publish   # 输出到 artifacts/publish/HutaoLauncher
tools/build.ps1 -Publish -Installer   # 另外生成安装程序，需要 Inno Setup 6
```

端到端测试使用 `tests/FakeGame` 里的假游戏，不会启动真游戏。它需要管理员权限和已登录的桌面，在 SSH 会话里会因为窗口不可见而超时。通过 SSH 测试时改用下面的脚本，它会在已登录的桌面会话里运行：

```powershell
tools/test-interactive.ps1
```

更新流程的端到端测试使用发布目录的副本，包括“新版一启动就崩溃”时的还原。同样需要管理员权限和已登录的桌面：

```powershell
tools/build.ps1 -Publish
tools/test-update.ps1
```

安装程序的测试会真的安装和卸载，电脑上已经安装启动器时会拒绝运行：

```powershell
tools/build.ps1 -Publish -Installer
tools/test-installer.ps1
```

## 发布新版本

1. 修改 `Directory.Build.props` 里的版本号并提交，然后推送同名标签，例如 `git tag v0.2.0 && git push origin v0.2.0`。
2. 等 GitHub Actions 构建完成并创建草稿 Release，按需修改更新说明。说明会以纯文本显示在启动器里。
3. 在本机运行 `tools/sign-release.sh v0.2.0`，核对内容后确认，签名并公开。

更新信息用 ECDSA 签名，启动器只接受内置公钥（`src/HutaoLauncher.Core/Update/*.pem`）能验证的版本。对应的私钥在 `~/.config/hutao-launcher`：`signing-key.pem` 平时使用，`backup-key.pem` 应移到离线的地方保存，主私钥丢失时用 `HUTAO_SIGNING_KEY` 指定它。两把都丢失后，已安装的启动器就无法再自动更新。

签名的是 CI 构建出的安装包，签名前请确认草稿来自自己推送的标签。

## 结构

| 目录 | 内容 |
|---|---|
| `src/HutaoLauncher` | WinUI 3 界面 |
| `src/HutaoLauncher.Core` | 查找游戏、启动流程、帧率解锁、联动 |
| `src/HutaoLauncher.Core/Reminders` | 树脂和派遣提醒 |
| `src/HutaoLauncher.Core/Update` | 启动器自身的更新 |
| `src/HutaoLauncher.Core/PlayTime`、`Gacha`、`Miyoushe` | 时长、祈愿记录、便笺和签到 |
| `installer/HutaoLauncher.Setup` | 安装界面（WPF，.NET Framework 4.8），内嵌下面的安装包并静默运行 |
| `installer` | Inno Setup 安装脚本和 Inno Setup 的简体中文翻译 |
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

## 参与贡献

提交问题或代码前请看[贡献指南](CONTRIBUTING.md)，安全漏洞请按[安全策略](SECURITY.md)私下报告。

## 许可证

本项目的代码使用 [MIT 许可证](LICENSE)。第三方组件使用各自的许可证，见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

本项目是非官方的爱好者作品，与米哈游没有关联。《原神》及相关名称、图像的权利归米哈游所有。
