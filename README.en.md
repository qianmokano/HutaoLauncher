<div align="center">

<img src="src/HutaoLauncher/Assets/App.svg" width="112" alt="HutaoLauncher icon">

# HutaoLauncher

A Genshin Impact launcher for Windows with support for the China, Bilibili and global servers

[简体中文](README.md) | English

[![Build](https://github.com/qianmokano/HutaoLauncher/actions/workflows/build.yml/badge.svg?branch=main)](https://github.com/qianmokano/HutaoLauncher/actions/workflows/build.yml)
[![Latest release](https://img.shields.io/github/v/release/qianmokano/HutaoLauncher?label=release)](https://github.com/qianmokano/HutaoLauncher/releases/latest)
[![License](https://img.shields.io/github/license/qianmokano/HutaoLauncher?label=license)](LICENSE)

[Download](https://github.com/qianmokano/HutaoLauncher/releases/latest) · [Screenshots](#screenshots) · [Installation](#installation) · [First launch](#first-launch) · [Usage](#usage) · [Data and privacy](#data-and-privacy) · [Contributing](#contributing)

</div>

> [!WARNING]
> FPS unlocking loads a third-party component into the game process, and BetterGI is an automation tool. Both may violate the game's terms of service and lead to disconnections or account penalties.

> [!NOTE]
> The launcher and its installer are only available in Simplified Chinese. This page gives the Chinese labels where you need them.

## Screenshots

![HutaoLauncher home page in dark mode showing wish countdowns, today's play time, resin and pity](docs/screenshots/home.png)

The screenshots use a sample account and game records. See also [play time](#play-time) and [achievement progress](#achievements).

## Features

| Task | Where to go |
|---|---|
| Start the game | Select a client on "启动" (home) and [switch game accounts](#switching-game-accounts) on the China or global servers. You can also launch directly from a [desktop shortcut](#desktop-shortcut) or the taskbar menu. |
| Set launch options | Use "启动设置" (launch settings) for [FPS unlock and BetterGI](#fps-unlock-and-bettergi) and play time recording. Open "设置" (settings) for window mode, window size and extra launch arguments. |
| Check today's progress | The [home page](#home-page-and-theme) shows play time, resin, pity, materials you can farm today, official news, event countdowns and [livestream codes](#livestream-codes). |
| Manage daily tasks | Open "便笺" (notes) to check resin and expeditions, [check in manually or automatically](#check-in-and-human-verification) and set [Windows reminders](#reminders). |
| Plan character builds | Review [characters](#characters), including levels, constellations, talents, equipment and stats. Set [build goals](#build-planner) for several characters to see the combined materials you still need. |
| Track wishes and achievements | [Sync wish history](#wish-history) under "抽卡" (wishes) to track pity, rate-up results and 50/50 wins, or create a share image. Track [achievements](#achievements) by category under "成就". |
| Keep your records | Review [battle records](#battle-records), [Traveler's Diary](#travelers-diary) and [play time](#play-time), enable [automatic archiving](#automatic-archiving) or [move your data to a new PC](#backup-and-restore). |
| Organize screenshots | Open "截图" (screenshots) to browse screenshots, open their folder or select several to copy or move to the Recycle Bin. |

## Installation

Requires **64-bit Windows 10 version 2004 or later**. Use the official launcher to install or update Genshin Impact. HutaoLauncher only [updates itself](#after-a-game-update).

1. Close the game and download `HutaoLauncher-<version>-Setup.exe` from the [releases page](https://github.com/qianmokano/HutaoLauncher/releases/latest).
2. Run the installer. It has no code signing certificate, so Windows may show "Windows protected your PC". Confirm that the file came from this project's releases page before deciding whether to proceed under "More info".
3. Choose an installation folder. The installer prefers `D:\HutaoLauncher` and falls back to `Program Files\HutaoLauncher` on the system drive if D is unsuitable. Choose a local NTFS drive with at least 800 MB free.

When reinstalling, the installer closes the launcher and keeps the current location by default. If you choose a different empty folder, it removes the old copy after a successful installation. Your settings and data stay in place. The launcher cannot open during installation, removal or updates.

### Using the zip package

You can also extract the entire `HutaoLauncher-<version>-win-x64.zip` archive and run `HutaoLauncher.exe`. Use a folder that standard users cannot write to, such as `C:\Program Files\HutaoLauncher`. Avoid Downloads and the desktop for the reasons in [Security notes](#security-notes).

### First launch

1. Open HutaoLauncher and read the risk notice. The launcher checks the registry entries created by the official launchers, including HoYoPlay. If it finds multiple clients, choose one at the top right of "启动" (home).
2. If it finds none, click "选择游戏程序" (choose game executable). Select `YuanShen.exe` for China or Bilibili, or `GenshinImpact.exe` for global servers. HutaoLauncher identifies Bilibili from `config.ini` in the game folder. To correct a selection, use "启动设置 → 游戏程序 → 更换" (launch settings → game executable → change).
3. Open "启动设置" (launch settings) to the right of "启动游戏" (start game). **FPS unlock is on by default with a target of 120 FPS.** Turn off "解锁帧率" before starting if you don't want to use it. You can also toggle BetterGI and play time recording here.
4. Click "启动游戏". Signing in to Miyoushe or HoYoLAB is optional for launching the game. To view notes, battle records or characters, open "便笺" (notes) and choose "扫码登录米游社" (scan with the Miyoushe app for China) or "登录 HoYoLAB" (sign in to HoYoLAB for global servers).

Each client remembers its window mode, window size, extra arguments, background power saving, FPS settings and BetterGI toggle. The first time you switch to a new client, it inherits the current settings.

### Uninstalling

Uninstall it from "Installed apps" in Windows. Your settings, wish history, battle records, Traveler's Diary, achievements, play time, and encrypted Miyoushe and HoYoLAB credentials and game logins are kept. If you no longer need them, delete `%LocalAppData%\HutaoLauncher` manually.

### Security notes

The launcher runs as administrator. If ordinary programs can modify it, or the programs it starts, malware on your PC could use that to gain administrator rights.

- **The launcher**: the installer makes the installation folder writable by administrators only. It's best to install directly under a drive root or Program Files, because otherwise a parent folder could still be replaced.
- **The game and BetterGI**: the launcher runs both as administrator, so they are also best kept in protected folders.
- **Known limitation**: the paths of these two programs come from the current user's settings and registry. Malware running under your account could still change them, and the launcher can't fully prevent this.

## Usage

### FPS unlock and BetterGI

- In "启动设置" (launch settings), you can remove the game's 60 FPS cap and adjust the target frame rate while playing.
- With BetterGI integration enabled, BetterGI starts with the game and begins recognition automatically. If the launcher can't find it, open "设置 → BetterGI 位置" (settings → BetterGI location) and click "浏览" (browse) to select the executable.

### Home page and theme

- Click today's play time, Original Resin or Character Event Wish pity at the bottom to open "时长" (play time), "便笺" (notes) or "抽卡" (wishes). These figures come from local records. Resin is estimated from the most recently fetched notes, and pity updates when you [sync wish history](#wish-history).
- Open "今天可以刷" (farm today) to see available domains and missing materials. Click an account to open its [build planner](#build-planner).
- When multiple backgrounds or an animated one are available, use "切换背景" (switch background) at the top right to choose artwork or turn off "播放动态背景" (play animated backgrounds). In "设置 → 外观" (settings → appearance), switch from the default dark theme to "浅色" (light) or "跟随系统" (follow the system).
- Official artwork and news, wish and event countdowns, and livestream codes use the network without requiring a login. You can turn each group off in "设置 → 启动页" (settings → home page). The accent color comes from the artwork and switches to the Windows accent color when artwork and news are off.

### Desktop shortcut

Choose a client on the home page, then create the shortcut in settings. When you start the game from it:

- FPS unlock, BetterGI and play time recording work as usual, and the launcher exits after the game does. The launcher window only appears if there is a problem.
- The launcher needs administrator rights, so the Windows User Account Control prompt still appears.
- To use the launcher itself, open it as usual.
- Create the shortcut again if you move the launcher. Uninstalling doesn't remove it.

You can also right-click the launcher's taskbar icon to start any client it has found. This works the same way as the desktop shortcut.

### Switching game accounts

1. Sign in to the first account in the game, enter the game world once, then exit the game.
2. On the home page, click the account button next to the client and choose "保存当前登录的账号" (save the signed-in account).
3. Repeat for your other accounts, then switch between them from the same menu. You can only switch while the game is closed.

If you change accounts in the game but don't enter the world, the launcher can't tell who the login belongs to and may save it to the previous account. If switching then opens the wrong account, choose "恢复上一份登录信息" (restore the previous login) in the same menu.

A saved login stops working after you sign out in the game or change your password. Sign in again and save it again. The Bilibili server uses its own login and isn't supported.

### Play time

![Play time summary with a 15-day bar chart and a heatmap of daily play time over the past year](docs/screenshots/play-time.png)

- Use "时长 → 更多 → 从 Starward 导入" (play time → more → import from Starward) to import your history. Starward counts Bilibili play time as China server time, and imported records keep that classification.
- Turning off "记录时长" (record play time) ends the current session. Turning it back on starts a new session and excludes the time in between.
- While the launcher is open, it also records games started elsewhere, but doesn't load the unlock component or start BetterGI for them. Click "应用解锁和联动" (apply unlock and integrations) if you want that.
- Time while the computer is asleep is not counted. A new record starts after it wakes up. If the launcher was closed during the sleep, recording starts from the last wake-up.
- If you close the window while the game is running, the launcher keeps recording in the background and exits when the game does. Turn off "记录时长" (record play time) if you don't want it to stay in the background.

### Check-in and human verification

- With automatic check-in on, the launcher checks every 10 minutes while it is running. Characters that already have a result for the day don't trigger further requests. It retries after connection problems, timeouts and server errors, but stops for the day if it hits something like human verification.
- Real-time notes and check-in use unofficial APIs and may trigger account risk controls. If human verification comes up, you can complete it yourself in the launcher, which requires the WebView2 runtime included with Windows. The launcher never solves or bypasses verification automatically.
- On global servers, check-in is per HoYoLAB account, so an account with several characters checks in once a day. If HoYoLAB asks for verification, complete it in the HoYoLAB app or website.
- HoYoLAB sign-in only supports email or username with a password, not Google, Facebook or other third-party sign-in. You need to sign in again when the login expires.

### Wish history

- Click "更新记录" (update records) on the "抽卡" (wishes) page. China server characters signed in to Miyoushe on the "便笺" (notes) page can sync without opening the game. For other accounts, open the wish history in the game first.
- Sync regularly because the official API only covers recent wishes. If entries are missing, use "更多 → 全部更新" (more → full update) to fetch all records still available.
- "更多 → 每天自动更新" (more → update daily) is off by default. When enabled, it syncs characters signed in to Miyoushe once a day while the launcher is running. This uses an unofficial API. If it stops working, choose "从游戏缓存更新" (update from game cache).
- In "更多" (more), you can import [UIGF](https://uigf.org) v2 through v4 files, export v4 files or generate a share image on your PC. You can hide part of your UID in the image.

### Battle records

- After signing in, open "战绩" (records) to see your Spiral Abyss, Imaginarium Theater and Stygian Onslaught results and teams. The official API only covers the most recent periods, so open the page at least once per period or turn on [automatic archiving](#automatic-archiving) to keep a complete history.
- Opening the page fetches records at most once an hour per character. They are not fetched in the background unless automatic archiving or the battle reminder is on.
- Saved records are kept after you sign out.

### Characters

- After signing in, open the "角色" (characters) page. Characters are only fetched when you open the page or refresh manually, automatically at most once an hour per account, and never in the background.
- Only the latest result is kept, and it is deleted when you sign out.
- Talent levels are the ones shown by the official app and may include bonuses from constellations.

### Build planner

- Pick a character on the "角色" (characters) page, click "加入养成" (add to planner) and set your goals, then open the "养成" (planner) tab to see what you still need. Only the goals are saved, so the amounts go down after you level up in the game and refresh.
- Materials are computed by the official enhancement calculator, which needs permission to read your game data. The launcher tells you if it is off, and only changes this account setting when you click "开启同步" (enable sync).
- Data is only fetched when you open the planner, change a goal or refresh manually. Levels are read automatically at most once an hour.
- "今天可以刷" (farm today) lists missing materials from domains open today for accounts on the selected client. The schedule updates at 04:00 server time. Quantities come from the last time the planner fetched them, so refresh the planner after farming.
- If the official API doesn't return your inventory, only the total amounts are shown. When a weapon is exactly level 20, 40, 50, 60, 70 or 80, the calculator can't tell whether it is already ascended, so one ascension may be counted twice.
- After you switch weapons, the old weapon goal is no longer counted and needs to be set again.
- Goals are kept after you sign out. The fetched levels and materials are deleted.

### Traveler's Diary

- After signing in, open the "札记" (diary) page and click a bar to switch months. The official API only covers the last three months, so open the page at least once every two months, or turn on [automatic archiving](#automatic-archiving), to keep a complete history.
- Opening the page fetches the diary at most once an hour per character. It is not fetched in the background unless automatic archiving is on.
- The official API only breaks down Primogems by source. For Mora, only the total is available. The wish count is based on Primogems alone and doesn't include Fates you receive directly.
- Saved months are kept after you sign out.

### Automatic archiving

- Turn on "自动存档战绩和旅行札记" (archive battle records and diary automatically) in settings. It is off by default. While the launcher is running, it fetches battle records once after each reset on the 1st and 16th, and last month's diary once from the 3rd.
- It retries after connection problems, timeouts and server errors, but stops for the day if it hits something like human verification. Open the "战绩" (records) page to complete it.

### Achievements

![Achievement progress by category on the left, with requirements, rewards and completion dates on the right](docs/screenshots/achievements.png)

- There is no official API for achievements, and the launcher doesn't read them from the game. Tick them yourself or use [UIAF](https://uigf.org/zh/standards/uiaf.html) files to import and export them.
- UIAF files don't contain a UID, so they are saved to the account selected on the page. Importing never marks a completed achievement as incomplete.
- For achievements with several stages, ticking a later stage also ticks the earlier ones.
- The achievement list is updated with the launcher. Newer achievements that aren't in the list yet are still saved, and appear after you update.

### Livestream codes

- Only the China and Bilibili servers are supported. Codes appear on the home page as they are released during the show and are hidden once they expire. Redeem them in the game's account settings. The launcher doesn't redeem them for you.

### Backup and restore

In "设置 → 存档" (settings → archives), click "备份" (back up) to save play time, wish history, battle records, Traveler's Diary, achievements and build goals to a single `.hutaobackup` file. On the new PC, click "选择备份" (choose backup), check the date and record counts, then click "恢复" (restore). Logins and launcher settings are excluded.

- Restoring merges records with those on your PC. You can restore the same backup more than once. For the same battle period, the launcher favors more complete details. If both copies cover the same details, it keeps the newer one.
- A diary month is replaced only if the backup entry is newer and neither Primogem nor Mora income is lower than in the local entry.
- Completed achievements stay complete, and existing build goals stay unchanged.
- Achievements you unticked and build goals you deleted after making the backup come back when you restore it.
- Newer launcher versions can restore backups from older ones, but not the other way around.
- Backup files aren't encrypted and contain your UID and game records, so don't share them publicly.

### Reminders

Open "便笺 → 提醒" (notes → reminders) to schedule Windows notifications for a resin threshold, completed expeditions, full Realm Currency, Parametric Transformer cooldown or unfinished battle periods. Once scheduled, notifications work even when the launcher is closed.

- With any reminder other than the battle one on, the launcher fetches your real-time notes each time the game exits and reschedules notifications from the latest data. If you have played on another device, opening the "便笺" (notes) page also updates them.
- You may not get a notification if the PC is off or asleep when it is due.
- The official data only gives a rough remaining time for the Parametric Transformer, such as "6 days". The notification is set for the latest possible time, so it may be up to a day late.
- The battle reminder is sent at 20:00 server time on the third-to-last day and the last day of a period. It stops once you have all Spiral Abyss stars, or any result in Imaginarium Theater or Stygian Onslaught.
- For the battle reminder, the launcher fetches battle records after the two monthly resets and, near the end of a period, once a day and after the game exits. It can't remind you about a new period if the launcher hasn't been opened since the reset. If you finished on another device, open the "战绩" (records) page to update it.

### After a game update

The launcher tells you when your game is newer than the version the FPS unlock component supports. You can still start the game with FPS unlock turned off, then turn it back on once a launcher update adds support.

To update HutaoLauncher, open "设置 → 关于" (settings → about) and click "检查更新" (check for updates). If an update is available, click "更新并重启" (update and restart) to download, verify and install it. The launcher attempts to restore the previous version if the new one fails to start. If the button reads "打开下载页" (open download page), download the new version from the releases page and [install it manually](#installation).

## Data and privacy

Settings and data are stored on your PC in `%LocalAppData%\HutaoLauncher`:

| File | Contents |
|---|---|
| `settings.json` | Settings |
| `data.db` | Play time, wish history, battle records, Traveler's Diary, achievements, Miyoushe and HoYoLAB accounts, saved game accounts and the last fetched real-time notes and characters, build goals and materials (SQLite) |
| `events.json` | Cached wish and event times. Safe to delete at any time |
| `launcher` | Cached official artwork and news for the home page. Safe to delete at any time |
| `codes.json` | Cached livestream codes. Safe to delete at any time |
| `icons` | Character, weapon, artifact and material icons, downloaded from official miHoYo servers and cached. Safe to delete at any time |
| `data.db.bak` | Temporary backup made during a launcher update, deleted the next time the launcher opens after updating |
| `webview` | Browser data from the human verification and HoYoLAB sign-in pages, without login cookies. Safe to delete at any time |
| `error.log` | Program errors, without login credentials |

The launcher goes online for the following:

- **Wish history**: synced from miHoYo's official API. If you are signed in to Miyoushe, your credentials are used to request access. Character, weapon, artifact and material icons are also downloaded from miHoYo.
- **Real-time notes, check-in, battle records, characters, build planner and Traveler's Diary**: Miyoushe and HoYoLAB credentials are encrypted with Windows DPAPI, so only the current Windows user can decrypt them. Miyoushe credentials are only sent to miHoYo domains, and HoYoLAB credentials only to `hoyolab.com`. Signing out on the "便笺" (notes) page deletes them.
- **Build planner**: the current and target levels of the characters, weapons and talents you set goals for are sent to miHoYo's official calculator together with your UID.
- **Device registration**: on the China server, the first time you fetch notes, battle records, characters, build materials or the Traveler's Diary, or check in, the launcher registers the device with miHoYo to get an identifier, because requests for notes are rejected without one. It submits a randomly generated device ID, your time zone, your language and the number of processor threads.
- **Human verification**: the verification component is loaded from GeeTest (geetest.com), the provider Miyoushe uses. The page contains no login credentials.
- **Official artwork and news**: read from the official launcher's API when you open the home page, at most once every 4 hours. The background and banner images are downloaded from miHoYo. No account information is sent, and it can be turned off in settings. Animated backgrounds are on by default. Each video is about 10–20 MB, and is downloaded and played only on AC power and never downloaded on metered networks. Videos don't play while the game is running or when Windows animation effects are turned off. You can turn them off under "切换背景" (switch background).
- **Wish and event countdowns**: read from the official in-game announcements when you open the home page, at most once every 4 hours. No account information is sent, and it can be turned off in settings.
- **Livestream codes**: read from the official account's posts and the livestream page on Miyoushe when you open the home page, at most once every 6 hours, or every 3 minutes during the show. No account information is sent, and it can be turned off in settings.
- **GitHub**: used to check for and download updates. Automatic checks run each time the launcher starts (skipped for an hour after finding no update), send no account or device information, and can be turned off in settings.

Saved game logins are also encrypted with DPAPI. They are only read and written on your PC and are never sent anywhere. Deleting one from the account menu removes it.

## Contributing

These documents are in Chinese:

- [Contributing guide](CONTRIBUTING.md): please read it before opening an issue or submitting code
- [Development and maintenance](docs/development.md): project structure, building, testing and releasing
- [Security policy](SECURITY.md): please report vulnerabilities privately

## License

The code in this project is released under the [MIT License](LICENSE). Third-party components are covered by their own licenses, listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

This is an unofficial fan project and is not affiliated with miHoYo. Genshin Impact and its related names and images belong to miHoYo.
