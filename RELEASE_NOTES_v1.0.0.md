# AGY Computer Use v1.0.0

First public Windows release of **AGY Computer Use**, an Antigravity plugin for low-quota, high-accuracy native Windows desktop automation.

## Highlights

- **Local Rolling Capture Ring Buffer (`.NET 8` Sidecar)**: Dual-track zero-disk memory buffer (4-frame full-res Hot Track + 20-frame JPEG Event Track) with `16×16` tile-max diff, 30s idle auto-eviction, pinned historical frame `crop`, and 2–3 frame transient `replay` strips.
- **Zero-Screenshot Window Focus & COM UIA3 Silent Patterns**: Direct `launch_or_focus` / `focus` / `list_windows` plus native COM UIA3 (`invoke` with 400ms non-blocking modal guard, `set_value` with readback & clipboard fallback, `toggle`, `select`, `expand`/`collapse`, `scroll_into_view`), incremental diffs, and built-in WinRT Chinese/English OCR.
- **OpenSky Guard & `PreToolUse` Safety Gate**: Pure `koffi` Win32 input synthesis, `240×108` `patchMatches` visual verification, Chinese IME protection, focus recovery, and human takeover abort. Default `fast` gate allows routine clicks/typing while keeping `force_ask` on destructive chords (`Alt+F4`, `Ctrl+W`, `Delete`, `Shift+Delete`, `Meta+R`/`L`; optional `AGY_CU_REVIEW_MODE=strict`).
- **Context-Isolated Subagent (`desktop-operator`)**: Embedded tool schemas and `flash` tier default keep desktop screenshots out of the main conversation.

## Release Asset & Checksum

| File | Size | SHA256 |
| :--- | :---: | :--- |
| `agy-computer-use-v1.0.0-win-x64.zip` | `11.72 MB` (`12,291,933` bytes) | `23B227688DCDA9A8DC27EBE95D7151DA0ABF15F007B0C1F3A42B97B09A1DE68D` |

### Quick Install
Extract the archive and run `.\install.ps1` in PowerShell to deploy into `%USERPROFILE%\.gemini\config\plugins\computer-use\`. Requires Windows 10/11 x64, Node.js 22+, and .NET 8 Desktop Runtime.

- Showcase Blog: https://systemsssx.github.io/agy-computer-use/
- Upstream Attribution: Adapted in part from [saadkamal/opensky](https://github.com/saadkamal/opensky) (MIT License).
