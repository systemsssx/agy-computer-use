# AGY Computer Use

[中文 README](./README.md) · [Technical Showcase & Interactive Router](https://systemsssx.github.io/agy-computer-use/) · [Download v1.0.0](https://github.com/systemsssx/agy-computer-use/releases/tag/v1.0.0) · [Discussions](https://github.com/systemsssx/agy-computer-use/discussions)

An Antigravity plugin for Windows adapted from [**saadkamal/opensky**](https://github.com/saadkamal/opensky) (MIT) by **replacing its continuous video-stream input pipeline** with a local rolling-capture dynamic ring buffer and on-demand keyframe extraction, paired with a deeply refined Windows OpenSky execution stack — engineered for **low-token-quota, high-accuracy Computer Use**.

> **Clear Positioning**: This plugin is **not built for real-time frame-by-frame control** (such as gaming or live continuous dragging). It is purpose-built to **complete multi-step native Windows desktop tasks swiftly and accurately in one clean run** without burning token quota.

![AGY Computer Use Annotated Observe Frame](./docs/assets/01-observe-annotated.jpg)

---

## Architecture: Frame-Caching Input × Refined OpenSky Execution

### First Half: Rolling Frame Extraction & Dynamic Cache (Replacing Video Streaming)
- **Zero-Disk Dual-Track Memory Ring Buffer (`.NET 8` Sidecar)**: Continuously captures the active monitor in RAM (4 full-res Hot Track frames over ~5s + 20 compressed Event Keyframes over ~15s) with zero disk writes and zero continuous streaming to the model.
- **Same-Process Popup Union & `16×16` Tile-Max Diff**: Crops the union of the foreground window and same-process menus/popups while masking foreign toast banners; flags event frames whenever any single tile shifts `>= 8%` (or global `>= 1.5%`) so subtle spinners and transient toasts are never missed.
- **Pinned Historical Frame & 4 On-Demand Modes**: Pins the last observed frame against Hot Track eviction so the agent pulls only what it needs: single `latest` frame, zero-image `uia_only` diff, 2–3 frame transient `replay` strip, or lossless historical `crop`.
- **Dynamic Cache Eviction**: Auto-clears RAM after 30s of idle time and zeroes immediately via `clearCacheAfter` once the final action settles.

### Second Half: Windows Refinements on Top of OpenSky
- **Core OpenSky Guardrails Preserved**: Electron-free `koffi` Win32 `user32.dll` input synthesis, pre-click `240×108` (`0.3%` tolerance) visual `patchMatches` verification, shortcut normalization, privacy regex redaction, millisecond human-takeover abort, and post-action loop guards.
- **Zero-Screenshot Focus & COM UIA3 Silent Patterns**: Direct `list_windows` / `focus` / `launch_or_focus` (with Chinese/English app aliases and UWP host-alias fixes) plus Windows URI Deep Links; dedicated MTA-thread `CUIAutomation8` with 6 silent patterns, a 400ms non-blocking `Invoke` modal guard, `set_value` readback with React clipboard fallback, top-left red badge anchoring, and built-in WinRT Chinese/English OCR with CJK space collapsing.
- **Chinese IME, Focus Recovery & UIPI Defenses**: Zero-subprocess Win32 UTF-16 backup-and-paste bypasses Chinese IME mangling; exact `HWND` focus restoration resumes after interruptions; elevated UIPI windows and secure desktops are sniffed upfront.
- **Turn Compression & Frictionless Safety Gate**: `observeAfter` + `clearCacheAfter` collapse multi-step round-trips; the context-isolated `desktop-operator` subagent (`flash` tier default) embeds compact tool contracts to keep screenshots out of the main chat; the default `fast` `PreToolUse` gate allows routine clicks, typing, and UIA calls so tasks run end-to-end smoothly, enforcing `force_ask` only on destructive shortcuts (`Alt+F4`, `Ctrl+W`, `Delete`, `Shift+Delete`, `Meta+R`/`L`; optional `AGY_CU_REVIEW_MODE=strict`).

> See the full two-part technical breakdown, live `replay` / `crop` / Win11 Calculator captures, and interactive 4-layer router at the **[Technical Showcase Page](https://systemsssx.github.io/agy-computer-use/)**.

---

## Quick Install

### Option 1: Prebuilt Release Archive (Recommended)
Download `agy-computer-use-v1.0.0-win-x64.zip` (`11.72 MB`) from [Release v1.0.0](https://github.com/systemsssx/agy-computer-use/releases/tag/v1.0.0), extract it, and run in PowerShell:

```powershell
.\install.ps1
```

### Option 2: Build & Verify from Source
Requires Windows 10 / 11 x64, Node.js 22+, and .NET 8 SDK:

```powershell
npm install
npm run deploy
npm test
npm run test:live
```

---

## Boundaries & Attribution

- **Non-Realtime Scope**: Designed to finish multi-step desktop tasks cleanly in one shot under tight token budgets; not intended for games or real-time continuous dragging.
- **Windows OS Boundaries**: Non-elevated sessions cannot drive elevated (UIPI) windows; UAC prompts, lock screens, and DRM / `WDA_EXCLUDEFROMCAPTURE` windows cannot be captured and trigger an immediate pause.
- **Attribution & License**: Adapted from [saadkamal/opensky](https://github.com/saadkamal/opensky) (MIT License) with a redesigned rolling-frame-cache input architecture and Windows refinements. Released under the [MIT License](./LICENSE).
