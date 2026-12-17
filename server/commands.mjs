// Transplanted & adapted from saadkamal/opensky app/commands.js (MIT License)

export const ACTIONS = Object.freeze([
  "move",
  "click",
  "double_click",
  "right_click",
  "scroll",
  "press",
  "type",
  "paste",
  "wait",
]);

export const MAX_STEPS = 5;

export const FOLDERS = Object.freeze([
  "desktop",
  "downloads",
  "documents",
  "pictures",
  "videos",
]);

export const PROGRAMS = Object.freeze({
  notepad: "notepad.exe",
  calculator: "calc.exe",
  files: "explorer.exe",
  explorer: "explorer.exe",
  settings: "ms-settings:",
  calendar: "outlookcal:",
  mail: "mailto:",
  camera: "microsoft.windows.camera:",
  spotify: "spotify:",
  slack: "slack:",
  chrome: "chrome.exe",
  terminal: "wt.exe",
  paint: "mspaint.exe",
});

export const WINDOWS_PACKAGED_APPS = Object.freeze([
  "edge",
  "word",
  "excel",
  "vscode",
  "whatsapp",
  "teams",
  "wechat",
]);

export const APP_ALIASES = Object.freeze({
  "file explorer": "explorer",
  finder: "explorer",
  "system settings": "settings",
  "google chrome": "chrome",
  "microsoft edge": "edge",
  "microsoft word": "word",
  "microsoft excel": "excel",
  "microsoft teams": "teams",
  "visual studio code": "vscode",
  "vs code": "vscode",
  "windows terminal": "terminal",
  weixin: "wechat",
  "微信": "wechat",
  notes: "notepad",
  textedit: "notepad",
});

export const ALLOWED_URI_SCHEMES = Object.freeze([
  /^ms-settings:[a-z0-9\-_/]*$/i,
  /^vscode:\/\/[a-z0-9\-_./:%]+$/i,
  /^calculator:$/i,
  /^outlookcal:$/i,
  /^microsoft\.windows\.camera:$/i,
]);

const CHORD_PATTERN =
  "(?:(?:primary|ctrl|alt|shift|meta)\\s*\\+\\s*){0,4}(?:[a-z0-9,./=[\\]-]|f[1-9]|f1[0-2]|space|enter|tab|escape|backspace|delete|home|end|left|right|up|down|pageup|pagedown)";
export const CHORD_ONLY_REGEX = new RegExp("^" + CHORD_PATTERN + "$", "i");

export const SAFE_KEY_REGEX =
  /^(?:tab|shift\+tab|escape|left|right|up|down|home|end|pageup|pagedown|primary\+[lfta=\-1-9]|ctrl\+(?:shift\+)?tab|ctrl\+[fl]|ctrl\+c)$/i;

export const DESTRUCTIVE_KEY_REGEX =
  /^(?:alt\+f4|ctrl\+w|primary\+w|ctrl\+q|primary\+q|delete|shift\+delete|meta\+r|meta\+l|ctrl\+alt\+delete)$/i;

const ALIAS_KEYS = Object.freeze({
  control: "ctrl",
  ctl: "ctrl",
  cmd: "primary",
  command: "primary",
  win: "meta",
  windows: "meta",
  super: "meta",
  os: "meta",
  gui: "meta",
  option: "alt",
  opt: "alt",
  return: "enter",
  cr: "enter",
  esc: "escape",
  del: "delete",
  bs: "backspace",
  spacebar: "space",
  "space bar": "space",
  arrowup: "up",
  arrow_up: "up",
  "arrow up": "up",
  arrowdown: "down",
  arrow_down: "down",
  "arrow down": "down",
  arrowleft: "left",
  arrow_left: "left",
  "arrow left": "left",
  arrowright: "right",
  arrow_right: "right",
  "arrow right": "right",
  pgup: "pageup",
  page_up: "pageup",
  "page up": "pageup",
  prior: "pageup",
  pgdn: "pagedown",
  page_down: "pagedown",
  "page down": "pagedown",
  next: "pagedown",
  equal: "=",
  equals: "=",
  minus: "-",
  dash: "-",
  hyphen: "-",
  comma: ",",
  period: ".",
  dot: ".",
  slash: "/",
  forwardslash: "/",
  bracketleft: "[",
  leftbracket: "[",
  bracketright: "]",
  rightbracket: "]",
});

export function normalizeAppName(text) {
  const name = String(text ?? "")
    .trim()
    .toLowerCase()
    .replace(/\s+/g, " ")
    .replace(/\.exe$/i, "");
  return Object.hasOwn(APP_ALIASES, name) ? APP_ALIASES[name] : name;
}

export function isAllowedUri(target) {
  const trimmed = String(target ?? "").trim();
  return ALLOWED_URI_SCHEMES.some((re) => re.test(trimmed));
}

export function isSupportedLaunchTarget(target) {
  const trimmed = String(target ?? "").trim();
  if (!trimmed) return false;
  if (isAllowedUri(trimmed)) return true;
  const name = normalizeAppName(trimmed);
  return (
    FOLDERS.includes(name) ||
    Object.hasOwn(PROGRAMS, name) ||
    WINDOWS_PACKAGED_APPS.includes(name)
  );
}

export function normalizeShortcut(value) {
  return String(value ?? "")
    .toLowerCase()
    .replace(/\s+/g, " ")
    .trim()
    .replace(/\s*\+\s*/g, "+")
    .split("+")
    .map((part) => (Object.hasOwn(ALIAS_KEYS, part) ? ALIAS_KEYS[part] : part))
    .join("+");
}

export function validateSteps(steps) {
  if (!Array.isArray(steps) || steps.length === 0 || steps.length > MAX_STEPS) {
    throw new Error(`Expected 1–${MAX_STEPS} ordered actions per call.`);
  }

  return steps.map((raw) => {
    if (!raw || typeof raw !== "object" || !ACTIONS.includes(raw.action)) {
      throw new Error(`Unsupported action: ${raw?.action}`);
    }
    const step = { ...raw };
    const { action, x, y } = step;

    if (["type", "paste", "press"].includes(action)) {
      if (typeof step.text !== "string" || step.text.length === 0 || step.text.length > 5000) {
        throw new Error(`Invalid text for action '${action}'.`);
      }
    }

    if (action === "press") {
      step.text = normalizeShortcut(step.text);
      if (!CHORD_ONLY_REGEX.test(step.text)) {
        throw new Error(`Unsupported shortcut: '${step.text}'.`);
      }
    }

    if (action === "scroll") {
      if (!Number.isInteger(step.dy) || Math.abs(step.dy) > 3000 || step.dy === 0) {
        throw new Error("Invalid scroll amount (expected non-zero integer in [-3000, 3000]).");
      }
    }

    if (action === "wait") {
      const ms = step.ms ?? 400;
      if (!Number.isFinite(ms) || ms < 50 || ms > 5000) {
        throw new Error("Invalid wait duration (expected 50–5000 ms).");
      }
      step.ms = Math.round(ms);
    }

    if (action === "move" || x != null || y != null) {
      if (![x, y].every((n) => Number.isFinite(n) && n >= 0 && n <= 1000)) {
        throw new Error("Invalid position: x and y must be finite numbers in [0, 1000].");
      }
    }

    return step;
  });
}

export function classifyStepRisk(step) {
  if (step.action === "press") {
    const chord = normalizeShortcut(step.text);
    if (DESTRUCTIVE_KEY_REGEX.test(chord)) return "destructive";
    if (SAFE_KEY_REGEX.test(chord)) return "safe";
    return "sensitive";
  }
  if (["click", "double_click", "right_click", "type", "paste"].includes(step.action)) {
    return "sensitive";
  }
  return "safe"; // move, scroll, wait
}

export function isMutatingStep(step) {
  return (
    step.action.includes("click") ||
    ["type", "paste", "press", "scroll"].includes(step.action)
  );
}
