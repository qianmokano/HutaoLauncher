# 安全策略

## 支持的版本

只为[最新版本](https://github.com/qianmokano/HutaoLauncher/releases/latest)修复安全问题。

## 报告漏洞

请不要公开提交 Issue。在 GitHub 上[私下报告漏洞](https://github.com/qianmokano/HutaoLauncher/security/advisories/new)，并尽量说明：

- 受影响的版本和 Windows 版本
- 复现步骤或概念验证
- 可能造成的影响

报告里不要附上真实的米游社凭据。

启动器以管理员身份运行，下面几类问题尤其值得报告：普通权限的程序借启动器取得管理员权限、绕过更新签名校验、米游社凭据泄露。README 的[“安全须知”](README.md#安全须知)一节列出了已知的限制。

帧率解锁组件来自 [genshin-fps-unlock](https://github.com/34736384/genshin-fps-unlock)，其自身的漏洞也请反馈给上游。
