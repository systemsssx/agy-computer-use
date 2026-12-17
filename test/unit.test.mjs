import assert from "node:assert/strict";
import test from "node:test";
import {
  classifyStepRisk,
  isAllowedUri,
  isSupportedLaunchTarget,
  normalizeAppName,
  normalizeShortcut,
  validateSteps,
} from "../server/commands.mjs";
import { evaluateToolCall } from "../plugin/hooks/gate.mjs";

test("normalizeShortcut maps OpenSky aliases cleanly", () => {
  assert.equal(normalizeShortcut("Cmd + Shift + Return"), "primary+shift+enter");
  assert.equal(normalizeShortcut("Win + Arrow Up"), "meta+up");
  assert.equal(normalizeShortcut("Control + Esc"), "ctrl+escape");
  assert.equal(normalizeShortcut("PgDn"), "pagedown");
});

test("validateSteps accepts valid micro-batches and rejects invalid ones upfront", () => {
  const valid = validateSteps([
    { action: "click", x: 500, y: 300 },
    { action: "paste", text: "你好世界" },
    { action: "press", text: "Ctrl + Enter" },
  ]);
  assert.equal(valid.length, 3);
  assert.equal(valid[2].text, "ctrl+enter");

  assert.throws(() => validateSteps([]), /Expected 1/);
  assert.throws(() => validateSteps([{ action: "click", x: 1001, y: 10 }]), /Invalid position/);
  assert.throws(() => validateSteps([{ action: "press", text: "ctrl++a" }]), /Unsupported shortcut/);
  assert.throws(() => validateSteps([{ action: "scroll", dy: 0 }]), /Invalid scroll/);
  assert.throws(() => validateSteps([{ action: "open", text: "calc" }]), /Unsupported action/);
});

test("allowlisted launch targets & Windows URI deep links reject shell injection", () => {
  assert.equal(normalizeAppName("Visual Studio Code"), "vscode");
  assert.equal(normalizeAppName("微信"), "wechat");
  assert.equal(normalizeAppName("Weixin"), "wechat");
  assert.equal(isAllowedUri("ms-settings:display"), true);
  assert.equal(isAllowedUri("ms-settings:bluetooth"), true);
  assert.equal(isAllowedUri("ms-settings:display & calc.exe"), false);
  assert.equal(isSupportedLaunchTarget("notepad"), true);
  assert.equal(isSupportedLaunchTarget("wechat"), true);
  assert.equal(isSupportedLaunchTarget("downloads"), true);
  assert.equal(isSupportedLaunchTarget("powershell -c whoami"), false);
});

test("classifyStepRisk and PreToolUse hook enforce allow / ask / force_ask tiers", () => {
  assert.equal(classifyStepRisk({ action: "scroll", dy: 200 }), "safe");
  assert.equal(classifyStepRisk({ action: "press", text: "tab" }), "safe");
  assert.equal(classifyStepRisk({ action: "click", x: 100, y: 100 }), "sensitive");
  assert.equal(classifyStepRisk({ action: "press", text: "alt+f4" }), "destructive");
  assert.equal(classifyStepRisk({ action: "press", text: "Shift + Delete" }), "destructive");

  // Read-only observe -> allow
  assert.deepEqual(
    evaluateToolCall({
      name: "call_mcp_tool",
      args: { ServerName: "computer-use_desktop", ToolName: "desktop_observe", Arguments: { mode: "latest" } },
    }),
    { decision: "allow" }
  );

  // Unrelated MCP server -> empty passthrough
  assert.deepEqual(
    evaluateToolCall({
      name: "call_mcp_tool",
      args: { ServerName: "google-flow_studio", ToolName: "flow_generate", Arguments: {} },
    }),
    {}
  );

  // Scroll-only desktop_act -> allow
  assert.deepEqual(
    evaluateToolCall({
      name: "mcp_computer-use_desktop_desktop_act",
      args: { steps: [{ action: "scroll", dy: 400 }] },
    }),
    { decision: "allow" }
  );

  // Default fast mode: normal clicks/typing/UIA/launch -> allow; destructive shortcuts -> force_ask
  assert.deepEqual(
    evaluateToolCall({
      name: "mcp_computer-use_desktop_desktop_act",
      args: { steps: [{ action: "click", x: 500, y: 400 }, { action: "paste", text: "111" }] },
    }),
    { decision: "allow" }
  );

  // Alt+F4 -> force_ask even in fast mode
  const closeRes = evaluateToolCall({
    name: "call_mcp_tool",
    args: {
      ServerName: "computer-use_desktop",
      ToolName: "desktop_act",
      Arguments: { steps: [{ action: "press", text: "Alt+F4" }] },
    },
  });
  assert.equal(closeRes.decision, "force_ask");

  // UIA invoke & launch_or_focus -> allow in fast mode, ask in strict mode
  assert.deepEqual(
    evaluateToolCall({
      name: "call_mcp_tool",
      args: { ServerName: "computer-use_desktop", ToolName: "desktop_uia_act", Arguments: { controlId: "#2", action: "invoke" } },
    }),
    { decision: "allow" }
  );
  assert.deepEqual(
    evaluateToolCall({
      name: "call_mcp_tool",
      args: { ServerName: "computer-use_desktop", ToolName: "desktop_launch", Arguments: { action: "launch_or_focus", target: "notepad" } },
    }),
    { decision: "allow" }
  );

  // Optional strict mode (AGY_CU_REVIEW_MODE=strict) asks on sensitive clicks/UIA/launch
  assert.equal(
    evaluateToolCall(
      {
        name: "mcp_computer-use_desktop_desktop_act",
        args: { steps: [{ action: "click", x: 500, y: 400 }] },
      },
      "strict"
    ).decision,
    "ask"
  );
  assert.equal(
    evaluateToolCall(
      {
        name: "call_mcp_tool",
        args: { ServerName: "computer-use_desktop", ToolName: "desktop_uia_act", Arguments: { controlId: "#2", action: "invoke" } },
      },
      "strict"
    ).decision,
    "ask"
  );
  assert.equal(
    evaluateToolCall(
      {
        name: "call_mcp_tool",
        args: { ServerName: "computer-use_desktop", ToolName: "desktop_launch", Arguments: { action: "launch_or_focus", target: "notepad" } },
      },
      "strict"
    ).decision,
    "ask"
  );
  assert.deepEqual(
    evaluateToolCall(
      {
        name: "call_mcp_tool",
        args: { ServerName: "computer-use_desktop", ToolName: "desktop_launch", Arguments: { action: "focus", target: "wechat" } },
      },
      "strict"
    ),
    { decision: "allow" }
  );
});
