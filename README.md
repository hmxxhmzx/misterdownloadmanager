# MDM Lite · Windows + Chrome

**开发中，尚未发布。** 本版在 [Mister Download Manager](https://github.com/anefzaoui/misterdownloadmanager) 的 Rust 客户端、下载引擎和 Chrome 扩展上做精简。历史发布的 Lite 1.x 使用另一套程序和协议，不能与本版混用。

[开发与验收方案](docs/windows-chrome-lite-plan.md) · [English](#english) · [许可证](LICENSE)

## 使用流程

- 登录 Windows 后静默进入托盘。双击图标打开原版任务列表，使用“添加 URL”输入或粘贴 HTTP(S) 链接。
- Chrome 发起文件下载时，扩展把请求交给本机 MDM。确认窗口可改文件名和目录，默认沿用上次选择。开始后查看进度。
- MDM 负责文件传输。服务器允许时并行分块，拒绝分块但允许普通 GET 时继续在 MDM 内单连接下载。
- 仅打包简体中文和英语。扩展不注入页面脚本，不嗅探媒体。保存位置不按文件类型分类。

### 登录下载和隐私

扩展需要下载、本机消息、Cookie、网络请求及 HTTP(S) 站点权限。它短暂记录请求方法和重定向信息，在下载时把相关地址的 Cookie、来源页、浏览器标识和文件信息传给本机宿主。登录附件是否成功取决于站点是否允许 MDM 重发请求。一次性链接、设备绑定、需要特殊请求头的下载可能失败。

宿主拒绝或无法连接时，Chrome 保留原下载。已识别的非 GET 请求、隐身窗口、浏览器生成的 blob 文件和被 Chrome 标记为危险的下载不交接。收到宿主确认后扩展才请求取消 Chrome 下载。确认丢失、极小文件抢先完成等情况仍需实测。请勿公开本地任务库、日志、浏览器资料或含签名的链接。

## Windows 开发构建

使用 Windows 10/11、Visual Studio C++ 构建工具、Rust stable MSVC 1.98+、CMake、LLVM、NASM 和 Python 3.10+。在仓库根目录执行以下命令。

```powershell
py -3 tools/windows-lite/build.py
```

1. 退出旧客户端，停用旧下载扩展。将 `target/mdm-lite-windows.zip` 解压到固定、可写的非临时目录。
2. 运行 `setup.cmd`，为当前用户注册 Chrome 宿主和登录自启。无需管理员权限。程序默认使用独立的 `%APPDATA%\misterdownloadmanager-lite` 目录。
3. 在 `chrome://extensions` 开启开发者模式，选择“加载已解压的扩展程序”，指定解压后的 `chrome` 目录。不要直接加载仓库中的上游扩展目录。
4. 停用时退出程序，移除 Chrome 扩展，在解压目录执行 `.\setup.cmd remove`。本地任务和下载文件会保留。

Windows 实机联调和完整发行构建尚未验证。部分原版模块仍在源码及依赖中，精简版通过 Cargo 功能开关限制入口。旧的 `lite/` 和上游多浏览器打包脚本不参与本构建。

## English

**Development build, pending Windows and Chrome verification.** This fork trims the upstream Rust desktop UI, download engine integration and Chrome extension. The previous 1.x client and extension are incompatible.

Double-click the tray icon to add an HTTP(S) URL or start a download in Chrome. Choose the name and folder in MDM. The client remembers the last folder, shows progress and uses a single stream when the server rejects ranges but accepts a normal GET. English and Simplified Chinese are packaged.

The extension uses download events, native messaging, cookies and HTTP(S) request metadata. It passes relevant session cookies and redirect context to the local client. Sites may reject replayed requests. Known non-GET exports, private downloads, unsafe items and browser-generated blobs stay in Chrome. Keep local history and logs private.

Build on Windows 10/11 with Rust stable MSVC 1.98+, Visual Studio C++ tools, CMake, LLVM, NASM and Python 3.10+. Run `py -3 tools/windows-lite/build.py`. Extract the ZIP to a permanent writable folder, run `setup.cmd` for per-user registration and startup, then load its `chrome` folder unpacked in Chrome developer mode. To unregister, exit MDM, remove the extension and run `.\setup.cmd remove`.

## License

Copyright (c) 2026 Ahmed Nefzaoui. Modified 2026-12-27 for Windows and Chrome, including the desktop profile, browser integration and packaging. Distributed under [GPL-3.0-or-later](LICENSE) without warranty. See [third-party credits](ATTRIBUTION.md). Corresponding source and build instructions are in this repository.
