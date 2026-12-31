<div align="center">

<img src="src/HutaoLauncher/Assets/App.svg" width="112" alt="HutaoLauncher 图标">

# HutaoLauncher

原神 PC 端启动器，支持国服、B 服和国际服

简体中文 | [English](README.en.md)

[![构建](https://github.com/qianmokano/HutaoLauncher/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/qianmokano/HutaoLauncher/actions/workflows/build.yml)
[![最新版本](https://img.shields.io/github/v/release/qianmokano/HutaoLauncher?label=%E7%89%88%E6%9C%AC)](https://github.com/qianmokano/HutaoLauncher/releases/latest)
[![许可证](https://img.shields.io/github/license/qianmokano/HutaoLauncher?label=%E8%AE%B8%E5%8F%AF%E8%AF%81)](LICENSE)

[下载](https://github.com/qianmokano/HutaoLauncher/releases/latest) · [安装](#安装) · [数据和隐私](#数据和隐私) · [参与开发](#参与开发)

</div>

> [!WARNING]
> 帧率解锁会向游戏进程载入第三方组件，BetterGI 属于自动化工具。两者都可能违反用户协议，并导致掉线或账号处罚。

## 功能

- **启动游戏**：自动从米哈游启动器的注册表记录中查找游戏，也可以手动选择；可设置窗口模式和游戏窗口大小。
- **帧率解锁**：解锁 60 帧上限，运行中可实时调整。
- **BetterGI 联动**：随游戏启动 BetterGI 并自动开始识别。
- **游戏时长**：记录和统计时长，可以导入 Starward 的历史时长。
- **祈愿记录**：同步记录，统计大小保底、UP 和小保底不歪率；支持导入 [UIGF](https://uigf.org) v2 到 v4，导出为 v4。
- **便笺和签到**（只支持国服）：用米游社 App 扫码登录，查看实时便笺、手动或自动签到。
- **提醒**：树脂恢复到设定数量、派遣全部完成、洞天宝钱存满、参量质变仪冷却完成时发送 Windows 通知，不需要启动器在后台运行。
- **自动更新**：检查到新版本后，可以一键下载、校验、替换并重启，新版打不开时自动还原。

启动页会概览今日时长、树脂和已垫抽数，只读本地数据，不联网。

## 安装

需要 64 位 Windows 10 2004 以上。

1. 在[发布页](https://github.com/qianmokano/HutaoLauncher/releases/latest)下载 `HutaoLauncher-版本号-Setup.exe`。
2. 运行安装程序。它没有代码签名证书，Windows 可能提示“已保护你的电脑”，点“更多信息”再点“仍要运行”。
3. 选择安装位置。默认是 `D:\HutaoLauncher`，没有 D 盘时是 `C:\Program Files\HutaoLauncher`，也可以选择本机的其他 NTFS 硬盘。

已经安装过的会沿用原来的位置。选择别的位置时，会移除旧位置的程序，设置和数据不变。

### 使用压缩包

也可以下载 `HutaoLauncher-版本号-win-x64.zip`，解压后使用。请把整个目录放在普通用户没有写入权限的位置，例如 `C:\Program Files\HutaoLauncher`，不要放在下载目录或桌面，原因见[安全须知](#安全须知)。

### 卸载

在 Windows 的“已安装的应用”里卸载。设置、祈愿记录、时长和加密保存的米游社凭据会保留，不再需要时请手动删除 `%LocalAppData%\HutaoLauncher`。

### 安全须知

启动器以管理员身份运行。如果普通程序能改写它或它启动的程序，本机的恶意程序就可能借此取得管理员权限，所以：

- **启动器**：安装程序会把安装目录设为只有管理员能修改。最好直接放在磁盘根目录或 Program Files 下，否则它的上级文件夹仍可能被替换。
- **游戏和 BetterGI**：启动器会以管理员身份运行它们，最好也装在受保护的目录。
- **已知限制**：这两个程序的路径来自当前用户的设置和注册表，能以你的身份运行的恶意程序仍可能改写，启动器无法完全防范。

## 使用说明

### 时长记录

- 启动器打开时，从别处启动的游戏也会记录时长，但不会载入解锁组件或启动 BetterGI，需要时点“应用解锁和联动”。
- 游戏运行时关闭窗口，启动器会留在后台继续记录，游戏退出后自动结束。关闭“记录时长”后不会留在后台。

### 签到和人机验证

- 打开自动签到后，启动器运行期间每 10 分钟检查一次，当天已有结果的角色不会再联网。断网、超时或服务器故障会重试，遇到人机验证等情况当天不再尝试。
- 便笺和签到使用非官方接口，可能触发账号风控。遇到人机验证时，可以在启动器里手动完成，需要 Windows 自带的 WebView2。启动器不会自动识别或绕过验证。

### 提醒

- 打开任意提醒后，每次游戏退出会查询一次便笺，按最新数据重新安排通知。在别的设备上玩过后，打开“便笺”页也会更新。
- 到时间时电脑关机或睡眠，可能收不到通知。
- 参量质变仪的剩余时间官方只给出大致数值（例如“6 天”），通知按最晚的可能安排，最多可能晚一天。

### 游戏更新后

游戏版本比帧率解锁组件已适配的版本新时，界面会给出提示。关闭帧率解锁后仍可正常启动，等启动器更新适配后再打开。

## 数据和隐私

设置和数据都保存在本机的 `%LocalAppData%\HutaoLauncher`：

| 文件 | 内容 |
|---|---|
| `settings.json` | 设置 |
| `data.db` | 时长、祈愿记录、米游社账号和上次查询的便笺（SQLite） |
| `icons` | 角色和武器头像，从米哈游官方地址下载后缓存，可以随时删除 |
| `data.db.bak` | 更新启动器时的临时备份，更新后再次打开启动器时删除 |
| `webview` | 人机验证页面的浏览器数据，可以随时删除 |
| `error.log` | 程序异常，不含登录凭据 |

启动器会在这些情况下联网：

- **祈愿记录**：从米哈游的官方接口同步，角色和武器头像也从米哈游下载。
- **便笺和签到**：米游社凭据用 Windows DPAPI 加密，只有当前 Windows 用户能解开，而且只会发送给米哈游的域名。在“便笺”页退出账号会删除凭据。
- **设备登记**：首次查询便笺或签到时，会向米哈游登记这台设备并取得一个标识，否则便笺会被拒绝。提交的内容是随机生成的设备编号、时区、语言和处理器线程数。
- **人机验证**：验证组件从米游社使用的验证服务商极验（geetest.com）加载，网页里没有登录凭据。
- **GitHub**：用于检查和下载更新，每天最多自动检查一次，不发送账号或设备信息，可以在设置里关闭。

## 参与开发

- [贡献指南](CONTRIBUTING.md)：提交问题和代码前请先阅读
- [开发和维护](docs/development.md)：项目结构、构建、测试和发布
- [安全策略](SECURITY.md)：安全漏洞请私下报告

## 许可证

本项目的代码使用 [MIT 许可证](LICENSE)。第三方组件使用各自的许可证，见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

本项目是非官方的爱好者作品，与米哈游没有关联。《原神》及相关名称、图像的权利归米哈游所有。
