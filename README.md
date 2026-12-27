# MDM Lite · Windows

[下载精简版 / Download](../../releases/latest) · [English](#english) · [GPL-3.0-or-later](LICENSE)

只做一件事：把普通 HTTP(S) 文件下载到你选的位置。支持 Chrome 接管、手动粘贴链接、记忆上次目录和独立进度窗口。没有视频嗅探、自动分类、远程控制或遥测。

### 首次使用

1. 在 Windows 10 / 11 上安装或启用 .NET Framework 4.8。解压发布包到固定的本地文件夹，保留程序旁的配置文件。
2. 双击 `MDMLite.exe`。首次运行会为当前用户注册登录自启和 Chrome 本机消息服务。以后登录时静默进入托盘。移动文件夹后需重新运行程序并重新加载扩展。
3. 打开 `chrome://extensions`，启用「开发者模式」，选择「加载已解压的扩展程序」，选中包里的 **chrome** 文件夹。仅手动下载时可略过这一步。
4. 在 Chrome 点击普通下载链接，或双击托盘图标，在列表上方粘贴链接并回车。在保存窗口确认文件名和位置。已有文件不会被覆盖。
5. 关闭进度窗口后，双击任务可重新打开。关闭列表会保留托盘进程。右键托盘选择「取消注册并退出」，再移除 Chrome 扩展并删除解压目录即可卸载。

### 下载与隐私

- 至少 1 MiB 的文件在服务器支持 Range 并提供强 ETag 时使用 8 路并发，其他情况使用单连接。任务记录仅在本次进程内保留，无跨进程续传。
- 扩展暂停普通下载，只向本机程序传递下载地址（可能包含临时令牌）和文件名。程序接收后取消 Chrome 原任务，此时取消保存也会放弃下载。无法接管时尝试恢复 Chrome 下载。极小文件可能先由 Chrome 完成。
- 不接管隐身窗口、blob 和其他扩展发起的下载。不复制 Cookie、请求头或 POST 数据。需要登录的链接可能失败或返回登录页面，可临时停用扩展后用 Chrome 下载。
- 上次目录和登录启动项存于当前用户注册表，本机消息清单位于 `%LOCALAPPDATA%\MDMLite`。不要公开分享带有私密参数的链接。程序未签名，请核对发布页 SHA-256。

## English

MDM Lite is a small Windows 10/11 downloader for direct HTTP(S) links. Extract the archive into a permanent folder, keep the config beside the executable and run **MDMLite.exe** with .NET Framework 4.8 installed. This registers silent startup at sign-in and a Chrome native messaging host for the current user.

In `chrome://extensions`, enable **Developer mode**, choose **Load unpacked** and select **chrome**. Click a download in Chrome or double-click the tray icon, paste a link and press Enter. Choose a name and folder. The last folder is remembered. Double-click an active task to reopen its progress window. To uninstall, choose **Unregister and exit** in the tray menu, remove the extension and delete the folder.

Files of at least 1 MiB use eight parallel ranges when supported with a strong ETag. Other files use one connection. Tasks are session-only. Chrome hands the URL and filename to the local app and cancels its copy on acceptance. Cancelling the save dialog then discards the request. If the app is unavailable the extension attempts to resume Chrome. Very small downloads may finish first. Incognito, blob and extension downloads are skipped. Cookies, headers and POST bodies are not forwarded. Disable the extension for authenticated downloads. There is no telemetry. The binary is unsigned.

## Build & license / 构建与许可

Run `lite/build.cmd` on Windows with .NET Framework 4.8 installed. For Linux builds and local tests see [lite/check.sh](lite/check.sh). The release consists of the executable, its config, the Chrome directory, this README and LICENSE. The matching source is in the release tag under **lite/**. Other upstream code and assets are retained for reference and excluded from the Lite build.

Modified fork of [Mister Download Manager](https://github.com/anefzaoui/misterdownloadmanager), Copyright (c) 2026 Ahmed Nefzaoui. Modification dated 2026-12-27: separate minimal Windows client, independent transfer implementation, Chrome-only extension and bilingual documentation. Distributed under GNU GPL version 3 or later, without warranty. See [LICENSE](LICENSE) and [upstream asset credits](ATTRIBUTION.md).
