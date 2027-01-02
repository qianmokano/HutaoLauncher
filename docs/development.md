# 开发和维护

提交代码的要求见[贡献指南](../CONTRIBUTING.md)。

- [结构](#结构)
- [构建和测试](#构建和测试)
- [更新 README 截图](#更新-readme-截图)
- [发布新版本](#发布新版本)
- [日常维护](#日常维护)

## 结构

| 目录 | 内容 |
|---|---|
| `src/HutaoLauncher` | WinUI 3 界面 |
| `src/HutaoLauncher.Core` | 查找游戏、启动流程、帧率解锁、联动 |
| `src/HutaoLauncher.Core/Accounts` | 保存和切换游戏账号 |
| `src/HutaoLauncher.Core/Events` | 从游戏内公告读取祈愿和活动时间，从米游社读取前瞻兑换码，从官方启动器读取背景和资讯 |
| `src/HutaoLauncher.Core/Reminders` | 便笺和战绩提醒 |
| `src/HutaoLauncher.Core/Update` | 启动器自身的更新 |
| `src/HutaoLauncher.Core/PlayTime`、`Gacha`、`Miyoushe` | 时长、祈愿记录、便笺和签到 |
| `src/HutaoLauncher.Core/Records` | 深境螺旋、幻想真境剧诗和幽境危战战绩，以及战绩和旅行札记的自动存档 |
| `src/HutaoLauncher.Core/Characters` | 已有角色的练度 |
| `src/HutaoLauncher.Core/Cultivation` | 养成目标和材料计算 |
| `src/HutaoLauncher.Core/Ledger` | 旅行札记，按月存档 |
| `src/HutaoLauncher.Core/Achievements` | 成就列表、完成情况和 UIAF 导入导出 |
| `src/HutaoLauncher.Core/Storage` | 数据库，备份和恢复 |
| `installer/HutaoLauncher.Setup` | 安装界面（WPF，.NET Framework 4.8），内嵌下面的安装包并静默运行 |
| `installer` | Inno Setup 安装脚本和 Inno Setup 的简体中文翻译 |
| `external/genshin-fps-unlock` | 上游 `UnlockerStub` 源码，**不要修改** |
| `tests` | 单元测试、IPC 契约测试、端到端测试 |

## 构建和测试

需要 Windows 10 2004 以上、Visual Studio 2022（C++ x64 工具集）和 .NET 10 SDK。

```powershell
tools/build.ps1 -Test      # 编译上游组件并运行测试
tools/build.ps1 -Publish   # 输出到 artifacts/publish/HutaoLauncher
tools/build.ps1 -Publish -Installer   # 另外生成安装程序，需要 Inno Setup 6
```

### 启动流程

端到端测试使用 `tests/FakeGame` 里的假游戏，不会启动真游戏。它需要管理员权限和已登录的桌面，在 SSH 会话里会因为窗口不可见而超时。通过 SSH 测试时改用下面的脚本，它会在已登录的桌面会话里运行：

```powershell
tools/test-interactive.ps1
```

### 更新流程

测试使用发布目录的副本，包括“新版一启动就崩溃”时的还原。脚本只在副本中启用测试配置，数据库、设置、日志和缓存都写入副本的 `.test-data` 目录。需要管理员权限和已登录的桌面，运行前请先退出启动器和游戏：

```powershell
tools/build.ps1 -Publish
tools/test-update.ps1
```

### 安装程序

测试会真的安装和卸载，电脑上已经安装启动器时会拒绝运行：

```powershell
tools/build.ps1 -Publish -Installer
tools/test-installer.ps1
```

## 更新 README 截图

在维护者的 Mac 上运行 `tools/screenshots.sh`。脚本将工作区里的源码复制到 Windows 构建机 `kano` 的临时目录，运行截图工具，再取回三张 PNG。构建机上的 Git 工作区和已经运行的启动器不受影响。

也可以在 Windows 上以管理员身份运行 `tools/screenshots.ps1`。两种方式都需要 Windows 桌面已登录且解锁，并能联网读取官方背景和资讯。截图期间会弹出窗口，请勿移动或遮挡。要让桌面颜色透过窗口，请开启 Windows 的透明效果，露出桌面壁纸。脚本保留系统设置，不添加纯色底板。

工具在临时副本中用示例数据打开启动器，固定使用深色主题、国服和官方列表的第一张静态背景，关闭动态背景。背景或页面未加载成功时会报错，保留原有截图。

提交前检查 [启动页](screenshots/home.png)、[游戏时长](screenshots/play-time.png)和[成就](screenshots/achievements.png)的文字、图表和背景，确认没有个人信息。中英文 README 共用这三张图。

## 发布新版本

1. 修改 `Directory.Build.props` 里的版本号并提交，然后推送同名标签，例如 `git tag v0.2.0 && git push origin v0.2.0`。
2. 等 GitHub Actions 构建完成并创建草稿 Release，按需修改更新说明。说明会以纯文本显示在启动器里。
3. 在本机运行 `tools/sign-release.sh v0.2.0`，核对内容后确认，签名并公开。

更新信息用 ECDSA 签名，启动器只接受内置公钥（`src/HutaoLauncher.Core/Update/*.pem`）能验证的版本。对应的私钥在 `~/.config/hutao-launcher`：`signing-key.pem` 平时使用，`backup-key.pem` 应移到离线的地方保存，主私钥丢失时用 `HUTAO_SIGNING_KEY` 指定它。两把都丢失后，已安装的启动器就无法再自动更新。

签名的是 CI 构建出的安装包，签名前请确认草稿来自自己推送的标签。脚本会用草稿里的 `build-info.txt` 核对安装包与标签是不是同一个提交，移动标签后要等 CI 重新完成。已经公开了更新的版本时，脚本会拒绝公开旧版本。标签不包含当前公开版本的提交时也会拒绝，通常是自动发布的版本还没有合并回来：先合并它的标签，再重新打标签。

## 日常维护

### 新增数据表时

在 `src/HutaoLauncher.Core/Storage/DataBackup.cs` 里决定要不要备份，以及恢复时怎样与本机的记录合并，否则 `DataBackupTests` 会失败。登录凭据不能备份。

### 跟进上游

游戏更新后，失效的通常是 `UnlockerStub` 里的特征码，要等 [34736384/genshin-fps-unlock](https://github.com/34736384/genshin-fps-unlock) 适配。

#### 自动发布

`.github/workflows/upstream.yml` 每小时检查一次上游的正式版。`UnlockerStub` 有变化时，它会在本仓库**最新的已公开版本**上同步并递增修订号，构建和测试通过后直接签名、公开，再合并回 `main`。`main` 上还没发布的改动不会被带进去。整个过程没有人工确认，测试用的也是假游戏，不能证明解锁在真游戏里有效。

- **适配的游戏版本**取自当时正式服的版本，不是上游声明的。取不到时沿用原值。
- **失败或超时时**会开一个 Issue，关闭之前不再重试这个上游版本。如果是公开过程中断，在那次运行里点“Re-run failed jobs”继续；其他情况处理后关闭 Issue，或手动运行工作流。
- **期间公开了别的版本时**：不会再公开基于旧版本的更新，会开一个 Issue。关闭它，下次检查会在新版本上重新生成。
- **试运行**：手动运行工作流并勾选 `dry_run`，只构建和测试。再勾选 `force`，上游没有变化时也会执行。
- **停用**：在 Actions 页面停用“跟进上游”。想改成人工批准，给 `release` 环境设置审批人即可。

签名用的主私钥存放在 `release` 环境的 `UPDATE_SIGNING_KEY` 里，这个环境只允许 `main` 分支使用。更换私钥后需要重新上传，备用私钥不要上传：

```bash
gh secret set UPDATE_SIGNING_KEY --env release -R qianmokano/HutaoLauncher < ~/.config/hutao-launcher/signing-key.pem
```

#### 手动同步

```bash
tools/sync-upstream.sh 7.4   # 参数是上游已适配的游戏版本
```

然后运行 `tools/build.ps1 -Test`。如果上游改了共享内存协议，`StubContractTests` 会失败，需要同步修改 `FpsUnlocker.cs`。

游戏版本比上游已适配的版本新时，界面会给出提示；关闭帧率解锁后仍可正常启动。

### 米游社接口失效时

版本号、salt 和活动 ID 都在 `src/HutaoLauncher.Core/Miyoushe/MiyousheProtocol.cs`，可以对照其中注明的项目更新。

其中 `SaltLK2` 会随米游社 App 版本更换，只影响免开游戏同步祈愿记录。官方拒绝旧版本后，要把它和 `AppVersion` 换成同一个版本的值，只改一个会签名失败。

### HoYoLAB 接口失效时

国际服的地址、版本号和活动 ID 都在 `src/HutaoLauncher.Core/Miyoushe/HoyolabClient.cs`，登录网页在 `src/HutaoLauncher/Controls/HoyolabLoginDialog.cs`。

### 养成计算器失效时

地址在 `MiyousheClient.cs` 和 `HoyolabClient.cs` 的 `Calculator`，提交和返回的格式在 `src/HutaoLauncher.Core/Cultivation/CultivationService.cs`。材料、秘境和等级上限都由官方返回，新角色上线后不用修改。

### 旅行札记失效时

地址在 `MiyousheClient.cs` 和 `HoyolabClient.cs` 的 `Ledger`，返回的格式在 `src/HutaoLauncher.Core/Ledger`。接口只返回月份，年份按服务器日期推算。

### 活动倒计时缺少内容时

公告没有结构化的活动时间，`src/HutaoLauncher.Core/Events/GameEvents.cs` 从正文里查找。官方换了写法后，对照公告修改其中的正则表达式，并把新的写法加进 `EventTests`。

### 启动页没有背景或资讯时

地址、启动器编号和游戏编号在 `src/HutaoLauncher.Core/Events/LauncherNews.cs`，取自官方的米哈游启动器和 HoYoPlay。B 服使用国服的内容。

### 查不到前瞻兑换码时

`src/HutaoLauncher.Core/Events/LiveCodes.cs` 先从米游社官方账号的预告帖子里找节目编号（`act_id`），再查询兑换码。失效时间来自页面配置里的提示文字，官方换了写法后修改其中的正则表达式。

### 有新成就时

成就列表内置在启动器里，取自 [theBowja/genshin-db](https://github.com/theBowja/genshin-db)。等它更新到新版本后运行：

```bash
tools/sync-achievements.py 7.4   # 参数是列表对应的游戏版本
```

提交前看一下差异，确认没有成就被删除或改了编号。

### 有新的常驻五星角色时

抽卡页的“up!”标记靠常驻角色名单判断。官方把新角色加入常驻后，需要在 `src/HutaoLauncher.Core/Gacha/GachaUp.cs` 补上，否则会被误标为 UP。
