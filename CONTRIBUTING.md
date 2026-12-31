# 贡献指南

欢迎提交问题和改进。较大的改动请先开 Issue 说明想法，确认方向后再动手。

## 提交问题

- 先搜索已有的 Issue，并确认使用的是[最新版本](https://github.com/qianmokano/HutaoLauncher/releases/latest)。
- 不要公开米游社凭据、祈愿记录链接（含 `authkey`）、`data.db` 等内容。
- 安全问题请按[安全策略](SECURITY.md)私下报告。

## 提交代码

1. 从 `main` 新建分支，构建环境和命令见 [开发和维护](docs/development.md#构建和测试)。
2. 改动逻辑时补上对应的测试，并运行 `tools/build.ps1 -Test`。
3. 改动更新流程或安装程序时，另外运行 `tools/test-update.ps1` 或 `tools/test-installer.ps1`。
4. 向 `main` 提交 Pull Request，说明改了什么、为什么改、怎么验证的。界面改动请附截图。

请注意：

- 不要修改 `external/genshin-fps-unlock` 里的源码。帧率解锁本身的问题请反馈给[上游](https://github.com/34736384/genshin-fps-unlock)，适配后用 `tools/sync-upstream.sh` 同步。
- 引入新的第三方组件或移植代码时，确认许可证允许，并更新 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
- 不接受自动识别或绕过人机验证的改动。

提交的贡献按本项目的 [MIT 许可证](LICENSE)发布。
