# AGY Computer Use

[English README](./README_EN.md) · [技术介绍页（含路由试演）](https://systemsssx.github.io/agy-computer-use/) · [下载 v1.0.0](https://github.com/systemsssx/agy-computer-use/releases/tag/v1.0.0) · [Discussions](https://github.com/systemsssx/agy-computer-use/discussions)

面向 Antigravity 的 Windows 桌面操控插件。本项目基于开源项目 [**saadkamal/opensky**](https://github.com/saadkamal/opensky)（MIT）改造，主要替换了它原本的持续视频流输入逻辑，改为本地内存环形缓存与按需取帧，并对 Windows 上的操控与防错细节做了精修。

定位很明确：做不到帧级实时操控（不适用于游戏或连续手绘拖拽），但可以在较低的 Token 消耗下，比较稳、比较快地把一整段多步桌面任务跑通。

![AGY Computer Use 窗口标注观测帧](./docs/assets/01-observe-annotated.jpg)

---

## 核心架构

### 前半段：视频取帧与动态缓存（替换持续视频流）
- **本地内存环形缓存**：常驻 `.NET 8` 进程在内存中维护近期 4 帧原图和 20 帧变化关键帧，不写磁盘，也不持续向模型推送视频流；闲置 30 秒自动释放，任务结束也可以附带清零。
- **窗口并集裁剪与分块差分**：截帧时合并主窗口和同进程右键菜单或下拉框区域，遮盖其他进程的通知横幅；按 `16×16` 网格计算局部峰值变化，避免漏拍小按钮变色或短暂提示条。
- **独立钉帧与按需取图**：最近观测帧单独钉在内存中不被滚动覆盖，按当前回合需要拉取 `latest` 单帧、`uia_only` 增量文本、`replay` 多帧回溯或无损 `crop` 局部放大。

### 后半段：基于 OpenSky 的 Windows 细节精修
- **保留 OpenSky 基础护栏**：去 Electron 化的 `koffi` `user32.dll` 键鼠合成、点击前 `240×108` 像素补丁校验（`0.3%` 容差）、快捷键规范化、隐私字段脱敏，以及人手触碰键鼠立即停止的抢权检测。
- **零截屏唤窗与 COM UIA3 静默操作**：新增窗口列举、进程别名聚焦与 Windows URI 直达；独立 MTA 线程调用 `CUIAutomation8` 支持六类静默操作（带 `400ms` 非阻塞超时与赋值回退），编号红标锚定在控件左上角不遮文字；自绘界面按需调用 `WinRT` 简体中文 OCR。
- **中文输入法与焦点保护**：改用零子进程 Win32 UTF-16 剪贴板粘贴并在贴完后恢复原剪贴板，避开中文输入法打乱字符；弹窗打断后按原 `HWND` 还原焦点，操作前提前嗅探管理员窗口（UIPI）与安全桌面。
- **回合压缩与安全闸门**：支持把动作、停稳验真与清缓存合并成一次调用，多步视觉任务由 `desktop-operator` 子代理（默认 `flash` 档）隔离截图历史；`PreToolUse` 默认 `fast` 模式放行常规点击、输入和控件操作，仅对 `Alt+F4`、`Ctrl+W`、`Delete`、`Shift+Delete`、`Meta+R`/`L` 等破坏性快捷键强制弹窗确认（可通过 `AGY_CU_REVIEW_MODE=strict` 切回逐次确认）。

更完整的拆解、真机实拍与交互式路由试演请查看 **[技术介绍页](https://systemsssx.github.io/agy-computer-use/)**。

---

## 安装与部署

### 使用预编译发行包
从 [Release v1.0.0](https://github.com/systemsssx/agy-computer-use/releases/tag/v1.0.0) 下载 `agy-computer-use-v1.0.0-win-x64.zip`（`11.72 MB`），解压后在 PowerShell 运行：

```powershell
.\install.ps1
```

插件会部署到 `%USERPROFILE%\.gemini\config\plugins\computer-use\`，运行环境要求 Windows 10 / 11 x64、Node.js 22+ 与 .NET 8 Desktop Runtime。

### 从源码编译验证
需要额外安装 .NET 8 SDK：

```powershell
npm install
npm run deploy
npm test
npm run test:live
```

---

## 边界与致谢

- 普通权限下受 Windows UIPI 限制无法操作管理员提权窗口；UAC 弹窗、锁屏及开启 DRM 或 `WDA_EXCLUDEFROMCAPTURE` 的窗口无法采集，遇到时会暂停并提示人工处理。
- 本项目基于 [saadkamal/opensky](https://github.com/saadkamal/opensky)（MIT License）改造，同样遵循 [MIT License](./LICENSE) 开源。
