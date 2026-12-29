# HutaoLauncher

原神 PC 端启动器（WinUI 3）。直接启动游戏，并按需：

- 解锁 60 帧上限，运行中可实时调整
- 启动 BetterGI 并自动开始识别（`BetterGI.exe start`）
- 让 Starward 记录本次时长（`starward://playtime`）

支持国服、B 服和国际服，自动从米哈游启动器的注册表记录中查找，也可以手动选择。

> 帧率解锁会向游戏进程载入第三方组件，BetterGI 属于自动化工具。两者都可能违反用户协议，并导致掉线或账号处罚。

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
| `external/genshin-fps-unlock` | 上游 `UnlockerStub` 源码，**不要修改** |
| `tests` | 单元测试、IPC 契约测试、端到端测试 |

## 跟进上游

游戏更新后，失效的通常是 `UnlockerStub` 里的特征码。等 [34736384/genshin-fps-unlock](https://github.com/34736384/genshin-fps-unlock) 适配后：

```bash
tools/sync-upstream.sh 7.4   # 参数是上游已适配的游戏版本
```

然后运行 `tools/build.ps1 -Test`。如果上游改了共享内存协议，`StubContractTests` 会失败，需要同步修改 `FpsUnlocker.cs`。

游戏版本比上游已适配的版本新时，界面会给出提示；关闭帧率解锁后仍可正常启动。

## 许可证

第三方组件见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
