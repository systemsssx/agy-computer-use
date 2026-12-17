# Changelog

All notable changes to **AGY Computer Use** are documented in this file.

## [v1.0.0] - 2026-12-17

### Added
- **Windows Native Sidecar (`AgyDesktopSidecar`, .NET 8 `win-x64`)**:
  - Dual-track zero-disk memory ring buffer (4-frame full-res Hot Track + 20-frame JPEG Event Track) with `16×16` tile-max pixel diff, 30s idle auto-eviction, instant `clear_cache`, timestamped `replay` contact strip stitching, and `_pinnedObserveFrame` historical lossless `crop`.
  - Dedicated MTA-thread COM UIA3 engine (`CUIAutomation8`) with `WM_GETOBJECT` Chromium wake-up, privacy regex filtering, `WindowFromPoint` occlusion checks, incremental `+ / - / ~` control diffs, and 6 silent patterns (`invoke` with 400ms non-blocking modal guard, `set_value` with readback check, `toggle`, `select`, `expand`/`collapse`, `scroll_into_view`).
  - Built-in WinRT `Windows.Media.Ocr` engine preferring `zh-Hans*` (Chinese + English) with automatic inter-CJK space normalization.
  - Multi-monitor `PerMonitorV2` DPI handling, UIPI elevated-window detection, secure-desktop detection, same-process popup union cropping, foreign notification toast masking, IME English guard, and zero-screenshot `list_windows` / `focus_window` activation.
- **OpenSky Guard & MCP Server (`computer-use_desktop`)**:
  - Five tools: `desktop_launch` (`launch_or_focus` / `focus` / `launch` / `list_windows` + `observeAfter`), `desktop_observe` (`latest` / `uia_only` / `replay` / `crop` / `ocr`), `desktop_uia_act`, `desktop_act` (1–5 step guarded micro-batch + `observeAfter` / `clearCacheAfter`), and `desktop_status`.
  - Pure `koffi` Win32 `user32.dll` input synthesis, zero-subprocess UTF-16 clipboard backup/restore paste, non-Electron `240×108` `patchMatches` visual TOCTOU check, automatic React/Electron `set_value` fallback, post-approval `HWND` focus recovery, and human mouse/keyboard takeover abort.
- **Antigravity Plugin Bundle**:
  - `plugin.json`, `mcp_config.json`, `hooks.json` + self-contained `hooks/gate.mjs` (default `fast` mode allowing normal clicks/typing/UIA/launch while enforcing `force_ask` on destructive shortcuts like `Alt+F4`, `Ctrl+W`, `Delete`, `Shift+Delete`, `Meta+R`/`L`; optional `AGY_CU_REVIEW_MODE=strict`), `skills/computer-use/SKILL.md`, `agents/desktop-operator.md` (embedded cheatsheet + `flash` tier default), `rules/AGENTS.md`, and `install.ps1` one-click release installer.
