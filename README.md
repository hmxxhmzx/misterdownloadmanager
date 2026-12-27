# MDM Lite · Windows

[下载精简版 / Download](../../releases/latest) · [English](#english) · [GPL-3.0-or-later](LICENSE)

从 Chrome 点击下载，或在任务列表粘贴链接。选择文件名和保存位置后即可查看进度。登录后的附件、限时链接、表单导出和网页生成的文件都可以交给同一个保存窗口处理。仅提供简体中文和英语，无视频嗅探、自动分类或遥测。

### 安装与升级

1. 在 Windows 10 / 11 上安装或启用 .NET Framework 4.8。从 Release 正文下载 Windows ZIP，解压到固定的本地文件夹。程序未签名，请核对发布页上的 SHA-256。
2. **从 1.0 升级时，请先完成现有下载，右键托盘退出旧版，同时更新程序、配置文件和整个 `chrome` 文件夹。** 启动 `MDMLite.exe`，程序会注册当前用户的登录自启和本机消息服务。以后登录时静默进入托盘。
3. 打开 `chrome://extensions`，开启开发者模式，选择「加载已解压的扩展程序」，选中 **chrome** 文件夹。如果更新到了原位置，请点扩展的「重新加载」并确认新增的网站访问权限。若路径改变，请移除旧扩展再加载新目录。刷新已打开的下载页面。
4. 建议关闭 Chrome 的「下载前询问每个文件的保存位置」，由 MDM Lite 询问一次。保持 Chrome 和托盘程序运行直到下载完成。双击托盘打开列表，双击进行中的任务可重新打开进度窗口。关闭窗口会继续下载，点击「取消下载」才会取消。
5. 卸载时右键托盘，选择「取消注册并退出」，移除 Chrome 扩展，删除解压目录。

### 登录下载与加速

- **登录后直接在网页点击下载。** Chrome 保留原请求，负责登录状态、来源校验和表单数据。手动粘贴的 HTTP(S) 链接使用独立下载器，不继承浏览器登录状态。
- **分块下载。** 对能匹配到原始 GET 响应、长度至少 1 MiB、没有内容编码且具有强 ETag 或符合条件的 Last-Modified 的文件，扩展先请求第一块。服务器返回正确的 206 范围及版本信息后，最多并发下载 8 块。全部校验并保存成功后才取消 Chrome 原任务。服务器、浏览器的连接限制和本机传输开销都会影响速度。手动下载的分块要求强 ETag。
- **保留原下载。** POST、Blob、data、单次链接无法再次访问、分块被拒绝或版本变化时，尽量使用 Chrome 原下载，避免重复提交表单。Chrome 先写到默认下载目录下独立的 `MDM-…` 临时子目录，完成后程序将文件移至你选择的位置，不覆盖已有文件。此时 Chrome 下载记录中的旧路径可能已失效。若你在 Chrome 另选位置，程序不会移动该处文件。
- **边界。** 仅处理 Chrome 提供下载文件名事件的任务。隐身、其他扩展发起、已暂停、被标记为风险的任务留给 Chrome。网页预览、站点专用客户端和没有触发浏览器下载的操作不在接管范围。若接管中断，请检查 Chrome 下载记录和临时子目录。任务列表仅保留当前会话，不支持重启后续传。

### 权限与隐私

扩展使用 downloads、nativeMessaging、webRequest 和 HTTP(S) 网站访问权限。Chrome 会提示可访问所有网站。扩展需要查看响应头来判断能否分块，并在原站请求文件。最多暂存 64 条候选响应的地址及版本、大小信息，约 15 秒后清理。扩展不申请 cookies 权限，不导出 Cookie、密码、请求头、表单正文或完整下载链接。文件名、站点主机名、文件分块或本机临时路径通过本机消息传输。最后目录和自启项保存在当前用户注册表，本机消息清单在 `%LOCALAPPDATA%\MDMLite`。

## English

**Install or update both components.** On Windows 10/11 with .NET Framework 4.8, exit the old tray process after active downloads finish. Extract the Windows ZIP to a permanent folder and run **MDMLite.exe**. In `chrome://extensions`, enable Developer mode and load the unpacked **chrome** folder, or reload the existing extension and grant the new site permissions. Refresh open pages. To avoid two save prompts, turn off Chrome's “Ask where to save each file before downloading”. Keep Chrome and the tray app running during browser transfers. The binary is unsigned.

Click a download on the signed-in site, choose a folder and name, and follow progress. Double-click the tray icon for the task list. Pasting an HTTP(S) link uses a separate downloader without the browser session. Tasks are session-only. To uninstall, choose **Unregister and exit**, remove the extension and delete the folder.

For eligible GET downloads of at least 1 MiB, Chrome requests one range first, then up to eight parts with a strong ETag or qualifying Last-Modified date. Actual speed depends on the server, connection limits and local overhead. If ranges fail, the original Chrome download is used when available. Forms, blobs and generated data use the original response without resubmission. Chrome stages these in a unique MDM-… folder under Downloads. The app moves the finished file to your chosen destination without overwriting existing files. Chrome history may still point to the old path. If interrupted, check Chrome downloads and the staging folder.

Only downloads reported through Chrome's filename event are eligible. Private, paused, flagged and other extensions' downloads stay in Chrome. The extension needs downloads, native messaging, webRequest and HTTP(S) site access for response metadata and range requests. Up to 64 recent candidate URLs, validators and sizes are cached briefly in memory. Cookies, request headers, POST bodies and full URLs are not sent to the app. Local messages carry the host name, filename, progress and file blocks or staging path. No telemetry.

## Build & license / 构建与许可

Run `lite/build.cmd` with .NET Framework 4.8 on Windows. On Linux, run `bash lite/check.sh` with Mono, Python 3 and Node.js 22+. Chromium and Python Playwright enable the additional browser transport tests. These use a disposable session, the actual C# pipe and receiver, and simulated extension events and save dialog. They do not validate the Windows desktop integration.

The release consists of the executable, its config, the Chrome directory, this README and LICENSE. Corresponding source is under **lite/** in the release tag. Upstream code and assets remain in the repository and are excluded from the Lite build.

Modified fork of [Mister Download Manager](https://github.com/anefzaoui/misterdownloadmanager), Copyright (c) 2026 Ahmed Nefzaoui. Modified 2026-12-27 for a separate Windows client, browser-managed downloads, parallel ranges, Chrome-only extension and bilingual documentation. Distributed under GNU GPL version 3 or later without warranty. See [LICENSE](LICENSE) and [upstream asset credits](ATTRIBUTION.md).
