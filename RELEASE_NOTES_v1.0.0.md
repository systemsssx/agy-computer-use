# AGY Computer Use v1.0.0

First public Windows release of **AGY Computer Use**, adapted from [**saadkamal/opensky**](https://github.com/saadkamal/opensky) (MIT) by replacing continuous video-stream input with a local rolling memory cache and on-demand frame extraction, paired with Windows refinements on top of OpenSky's control and safety stack.

Scope: not designed for real-time frame-level control (games or continuous dragging), and focused on running multi-step Windows desktop tasks reliably at low token usage.

## Part I — Frame Extraction & Dynamic Cache
- Resident `.NET 8` memory ring buffer holding 4 recent full-res frames and 20 change keyframes (zero disk writes, no continuous video streaming), auto-clearing after 30s idle or via `clearCacheAfter`.
- Same-process popup union cropping, foreign notification masking, and `16×16` tile-max change detection.
- Pinned historical frame (`_pinnedObserveFrame`) supporting `latest`, text-only `uia_only`, multi-frame `replay` strips, and lossless `crop`.

## Part II — Windows Refinements on OpenSky
- Preserved Electron-free `koffi` `user32.dll` input synthesis, `240×108` (`0.3%`) `patchMatches` verification, shortcut normalization, privacy redaction, and human-takeover abort.
- Added zero-screenshot `list_windows` / `focus` / `launch_or_focus` (with alias fixes) and Windows URI deep links.
- Dedicated MTA-thread `COM UIA3` (`CUIAutomation8`) with 6 silent patterns, `400ms` non-blocking `Invoke` guard, `set_value` readback fallback, top-left badge anchoring, and built-in `WinRT` Chinese/English OCR.
- Zero-subprocess UTF-16 clipboard paste (preserving user clipboard), `HWND` focus restoration, and upfront UIPI / secure-desktop detection.
- `observeAfter` + `clearCacheAfter` turn compression, context-isolated `desktop-operator` subagent (`flash` default), and default `fast` `PreToolUse` gate (`force_ask` on destructive shortcuts `Alt+F4`, `Ctrl+W`, `Delete`, `Shift+Delete`, `Meta+R`/`L`; optional `AGY_CU_REVIEW_MODE=strict`).

## Release Asset & Checksum

| File | Size | SHA256 |
| :--- | :---: | :--- |
| `agy-computer-use-v1.0.0-win-x64.zip` | `11.72 MB` (`12,291,933` bytes) | `23B227688DCDA9A8DC27EBE95D7151DA0ABF15F007B0C1F3A42B97B09A1DE68D` |

Extract and run `.\install.ps1` in PowerShell (requires Windows 10/11 x64, Node.js 22+, .NET 8 Desktop Runtime).

- Technical Showcase: https://systemsssx.github.io/agy-computer-use/
- Upstream Project: [saadkamal/opensky](https://github.com/saadkamal/opensky) (MIT License)
