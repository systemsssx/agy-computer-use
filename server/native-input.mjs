// Native Windows input synthesis, clipboard paste, and human takeover detection via koffi.
// Transplanted & upgraded from saadkamal/opensky app/native.js + app/input-guard.js (MIT License)

import { setTimeout as delay } from "node:timers/promises";
import koffi from "koffi";
import { normalizeShortcut } from "./commands.mjs";

const user32 = koffi.load("user32.dll");
const kernel32 = koffi.load("kernel32.dll");

const PointStruct = koffi.struct("AgyWinPoint", { x: "int32_t", y: "int32_t" });

const SetProcessDpiAwarenessContext = user32.func("int SetProcessDpiAwarenessContext(intptr_t)");
const SetCursorPos = user32.func("int SetCursorPos(int, int)");
const GetCursorPos = user32.func("int GetCursorPos(_Out_ AgyWinPoint *)");
const mouse_event = user32.func(
  "void mouse_event(uint32_t, uint32_t, uint32_t, uint32_t, uintptr_t)"
);
const SendInput = user32.func("uint32_t SendInput(uint32_t, const void *, int)");
const GetForegroundWindow = user32.func("intptr_t GetForegroundWindow()");
const GetAsyncKeyState = user32.func("int16_t GetAsyncKeyState(int)");

// Win32 Clipboard APIs for zero-subprocess safe UTF-16 clipboard paste
const OpenClipboard = user32.func("int OpenClipboard(intptr_t)");
const CloseClipboard = user32.func("int CloseClipboard()");
const EmptyClipboard = user32.func("int EmptyClipboard()");
const IsClipboardFormatAvailable = user32.func("int IsClipboardFormatAvailable(uint32_t)");
const GetClipboardData = user32.func("void *GetClipboardData(uint32_t)");
const SetClipboardData = user32.func("void *SetClipboardData(uint32_t, void *)");
const GlobalAlloc = kernel32.func("void *GlobalAlloc(uint32_t, size_t)");
const GlobalLock = kernel32.func("void *GlobalLock(void *)");
const GlobalUnlock = kernel32.func("int GlobalUnlock(void *)");
const GlobalSize = kernel32.func("size_t GlobalSize(void *)");
const GlobalFree = kernel32.func("void *GlobalFree(void *)");

const CF_UNICODETEXT = 13;
const GMEM_MOVEABLE = 0x0002;

try {
  SetProcessDpiAwarenessContext(-4); // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2
} catch {}

// Virtual key table (Windows VK codes)
const VK = {
  enter: 13,
  tab: 9,
  space: 32,
  escape: 27,
  backspace: 8,
  delete: 46,
  left: 37,
  right: 39,
  up: 38,
  down: 40,
  home: 36,
  end: 35,
  pageup: 33,
  pagedown: 34,
  primary: 17, // Ctrl on Windows
  ctrl: 17,
  shift: 16,
  alt: 18,
  meta: 91, // Left Win
  "-": 189,
  "=": 187,
  ",": 188,
  ".": 190,
  "/": 191,
  "[": 219,
  "]": 221,
};

for (let i = 0; i < 26; i++) VK[String.fromCharCode(97 + i)] = 65 + i;
for (let i = 0; i < 10; i++) VK[String(i)] = 48 + i;
for (let i = 1; i <= 12; i++) VK[`f${i}`] = 111 + i;

// OpenSky extended-key guard (prevents Num Lock from releasing Shift on arrows/Delete/PageUp)
const EXTENDED_VKS = new Set([33, 34, 35, 36, 37, 38, 39, 40, 46]);
const MODIFIER_KEYS = new Set(["primary", "ctrl", "shift", "alt", "meta"]);

const POINTER_LIMITS = { sensitive: 6, standard: 12, relaxed: 20 };

export function getCursorPosition() {
  const pt = {};
  if (!GetCursorPos(pt)) throw new Error("Windows could not read the cursor position.");
  return { x: pt.x, y: pt.y };
}

export function getForegroundHwndHex() {
  const h = GetForegroundWindow();
  if (!h) return "0x0";
  return "0x" + BigInt.asUintN(64, BigInt(h)).toString(16);
}

export function isUserTyping() {
  for (let vk = 8; vk < 223; vk++) {
    // Skip gamepad VKs (OpenSky input-guard.js)
    if (vk >= 0xc3 && vk <= 0xda) continue;
    if (GetAsyncKeyState(vk) < 0) return true;
  }
  return false;
}

export function isUserClickingMouse() {
  for (const vk of [1, 2, 4, 5, 6]) {
    if (GetAsyncKeyState(vk) < 0) return true;
  }
  return false;
}

export function movedDuringAction(expected, current, mode = "standard") {
  const limit = POINTER_LIMITS[mode] ?? POINTER_LIMITS.standard;
  return Math.hypot(expected.x - current.x, expected.y - current.y) > limit;
}

export function movePointer(pt) {
  if (!SetCursorPos(Math.round(pt.x), Math.round(pt.y))) {
    throw new Error("Windows could not move the pointer (possibly blocked by UIPI/secure desktop).");
  }
}

export function alignPointer(target, mode = "standard") {
  const atTarget = (p) => Math.abs(p.x - target.x) <= 1 && Math.abs(p.y - target.y) <= 1;
  let cur = getCursorPosition();
  if (atTarget(cur)) return;
  movePointer(target);
  cur = getCursorPosition();
  if (atTarget(cur)) return;
  if (!movedDuringAction(target, cur, mode)) {
    movePointer(target);
    if (atTarget(getCursorPosition())) return;
  }
  throw new Error("Paused · The pointer moved off target (user took control or UIPI blocked).");
}

export function clickAtCurrent(button = "left", count = 1) {
  const downFlag = button === "right" ? 0x0008 : 0x0002;
  const upFlag = downFlag * 2;
  for (let i = 0; i < count; i++) {
    mouse_event(downFlag, 0, 0, 0, 0);
    mouse_event(upFlag, 0, 0, 0, 0);
  }
}

export function scrollWheel(dy) {
  // Positive dy scrolls down in OpenSky convention -> Windows WHEEL_DELTA negative = down
  mouse_event(0x0800, 0, 0, (-dy) >>> 0, 0);
}

function sendKeyEvent(code, down, unicode = false) {
  // x64 Windows INPUT struct is 40 bytes (type=1 at offset 0, wVk at 8, wScan at 10, dwFlags at 12)
  const buf = Buffer.alloc(40);
  buf.writeUInt32LE(1, 0);
  buf.writeUInt16LE(code, unicode ? 10 : 8);
  const flags = (unicode ? 0x0004 : EXTENDED_VKS.has(code) ? 0x0001 : 0) | (down ? 0 : 0x0002);
  buf.writeUInt32LE(flags, 12);
  if (!SendInput(1, buf, 40)) {
    throw new Error("Windows blocked keyboard input to this window (UIPI elevated target).");
  }
}

export function pressShortcut(value) {
  const chord = normalizeShortcut(value).split("+");
  if (
    chord.length > 5 ||
    chord.some((k, i) => !Object.hasOwn(VK, k) || (i < chord.length - 1 && !MODIFIER_KEYS.has(k)))
  ) {
    throw new Error(`Unsupported shortcut: ${value}`);
  }

  const held = [];
  try {
    for (const k of chord) {
      sendKeyEvent(VK[k], true, false);
      held.unshift(k);
    }
  } finally {
    for (const k of held) {
      try {
        sendKeyEvent(VK[k], false, false);
      } catch {}
    }
  }
}

export async function typePacedUnicode(text, checkTakeover) {
  const targetHwnd = getForegroundHwndHex();
  for (const ch of text) {
    await checkTakeover();
    if (!targetHwnd || targetHwnd === "0x0" || getForegroundHwndHex() !== targetHwnd) {
      throw new Error("Paused · The foreground window changed while typing.");
    }
    for (let i = 0; i < ch.length; i++) {
      sendKeyEvent(ch.charCodeAt(i), true, true);
      sendKeyEvent(ch.charCodeAt(i), false, true);
    }
    await delay(15);
  }
}

function readUnicodeClipboard() {
  if (!OpenClipboard(0)) return null;
  try {
    if (!IsClipboardFormatAvailable(CF_UNICODETEXT)) return null;
    const hMem = GetClipboardData(CF_UNICODETEXT);
    if (!hMem) return null;
    const ptr = GlobalLock(hMem);
    if (!ptr) return null;
    try {
      const size = Number(GlobalSize(hMem));
      if (!size || size < 2) return "";
      const raw = koffi.decode(ptr, koffi.array("uint8_t", Math.min(size, 2 * 1024 * 1024)));
      const buf = Buffer.from(raw);
      const text = buf.toString("utf16le");
      const nul = text.indexOf("\0");
      return nul >= 0 ? text.slice(0, nul) : text;
    } finally {
      GlobalUnlock(hMem);
    }
  } finally {
    CloseClipboard();
  }
}

function writeUnicodeClipboard(text) {
  const bytes = Buffer.from(String(text) + "\0", "utf16le");
  const hMem = GlobalAlloc(GMEM_MOVEABLE, bytes.length);
  if (!hMem) throw new Error("GlobalAlloc failed for clipboard.");
  const ptr = GlobalLock(hMem);
  if (!ptr) {
    GlobalFree(hMem);
    throw new Error("GlobalLock failed for clipboard.");
  }
  try {
    koffi.encode(ptr, koffi.array("uint8_t", bytes.length), Array.from(bytes));
  } finally {
    GlobalUnlock(hMem);
  }

  let opened = false;
  for (let attempt = 0; attempt < 5; attempt++) {
    if (OpenClipboard(0)) {
      opened = true;
      break;
    }
  }
  if (!opened) {
    GlobalFree(hMem);
    throw new Error("Could not open Windows clipboard.");
  }
  try {
    EmptyClipboard();
    if (!SetClipboardData(CF_UNICODETEXT, hMem)) {
      GlobalFree(hMem);
      throw new Error("SetClipboardData failed.");
    }
  } finally {
    CloseClipboard();
  }
}

export async function pasteTextSafely(text, checkTakeover) {
  await checkTakeover();
  const previous = readUnicodeClipboard();
  writeUnicodeClipboard(text);
  try {
    await delay(25);
    await checkTakeover();
    pressShortcut("ctrl+v");
    await delay(85);
  } finally {
    if (previous !== null) {
      try {
        writeUnicodeClipboard(previous);
      } catch {}
    }
  }
}
