# AGY Computer Use

**[Showcase & Interactive Console](https://systemsssx.github.io/agy-computer-use/)** · [中文文档](README.md) · [Release v1.0.0](https://github.com/systemsssx/agy-computer-use/releases/tag/v1.0.0) · [Discussions](https://github.com/systemsssx/agy-computer-use/discussions)

A low-quota, high-accuracy Windows desktop automation plugin for Antigravity, combining a zero-disk rolling memory capture ring buffer, COM UIA3 silent control patterns, WinRT Chinese/English OCR, and OpenSky's safety guard.

![AGY Computer Use annotated window observation](docs/assets/01-observe-annotated.jpg)

## Key Capabilities

- **Rolling Memory Capture & On-Demand Sampling**: Captures the active monitor in memory with window-plus-popup union cropping and `16×16` tile-max diff (auto-clears after 30s idle). Pulls latest frames, stitches 2–3 frame transient `replay` strips, or crops pinned historical frames losslessly without streaming API costs.
- **Zero-Screenshot Window Focus & COM UIA3 Silent Patterns**: Raises running windows or Windows URI deep links directly via `desktop_launch`; runs native COM UIA3 on an MTA thread for mouse-free `invoke`, `set_value`, `toggle`, `select`, `expand`, and `scroll_into_view` with incremental diffs plus built-in WinRT OCR.
- **OpenSky Safety Guard & Hook Gate**: Pure `koffi` Win32 input synthesis, `240×108` pre-click `patchMatches` visual verification, Chinese IME shortcut guard, clipboard-safe paste, and instant human takeover abort. The `PreToolUse` hook allows routine clicks/typing by default while enforcing `force_ask` on destructive chords (`Alt+F4`, `Ctrl+W`, `Shift+Delete`; set `AGY_CU_REVIEW_MODE=strict` for per-action prompts).
- **Context-Isolated Subagent**: Multi-step visual workflows run inside `desktop-operator` (`flash` tier by default with embedded tool schemas) so screenshots never bloat the main conversation.

## Installation

### Option 1: Prebuilt Release ZIP (Recommended)

Download from [Releases v1.0.0](https://github.com/systemsssx/agy-computer-use/releases/tag/v1.0.0), extract, and run the installer in PowerShell:

| Asset | Size | SHA256 |
| :--- | :---: | :--- |
| `agy-computer-use-v1.0.0-win-x64.zip` | `11.72 MB` | `23B227688DCDA9A8DC27EBE95D7151DA0ABF15F007B0C1F3A42B97B09A1DE68D` |

```powershell
.\install.ps1
```

### Option 2: Build & Deploy from Source

Requires Windows 10 / 11 x64, Node.js 22+, and .NET 8 SDK.

```powershell
git clone https://github.com/systemsssx/agy-computer-use.git
cd agy-computer-use
npm install
npm run deploy
```

## Boundaries & Attribution

- Respects Windows OS boundaries: cannot control elevated Administrator windows (UIPI), UAC/lock-screen secure desktops, or DRM capture-protected windows, and pauses immediately on human takeover.
- Native Win32 input synthesis, shortcut validation, privacy filtering, and patch-diff verification are adapted from [saadkamal/opensky](https://github.com/saadkamal/opensky) (MIT License).
