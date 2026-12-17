# AGY Computer Use

[English README](./README_EN.md) · [专题技术介绍页（含交互路由试演）](https://systemsssx.github.io/agy-computer-use/) · [下载 v1.0.0 发行包](https://github.com/systemsssx/agy-computer-use/releases/tag/v1.0.0) · [Discussions](https://github.com/systemsssx/agy-computer-use/discussions)

本项目基于开源项目 [**saadkamal/opensky**](https://github.com/saadkamal/opensky)（MIT）改造，**核心更改了其持续视频流输入逻辑**——用本地内存环形录制动态缓存与按需取帧替代持续推流，并叠加面向 Windows 深度精修的 OpenSky 操控与安全底盘，实现**低 Token 配额下的高精度 Computer Use**（Antigravity 插件）。

> **明确产品定位**：本项目**不追求帧级实时操控**（不适用于游戏或连续手绘拖拽），而是面向真实 Windows 桌面任务，目标是**用尽量少的 Token 配额、一口气又快又稳把多步桌面操作跑通**。

![AGY Computer Use 真机窗口观测帧](./docs/assets/01-observe-annotated.jpg)

---

## 核心架构：前半段取帧缓存 × 后半段 OpenSky 精修

### 前半段：视频取帧与动态缓存逻辑（替代持续视频流输入）
- **零落盘双轨内存环形录制（`.NET 8` Sidecar）**：后台持续采集活动显示器，在内存中滚动维护 4 帧原分辨率热轨（近 5 秒）与 20 帧事件关键帧轨（近 15 秒）；不写磁盘，不向模型持续推视频流。
- **并集裁剪与 `16×16` 峰值差分**：按主窗口与同进程弹出菜单/下拉框的并集自动裁剪并遮罩异源系统通知；逐帧按 `16×16` 网格计算单格峰值变化（单格 `>= 8%` 或全局 `>= 1.5%` 即记入事件轨），不漏掉小按钮变色或一闪而过的提示条。
- **独立钉帧与四种按需取法**：最近一次观测帧单独钉在内存中不被热轨滚掉；决策瞬间按需拉取 `latest` 单帧、`uia_only` 零图增量、`replay` 2–3 帧瞬态胶片条或历史原帧无损 `crop` 局部放大。
- **动态清缓存**：闲置 30 秒自动清空内存帧；任务尾步可附带 `clearCacheAfter`，画面停稳验真后当场清零缓存。

### 后半段：基于 OpenSky 的 Windows 细节精修逻辑
- **保留 OpenSky 核心护栏底盘**：移植去 Electron 化的 `koffi` 纯 `user32.dll` 键鼠合成、点击前 `240×108`（`0.3%` 容差）局部像素补丁验真、快捷键规范化与隐私正则脱敏、人手一碰键鼠毫秒急停及后验防复读状态机。
- **零截屏唤窗与 COM UIA3 静默直触**：新增 `list_windows` / `focus` / `launch_or_focus`（含微信/计算器/VS Code 等别名纠偏）与系统 URI 直达；独立 MTA 线程调用 `CUIAutomation8` 实现六类静默动作，补齐 `Invoke` 400ms 非阻塞防模态卡死、`set_value` 回读校验与 React 粘贴回退、左上角红标锚定防遮字，以及简体中文优先并消汉字空格的 WinRT OCR。
- **中文输入法与焦点防线**：零子进程 Win32 UTF-16 剪贴板备份粘贴绕开中文拼音输入法串字；任何打断或弹窗后按原 `HWND` 自动还原焦点；提前嗅探管理员窗口（UIPI）与安全桌面。
- **压缩回合与免打扰闸门**：`observeAfter` + `clearCacheAfter` 合并单回合；多步视觉任务由内嵌精简契约的独立子代理 `desktop-operator`（默认 `flash` 档）隔离截屏历史；`PreToolUse` 默认 `fast` 档放行常规点击、输入与 UIA 操作以便一口气跑通任务，仅对 `Alt+F4`、`Ctrl+W`、`Delete`、`Shift+Delete`、`Meta+R`/`L` 等高危破坏键强制 `force_ask`（可选 `AGY_CU_REVIEW_MODE=strict` 切回逐次确认）。

> 完整的双阶段技术拆解、真机瞬态 `replay` / 钉帧 `crop` / Win11 计算器实拍切片与四层路由交互试演台，请访问 **[专题技术介绍页](https://systemsssx.github.io/agy-computer-use/)**。

---

## 快速安装

### 方式一：下载预编译发行包（推荐）
从 [Release v1.0.0](https://github.com/systemsssx/agy-computer-use/releases/tag/v1.0.0) 下载 `agy-computer-use-v1.0.0-win-x64.zip`（`11.72 MB`），解压后在 PowerShell 中执行：

```powershell
.\install.ps1
```

脚本会将插件部署到 `%USERPROFILE%\.gemini\config\plugins\computer-use\`，重开或刷新 Antigravity 插件即可生效。

### 方式二：从源码编译与验证
需要 Windows 10 / 11 x64、Node.js 22+ 与 .NET 8 SDK：

```powershell
npm install
npm run deploy
npm test
npm run test:live
```

---

## 定位边界与开源致谢

- **非实时边界**：专为低 Token 配额、一次性跑通多步桌面任务设计，不适合游戏、视频实时追踪或逐帧手绘拖拽。
- **系统安全边界**：普通权限下受 Windows UIPI 阻断无法操作管理员提权窗口；UAC 确认框、锁屏界面及开启 DRM / `WDA_EXCLUDEFROMCAPTURE` 的窗口无法采集，命中时立即暂停并提示手动接管。
- **开源致谢与协议**：本项目基于 [saadkamal/opensky](https://github.com/saadkamal/opensky)（MIT License）改造输入流架构并面向 Windows 做了深度细节精修，继续以 [MIT License](./LICENSE) 开源。
