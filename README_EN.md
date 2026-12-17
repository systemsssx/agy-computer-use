# AGY Computer Use

[中文 README](./README.md) · [Technical Showcase & Router Console](https://systemsssx.github.io/agy-computer-use/) · [Download v1.0.0](https://github.com/systemsssx/agy-computer-use/releases/tag/v1.0.0) · [Discussions](https://github.com/systemsssx/agy-computer-use/discussions)

A Windows desktop automation plugin for Antigravity, adapted from [**saadkamal/opensky**](https://github.com/saadkamal/opensky) (MIT). It replaces continuous video-stream input with a local rolling memory cache and on-demand frame extraction, paired with Windows-focused refinements to OpenSky's control and safety stack.

Scope is straightforward: it is not meant for real-time frame-level control (such as games or continuous dragging), and instead focuses on running multi-step Windows desktop tasks reliably at low token usage.

![AGY Computer Use Annotated Observe Frame](./docs/assets/01-observe-annotated.jpg)

---

## Architecture

### Part I: Frame Extraction & Dynamic Cache (Replacing Video Streaming)
- **Local Memory Ring Buffer**: A resident `.NET 8` sidecar keeps 4 recent full-res frames and 20 change keyframes in RAM without writing to disk or streaming video to the model. Cache clears after 30s idle or on demand at task completion.
- **Window Union Cropping & Tile Diff**: Crops the union of the active window and same-process menus/popups while masking foreign system notifications. Computes `16×16` tile-max diffs to retain subtle state changes and brief toasts.
- **Pinned Frame & On-Demand Modes**: Pins the last observed frame against ring eviction and pulls only what the turn requires: a single `latest` annotated frame, text-only `uia_only` diff, a multi-frame `replay` strip, or a lossless historical `crop`.

### Part II: Windows Refinements on OpenSky
- **OpenSky Guardrails Kept**: Electron-free `koffi` `user32.dll` input synthesis, pre-click `240×108` (`0.3%` tolerance) `patchMatches` verification, shortcut normalization, privacy redaction, and human-takeover abort.
- **Zero-Screenshot Focus & COM UIA3**: Adds window listing, alias-based window focus, and Windows URI deep links. Runs `CUIAutomation8` on a dedicated MTA thread for 6 silent control patterns (with a `400ms` non-blocking `Invoke` guard and paste fallback on `set_value`), anchors red ID badges at top-left corners, and falls back to built-in `WinRT` Chinese/English OCR on custom-drawn UIs.
- **IME, Focus Restoration & UIPI Checks**: Uses zero-subprocess Win32 UTF-16 clipboard paste (restoring user clipboard contents afterward) to avoid Chinese IME garbling, restores focus by original `HWND` after interruptions, and detects elevated UIPI windows or secure desktops upfront.
- **Turn Compression & Safety Gate**: Combines act, settle verification, and cache clearing into a single call, isolates multi-step screenshots in the `desktop-operator` subagent (`flash` tier default), and defaults `PreToolUse` to `fast` mode (routine clicks, typing, and UIA pass; destructive shortcuts `Alt+F4`, `Ctrl+W`, `Delete`, `Shift+Delete`, `Meta+R`/`L` require `force_ask`; optional `AGY_CU_REVIEW_MODE=strict`).

See the full walkthrough, live captures, and interactive router console on the **[Technical Showcase Page](https://systemsssx.github.io/agy-computer-use/)**.

---

## Install

### Prebuilt Release Package
Download `agy-computer-use-v1.0.0-win-x64.zip` (`11.72 MB`) from [Release v1.0.0](https://github.com/systemsssx/agy-computer-use/releases/tag/v1.0.0), extract it, and run in PowerShell:

```powershell
.\install.ps1
```

Requires Windows 10 / 11 x64, Node.js 22+, and .NET 8 Desktop Runtime.

### Build from Source
Requires .NET 8 SDK:

```powershell
npm install
npm run deploy
npm test
npm run test:live
```

---

## Boundaries & Attribution

- Non-elevated sessions cannot send input to elevated (UIPI) windows; UAC prompts, lock screens, and DRM / `WDA_EXCLUDEFROMCAPTURE` windows cannot be captured and pause for manual handling.
- Adapted from [saadkamal/opensky](https://github.com/saadkamal/opensky) (MIT License) and released under the [MIT License](./LICENSE).
