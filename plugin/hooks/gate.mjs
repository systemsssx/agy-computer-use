// Antigravity PreToolUse safety gate for the computer-use plugin.
// Self-contained (zero non-builtin imports) for fast hook startup (~25ms).
// Reads camelCase hook payload on stdin and emits strict protojson on stdout.

import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const SAFE_KEY_REGEX =
  /^(?:tab|shift\+tab|escape|left|right|up|down|home|end|pageup|pagedown|primary\+[lfta=\-1-9]|ctrl\+(?:shift\+)?tab|ctrl\+[fl]|ctrl\+c)$/i;

const DESTRUCTIVE_KEY_REGEX =
  /^(?:alt\+f4|ctrl\+w|primary\+w|ctrl\+q|primary\+q|delete|shift\+delete|meta\+r|meta\+l|ctrl\+alt\+delete)$/i;

const ALIAS_KEYS = {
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
};

function normalizeShortcut(value) {
  return String(value ?? "")
    .toLowerCase()
    .replace(/\s+/g, " ")
    .trim()
    .replace(/\s*\+\s*/g, "+")
    .split("+")
    .map((part) => (Object.hasOwn(ALIAS_KEYS, part) ? ALIAS_KEYS[part] : part))
    .join("+");
}

function classifyStepRisk(step) {
  if (step.action === "press") {
    const chord = normalizeShortcut(step.text);
    if (DESTRUCTIVE_KEY_REGEX.test(chord)) return "destructive";
    if (SAFE_KEY_REGEX.test(chord)) return "safe";
    return "sensitive";
  }
  if (["click", "double_click", "right_click", "type", "paste"].includes(step.action)) {
    return "sensitive";
  }
  return "safe";
}

function readStdin() {
  return new Promise((resolve) => {
    let data = "";
    process.stdin.setEncoding("utf8");
    process.stdin.on("data", (chunk) => (data += chunk));
    process.stdin.on("end", () => resolve(data));
    process.stdin.on("error", () => resolve(""));
  });
}

function readTargetLockHint() {
  const dataDir = process.env.PLUGIN_DATA;
  if (!dataDir) return "";
  try {
    const raw = fs.readFileSync(path.join(dataDir, "target_lock.json"), "utf8");
    const lock = JSON.parse(raw);
    if (lock?.processName || lock?.title) {
      return ` [目标窗口: ${lock.processName || ""}${lock.title ? ` "${lock.title}"` : ""}]`;
    }
  } catch {}
  return "";
}

export function evaluateToolCall(toolCall, reviewMode = process.env.AGY_CU_REVIEW_MODE || "fast") {
  const mode = String(reviewMode || "fast").toLowerCase();
  const strict = mode === "strict";
  const rawName = String(toolCall?.name || "");
  const rawArgs = toolCall?.args || {};

  let toolName = "";
  let toolArgs = {};

  if (rawName === "call_mcp_tool") {
    const serverName = String(rawArgs.ServerName || "");
    if (!serverName.startsWith("computer-use")) {
      return {};
    }
    toolName = String(rawArgs.ToolName || "");
    toolArgs = rawArgs.Arguments || {};
  } else if (rawName.startsWith("mcp_computer-use_")) {
    const m = /desktop_(?:launch|observe|uia_act|act|status)$/.exec(rawName);
    if (!m) return {};
    toolName = m[0];
    toolArgs = rawArgs;
  } else {
    return {};
  }

  if (toolName === "desktop_observe" || toolName === "desktop_status") {
    return { decision: "allow" };
  }

  const targetHint = readTargetLockHint();

  if (toolName === "desktop_launch") {
    const act = String(toolArgs.action || "launch_or_focus").toLowerCase();
    if (!strict || act === "list_windows" || act === "focus") {
      return { decision: "allow" };
    }
    return {
      decision: "ask",
      reason: `即将拉起或启动桌面目标: ${String(toolArgs.target || "")}`,
    };
  }

  if (toolName === "desktop_uia_act") {
    const act = String(toolArgs.action || "invoke").toLowerCase();
    if (!strict || act === "scroll_into_view" || act === "focus") {
      return { decision: "allow" };
    }
    const valPreview =
      toolArgs.value != null
        ? ` 写入内容="${String(toolArgs.value).slice(0, 40)}${String(toolArgs.value).length > 40 ? "..." : ""}"`
        : "";
    return {
      decision: "ask",
      reason: `即将静默执行 UIA 控件操作: ${act} on ${String(toolArgs.controlId || "")}${valPreview}${targetHint}`,
    };
  }

  if (toolName === "desktop_act") {
    const steps = Array.isArray(toolArgs.steps) ? toolArgs.steps : [];
    let highest = "safe";
    const summary = [];

    for (const s of steps) {
      if (!s || typeof s !== "object") continue;
      const risk = classifyStepRisk(s);
      if (risk === "destructive") highest = "destructive";
      else if (risk === "sensitive" && highest === "safe") highest = "sensitive";

      if (s.action === "press") summary.push(`press(${normalizeShortcut(s.text)})`);
      else if (s.action === "type" || s.action === "paste")
        summary.push(`${s.action}(${String(s.text || "").length} chars)`);
      else if (s.x != null && s.y != null) summary.push(`${s.action}(${Math.round(s.x)},${Math.round(s.y)})`);
      else summary.push(String(s.action));
    }

    if (highest === "destructive") {
      return {
        decision: "force_ask",
        reason: `高危破坏性快捷键需强制确认: ${summary.join(" -> ")}${targetHint}`,
      };
    }
    if (strict && highest === "sensitive") {
      return {
        decision: "ask",
        reason: `即将执行桌面键鼠操作: ${summary.join(" -> ")}${targetHint}`,
      };
    }
    return { decision: "allow" };
  }

  return {};
}

const isMain =
  process.argv[1] && path.resolve(process.argv[1]) === path.resolve(fileURLToPath(import.meta.url));

if (isMain) {
  const input = await readStdin();
  try {
    const payload = input.trim() ? JSON.parse(input) : {};
    const decision = evaluateToolCall(payload.toolCall);
    process.stdout.write(JSON.stringify(decision));
  } catch {
    process.stdout.write("{}");
  }
}
