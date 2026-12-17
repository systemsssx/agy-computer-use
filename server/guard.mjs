// OpenSky-inspired Control Operation Guard & Micro-Batch Runner for Windows.
// Enforces: UIPI/SecureDesktop sniffing, PreToolUse focus recovery, TOCTOU patchMatches verification,
// IME protection, human takeover abort, and post-action settle verification with repeat-loop prevention.

import fs from "node:fs";
import path from "node:path";
import { setTimeout as delay } from "node:timers/promises";
import { isMutatingStep, validateSteps } from "./commands.mjs";
import {
  alignPointer,
  clickAtCurrent,
  getCursorPosition,
  isUserClickingMouse,
  isUserTyping,
  movePointer,
  movedDuringAction,
  pasteTextSafely,
  pressShortcut,
  scrollWheel,
  typePacedUnicode,
} from "./native-input.mjs";

function toPhysicalPoint(cropRect, { x, y }) {
  const w = Math.max(1, cropRect.right - cropRect.left);
  const h = Math.max(1, cropRect.bottom - cropRect.top);
  return {
    x: cropRect.left + Math.min(w - 1, Math.round((x * w) / 1000)),
    y: cropRect.top + Math.min(h - 1, Math.round((y * h) / 1000)),
  };
}

function makeAttemptSignature(steps) {
  return JSON.stringify(
    steps.map((s) => {
      if (s.action.includes("click")) return [s.action, Math.round(s.x ?? -1), Math.round(s.y ?? -1)];
      if (s.action === "scroll") return [s.action, s.dy];
      return [s.action, s.text ?? ""];
    })
  );
}

function isSameRetry(a, b) {
  if (!a || !b) return false;
  if (a === b) return true;
  try {
    const pa = JSON.parse(a);
    const pb = JSON.parse(b);
    if (pa.length !== 1 || pb.length !== 1) return false;
    const [actA, xA, yA] = pa[0];
    const [actB, xB, yB] = pb[0];
    return (
      actA === actB &&
      String(actA).includes("click") &&
      Math.abs(xA - xB) < 6 &&
      Math.abs(yA - yB) < 6
    );
  } catch {
    return false;
  }
}

export class DesktopGuard {
  constructor(sidecar, dataDir) {
    this.sidecar = sidecar;
    this.dataDir = dataDir;
    this.busy = false;
    this.reset();
  }

  reset() {
    this.lastObservation = null;
    this.unverified = false;
    this.lastAttemptSignature = null;
  }

  getTargetLockFile() {
    return path.join(this.dataDir, "target_lock.json");
  }

  recordObservation(obs) {
    this.lastObservation = {
      frameId: obs.frameId,
      timestampMs: obs.timestampMs,
      windowToken: obs.foreground?.windowToken || "",
      hwndHex: obs.foreground?.hwndHex || "0x0",
      processName: obs.foreground?.processName || "",
      title: obs.foreground?.title || "",
      cropRect: obs.cropRect || obs.foreground?.cropRect,
      monitor: obs.foreground?.monitor,
      controls: obs.uia?.controls || [],
    };
    this.unverified = false;
    this.lastAttemptSignature = null;

    // Persist lightweight target lock so hooks/gate.mjs knows which HWND was being operated on
    try {
      fs.mkdirSync(this.dataDir, { recursive: true });
      fs.writeFileSync(
        this.getTargetLockFile(),
        JSON.stringify({
          hwndHex: this.lastObservation.hwndHex,
          windowToken: this.lastObservation.windowToken,
          processName: this.lastObservation.processName,
          title: this.lastObservation.title,
          updatedAt: Date.now(),
        }),
        "utf8"
      );
    } catch {}
  }

  checkHardOsBoundaries(fg) {
    if (!fg) throw new Error("Unable to query Windows foreground window.");
    if (fg.secureDesktop) {
      throw new Error(
        "Paused · Windows secure desktop (UAC prompt or lock screen) is active. User must complete it manually."
      );
    }
    if (fg.elevated) {
      throw new Error(
        `Paused · Blocked by Windows UIPI: target window '${fg.processName || fg.title}' is running as Administrator. Ask the user to handle it manually.`
      );
    }
    if (fg.minimized) {
      throw new Error(
        `Paused · Target window '${fg.processName || fg.title}' is minimized. Restore it first.`
      );
    }
  }

  /**
   * When Antigravity shows a PreToolUse permission modal, clicking "Allow" steals focus
   * onto Antigravity itself! Restore focus back to the pre-approval target HWND and verify.
   */
  async ensureTargetFocus(expectedHwndHex, expectedWindowToken) {
    let fg = await this.sidecar.call("foreground_info");
    if (
      expectedHwndHex &&
      expectedHwndHex !== "0x0" &&
      fg.hwndHex?.toLowerCase() !== expectedHwndHex.toLowerCase()
    ) {
      const restored = await this.sidecar.call("restore_focus", { hwndHex: expectedHwndHex });
      fg = restored.foreground;
      if (restored.restored) {
        await delay(90);
      }
    }
    this.checkHardOsBoundaries(fg);
    if (expectedWindowToken && fg.windowToken !== expectedWindowToken) {
      throw new Error(
        `Paused · The target window changed (now '${fg.processName || fg.title}'). Run desktop_observe before acting.`
      );
    }
    return fg;
  }

  async runUiaAction({ controlId, action, value, restoreFocus = true }) {
    if (this.busy) throw new Error("Paused · Another desktop action is already running.");
    this.busy = true;
    try {
      const expectedHwnd = restoreFocus ? this.lastObservation?.hwndHex : null;
      const expectedToken = this.lastObservation?.windowToken || "";
      const fg = await this.ensureTargetFocus(expectedHwnd, expectedToken);

      const { epochMs, baselineFrameId } = await this.sidecar.call("mark_epoch");
      const res = await this.sidecar.call("uia_act", {
        controlId: String(controlId),
        action,
        value,
        windowToken: fg.windowToken,
      });

      // Automatic React/Electron fallback for set_value if UIA readback failed
      if (!res.ok && action === "set_value" && res.fallbackRecommended && value != null) {
        const focusRes = await this.sidecar.call("uia_act", {
          controlId: String(controlId),
          action: "focus",
          windowToken: fg.windowToken,
        });
        if (focusRes.ok) {
          await delay(40);
          const checkIdle = async () => {
            if (isUserTyping() || isUserClickingMouse()) {
              throw new Error("Paused · You took control");
            }
          };
          pressShortcut("ctrl+a");
          await delay(25);
          await pasteTextSafely(value, checkIdle);
          const settled = await this.sidecar.call("wait_settled", {
            baselineFrameId,
            timeoutMs: 1200,
            stableMs: 300,
          });
          return {
            ok: true,
            usedFallback: "focus_and_clipboard_paste",
            message: `UIA ValuePattern did not trigger framework state; fell back cleanly to Focus + Ctrl+A + Clipboard Paste.`,
            epochMs,
            baselineFrameId,
            settled,
          };
        }
      }

      if (!res.ok) {
        return {
          ok: false,
          message: res.message,
          fallbackRecommended: Boolean(res.fallbackRecommended),
          epochMs,
          baselineFrameId,
        };
      }

      const settled = await this.sidecar.call("wait_settled", {
        baselineFrameId,
        timeoutMs: 1400,
        stableMs: 320,
      });
      return {
        ok: true,
        message: res.message,
        modalLikelyOpened: Boolean(res.modalLikelyOpened),
        newState: res.newState ?? null,
        epochMs,
        baselineFrameId,
        settled,
      };
    } finally {
      this.busy = false;
    }
  }

  async runBatch(rawSteps, { verifyPatch = true, pointerMode = "standard", slow = false } = {}) {
    const steps = validateSteps(rawSteps);
    if (this.busy) throw new Error("Paused · Another desktop action is already running.");
    this.busy = true;

    try {
      const mutates = steps.some(isMutatingStep);
      const attemptSig = makeAttemptSignature(steps);

      if (this.unverified && mutates && isSameRetry(attemptSig, this.lastAttemptSignature)) {
        throw new Error(
          "Paused · The previous identical action produced no visible change. Run desktop_observe and reassess instead of repeating."
        );
      }

      const expectedHwnd = this.lastObservation?.hwndHex || null;
      const expectedToken = this.lastObservation?.windowToken || "";
      const fg = await this.ensureTargetFocus(expectedHwnd, expectedToken);
      const cropRect = this.lastObservation?.cropRect || fg.cropRect;

      // TOCTOU OpenSky patchMatches check on the first positioned click before touching the mouse!
      const firstClick = steps.find((s) => s.action.includes("click") && s.x != null && s.y != null);
      if (verifyPatch && firstClick && this.lastObservation?.frameId) {
        const patch = await this.sidecar.call("patch_matches", {
          oldFrameId: this.lastObservation.frameId,
          x: firstClick.x,
          y: firstClick.y,
          cropBounds: cropRect,
        });
        if (!patch.matches && patch.reason !== "old_frame_evicted") {
          throw new Error(
            `Paused · The target changed visually before clicking (${patch.reason}, diff=${patch.diffPixels}/${patch.limitPixels}). Run desktop_observe again.`
          );
        }
      }

      const { epochMs, baselineFrameId } = await this.sidecar.call("mark_epoch");

      let lastCursor = getCursorPosition();
      const checkTakeover = async () => {
        const cur = getCursorPosition();
        if (movedDuringAction(lastCursor, cur, pointerMode) || isUserTyping() || isUserClickingMouse()) {
          throw new Error("Paused · You took control");
        }
        return cur;
      };

      const executed = [];
      for (const step of steps) {
        const a = step.action;
        if (a === "wait") {
          await delay(step.ms);
          executed.push({ action: "wait", ms: step.ms });
          continue;
        }

        await checkTakeover();

        if (step.x != null && step.y != null && (a === "move" || a.includes("click") || a === "scroll")) {
          const targetPt = toPhysicalPoint(cropRect, step);
          const frames = slow ? 12 : 1;
          const start = lastCursor;
          for (let i = 1; i <= frames; i++) {
            await checkTakeover();
            const next = {
              x: Math.round(start.x + ((targetPt.x - start.x) * i) / frames),
              y: Math.round(start.y + ((targetPt.y - start.y) * i) / frames),
            };
            movePointer(next);
            lastCursor = next;
            if (frames > 1) await delay(10);
          }
          if (a.includes("click")) await delay(15);
        }

        if (a.includes("click")) {
          await checkTakeover();
          alignPointer(lastCursor, pointerMode);
          clickAtCurrent(a === "right_click" ? "right" : "left", a === "double_click" ? 2 : 1);
          executed.push({ action: a, x: step.x, y: step.y });
        } else if (a === "move") {
          executed.push({ action: "move", x: step.x, y: step.y });
        } else if (a === "scroll") {
          await checkTakeover();
          if (step.x != null) alignPointer(lastCursor, pointerMode);
          scrollWheel(step.dy);
          executed.push({ action: "scroll", dy: step.dy });
        } else if (a === "press") {
          await checkTakeover();
          // Guard against Chinese IME swallowing single-letter shortcuts
          let imeSaved = null;
          if (!step.text.includes("+") && /^[a-z]$/i.test(step.text)) {
            imeSaved = await this.sidecar.call("ime_set_english", { hwndHex: fg.hwndHex }).catch(() => null);
          }
          try {
            pressShortcut(step.text);
          } finally {
            if (imeSaved?.ok && imeSaved.previousMode) {
              await this.sidecar
                .call("ime_restore", { hwndHex: fg.hwndHex, previousMode: imeSaved.previousMode })
                .catch(() => {});
            }
          }
          executed.push({ action: "press", text: step.text });
        } else if (a === "type") {
          await typePacedUnicode(step.text, checkTakeover);
          executed.push({ action: "type", length: step.text.length });
        } else if (a === "paste") {
          await pasteTextSafely(step.text, checkTakeover);
          executed.push({ action: "paste", length: step.text.length });
        }

        await delay(slow ? 200 : 55);
      }

      const settled = mutates
        ? await this.sidecar.call("wait_settled", {
            baselineFrameId,
            timeoutMs: 1600,
            stableMs: 340,
          })
        : { changed: false, settled: true, latestFrameId: baselineFrameId, eventFramesAfterEpoch: 0 };

      this.unverified = mutates && !settled.changed;
      this.lastAttemptSignature = this.unverified ? attemptSig : null;

      return {
        ok: true,
        executed,
        epochMs,
        baselineFrameId,
        settled,
        unverified: this.unverified,
        note: this.unverified
          ? "No visible change detected after action. Inspect the next observation before deciding; do not blindly repeat."
          : "Screen changed and settled.",
      };
    } finally {
      this.busy = false;
    }
  }
}
