# AGY Computer Use v1.0.0

First public Windows release of **AGY Computer Use** — adapted from [**saadkamal/opensky**](https://github.com/saadkamal/opensky) (MIT) by replacing its continuous video-stream input logic with a local rolling-capture dynamic cache and on-demand frame extraction, paired with deeply refined Windows OpenSky control guardrails for **low-token-quota, high-accuracy Computer Use**.

> **Positioning**: Not built for real-time frame-by-frame control (such as games or live continuous dragging) — engineered to **complete multi-step native Windows desktop tasks swiftly and accurately in one clean run**.

## First Half — Rolling Frame Extraction & Dynamic Cache (Input Reconstruction)

- **Zero-Disk Dual-Track Memory Ring Buffer (`.NET 8` Sidecar)**: Continuously captures the active display in RAM (4-frame full-res Hot Track + 20-frame JPEG Event Keyframe Track) with zero streaming cost to the model.
- **Union Cropping & `16×16` Tile-Max Diff**: Crops the foreground window plus same-process menus/popups, masks foreign system toasts, and detects subtle spinners/toasts (`>= 8%` single tile or `>= 1.5%` global).
- **Pinned Historical Frame & Dynamic Eviction**: Pins the latest observed frame (`_pinnedObserveFrame`) for lossless historical `crop` and 2–3 frame `replay` strips; auto-evicts RAM after 30s idle or immediately on `clearCacheAfter`.

## Second Half — Windows Refinements on Top of OpenSky

- **OpenSky Core Preserved**: Electron-free `koffi` Win32 `user32.dll` input synthesis, `240×108` (`0.3%` tolerance) `patchMatches` pre-click verification, shortcut validation, privacy redaction, and human-takeover abort.
- **Windows Precision Refinements**:
  - Zero-screenshot `list_windows` / `focus` / `launch_or_focus` (Chinese/English app aliases + UWP host-alias fix) and Windows URI Deep Links.
  - MTA COM UIA3 (`CUIAutomation8`) with 6 silent patterns, 400ms non-blocking `Invoke` modal guard, `set_value` readback + React clipboard fallback, top-left badge anchoring, and WinRT Chinese/English OCR with CJK space collapsing.
  - Zero-subprocess UTF-16 clipboard paste (bypasses Chinese IME corruption), exact `HWND` focus recovery, and upfront UIPI / secure-desktop sniffing.
  - `observeAfter` + `clearCacheAfter` turn compression, context-isolated `desktop-operator` subagent (`flash` tier default), and default `fast` `PreToolUse` gate (routine clicks/typing/UIA allowed so tasks run smoothly in one go; `force_ask` enforced on destructive shortcuts `Alt+F4`, `Ctrl+W`, `Delete`, `Shift+Delete`, `Meta+R`/`L`; optional `AGY_CU_REVIEW_MODE=strict`).

## Release Asset & Checksum

| File | Size | SHA256 |
| :--- | :---: | :--- |
| `agy-computer-use-v1.0.0-win-x64.zip` | `11.72 MB` (`12,291,933` bytes) | `23B227688DCDA9A8DC27EBE95D7151DA0ABF15F007B0C1F3A42B97B09A1DE68D` |

### Quick Install
Extract the archive and run `.\install.ps1` in PowerShell to deploy into `%USERPROFILE%\.gemini\config\plugins\computer-use\`. Requires Windows 10/11 x64, Node.js 22+, and .NET 8 Desktop Runtime.

- Technical Showcase Page: https://systemsssx.github.io/agy-computer-use/
- Upstream Project: [saadkamal/opensky](https://github.com/saadkamal/opensky) (MIT License)
