# AGY Computer Use

**[专题展示站与交互试演](https://systemsssx.github.io/agy-computer-use/)** · [English](README_EN.md) · [Release v1.0.0](https://github.com/systemsssx/agy-computer-use/releases/tag/v1.0.0) · [Discussions](https://github.com/systemsssx/agy-computer-use/discussions)

面向 Antigravity 的 Windows 原生桌面操控插件，以本地内存环形录制按需取帧、COM UIA3 静默直触与高危快捷键闸门控制无 CLI / API 的桌面软件。

![AGY Computer Use 窗口标注观测帧](docs/assets/01-observe-annotated.jpg)

## 核心能力

- **本地内存环形录制与按需取帧**：后台零落盘采集整块显示器并按活动窗口与弹窗并集裁剪，用 `16×16` 分块差分存留最近 15 秒关键变化（闲置 30 秒自动清空），按需取最新帧、拼 2–3 帧瞬态 `replay` 胶片条或对钉住的历史帧无损局部放大。
- **零截屏唤窗与 COM UIA3 静默直触**：通过 `desktop_launch` 直接聚焦已运行窗口或系统 URI；独立 MTA 线程调用 Windows 原生 COM UIA3，支持按钮、输入框、复选框、页签、展开项与滚动六类无鼠标操作及增量树 Diff，配合系统自带 WinRT 中英文 OCR 定位文字。
- **OpenSky 护栏与分级闸门**：移植 `koffi` 直调 `user32.dll`、点击前 `240×108` 像素补丁验真、中文输入法保护、安全剪贴板粘贴与人类动键鼠即停机制；默认 `PreToolUse` 放行常规点击与输入，仅对 `Alt+F4`、`Ctrl+W`、`Shift+Delete` 等破坏性快捷键强制 `force_ask`（可设 `AGY_CU_REVIEW_MODE=strict` 切回严格逐次确认）。
- **低额度隔离调度**：多步视觉任务默认委派给内嵌精简契约的独立子智能体 `desktop-operator`（`flash` 档），主对话不堆积历史截图。

## 安装与部署

### 方式一：下载 Release 发行包（推荐）

从 [Releases v1.0.0](https://github.com/systemsssx/agy-computer-use/releases/tag/v1.0.0) 下载自包含插件包，解压后在 PowerShell 运行安装脚本即可：

| 发行文件 | 大小 | SHA256 |
| :--- | :---: | :--- |
| `agy-computer-use-v1.0.0-win-x64.zip` | `11.72 MB` | `23B227688DCDA9A8DC27EBE95D7151DA0ABF15F007B0C1F3A42B97B09A1DE68D` |

```powershell
.\install.ps1
```

### 方式二：从源码编译并部署

前置环境：Windows 10 / 11 x64、Node.js 22+、.NET 8 SDK。

```powershell
git clone https://github.com/systemsssx/agy-computer-use.git
cd agy-computer-use
npm install
npm run deploy
```

## 边界与致谢

- 无法越过 Windows 管理员提权窗口（UIPI）、UAC / 锁屏安全桌面与 DRM 防截屏保护窗口；遇到上述场景或人工接管时会自动停手。
- 原生键鼠合成、快捷键规范化、隐私过滤与局部像素验真思路移植改写自 [saadkamal/opensky](https://github.com/saadkamal/opensky)（MIT License）。
