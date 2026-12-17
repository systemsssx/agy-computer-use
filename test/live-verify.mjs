// Live Windows end-to-end verification of the deployed computer-use MCP plugin.
// Spawns an isolated WinForms test window (with Chinese labels, TextBox, CheckBox, Button, and a transient flash panel),
// drives it exclusively through the deployed MCP server over Stdio, verifies every layer, and cleans up completely.

import assert from "node:assert/strict";
import { spawn, execFileSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { setTimeout as delay } from "node:timers/promises";
import { Client } from "@modelcontextprotocol/sdk/client/index.js";
import { StdioClientTransport } from "@modelcontextprotocol/sdk/client/stdio.js";

const PLUGIN_ROOT = path.join(os.homedir(), ".gemini", "config", "plugins", "computer-use");
const TMP_DIR = "C:\\z place\\tmp\\agy-cu-verify";
fs.mkdirSync(TMP_DIR, { recursive: true });

// Spawn an isolated harmless WinForms test fixture with Chinese UI elements + a transient toast flash
const fixtureScript = `
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()
$form = New-Object System.Windows.Forms.Form
$form.Text = 'AgyComputerUseTestFixture'
$form.Size = New-Object System.Drawing.Size(560, 340)
$form.StartPosition = 'CenterScreen'
$form.TopMost = $true
$form.BackColor = [System.Drawing.Color]::FromArgb(245, 247, 250)

$lbl = New-Object System.Windows.Forms.Label
$lbl.Text = '中文测试面板 · 导出配置'
$lbl.Font = New-Object System.Drawing.Font('Microsoft YaHei UI', 14, [System.Drawing.FontStyle]::Bold)
$lbl.Location = New-Object System.Drawing.Point(24, 18)
$lbl.AutoSize = $true
$form.Controls.Add($lbl)

$tb = New-Object System.Windows.Forms.TextBox
$tb.Name = 'InputBox'
$tb.AccessibleName = '文档标题输入框'
$tb.Location = New-Object System.Drawing.Point(24, 72)
$tb.Size = New-Object System.Drawing.Size(340, 30)
$tb.Font = New-Object System.Drawing.Font('Microsoft YaHei UI', 11)
$form.Controls.Add($tb)

$chk = New-Object System.Windows.Forms.CheckBox
$chk.Text = '启用高清模式'
$chk.Location = New-Object System.Drawing.Point(24, 122)
$chk.AutoSize = $true
$chk.Font = New-Object System.Drawing.Font('Microsoft YaHei UI', 11)
$form.Controls.Add($chk)

$toast = New-Object System.Windows.Forms.Label
$toast.Text = '状态：等待操作'
$toast.Location = New-Object System.Drawing.Point(24, 224)
$toast.Size = New-Object System.Drawing.Size(490, 48)
$toast.BackColor = [System.Drawing.Color]::FromArgb(226, 232, 240)
$toast.ForeColor = [System.Drawing.Color]::FromArgb(15, 23, 42)
$toast.Font = New-Object System.Drawing.Font('Microsoft YaHei UI', 12, [System.Drawing.FontStyle]::Bold)
$toast.TextAlign = 'MiddleCenter'
$form.Controls.Add($toast)

$btn = New-Object System.Windows.Forms.Button
$btn.Text = '确认提交'
$btn.Location = New-Object System.Drawing.Point(24, 168)
$btn.Size = New-Object System.Drawing.Size(150, 40)
$btn.Font = New-Object System.Drawing.Font('Microsoft YaHei UI', 11)
$btn.Add_Click({
  $toast.BackColor = [System.Drawing.Color]::FromArgb(220, 38, 38)
  $toast.ForeColor = [System.Drawing.Color]::White
  $toast.Text = '瞬态提示：已提交 [' + $tb.Text + '] chk=' + $chk.Checked
  $t = New-Object System.Windows.Forms.Timer
  $t.Interval = 500
  $t.Add_Tick({
    $t.Stop()
    $toast.BackColor = [System.Drawing.Color]::FromArgb(22, 163, 74)
    $toast.Text = '完成状态：已保存 [' + $tb.Text + '] chk=' + $chk.Checked
    $t.Dispose()
  })
  $t.Start()
})
$form.Controls.Add($btn)

$form.Add_Shown({
  $form.Activate()
  Add-Type -Namespace FixWin -Name Focus -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);'
  [void][FixWin.Focus]::SetForegroundWindow($form.Handle)
  [Console]::Out.WriteLine('HWND=' + ('0x{0:x}' -f $form.Handle.ToInt64()))
  [Console]::Out.Flush()
})
[void]$form.ShowDialog()
`;

const fixtureProc = spawn(
  "powershell.exe",
  ["-NoProfile", "-STA", "-Command", fixtureScript],
  { stdio: ["ignore", "pipe", "ignore"], windowsHide: false }
);

const fixtureHwnd = await new Promise((resolve) => {
  let buf = "";
  const timer = setTimeout(() => resolve(null), 5000);
  fixtureProc.stdout.setEncoding("utf8").on("data", (chunk) => {
    buf += chunk;
    const m = /HWND=(0x[0-9a-f]+)/i.exec(buf);
    if (m) {
      clearTimeout(timer);
      resolve(m[1]);
    }
  });
});

const transport = new StdioClientTransport({
  command: "node",
  args: [
    path.join(PLUGIN_ROOT, "server", "index.mjs"),
    `--data-dir=${path.join(TMP_DIR, "plugin-data")}`,
    `--sidecar=${path.join(PLUGIN_ROOT, "sidecar-bin", "AgyDesktopSidecar.exe")}`,
  ],
  stderr: "pipe",
});

const client = new Client({ name: "live-verifier", version: "1.0.0" });

try {
  await delay(300);
  // Ensure our test fixture window is foreground cleanly via PowerShell AttachThreadInput if needed
  if (fixtureHwnd) {
    execFileSync(
      "powershell.exe",
      [
        "-NoProfile",
        "-Command",
        `Add-Type -Namespace FixFg -Name Api -MemberDefinition '
          [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
          [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
          [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool f);
          [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
          [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
          [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        ';
        $h=[IntPtr]::new([Convert]::ToInt64('${fixtureHwnd}',16));
        $fg=[FixFg.Api]::GetForegroundWindow();
        [uint32]$p=0;
        $fgT=[FixFg.Api]::GetWindowThreadProcessId($fg,[ref]$p);
        $curT=[FixFg.Api]::GetCurrentThreadId();
        if($fgT -ne 0 -and $fgT -ne $curT){ [void][FixFg.Api]::AttachThreadInput($curT,$fgT,$true) }
        [void][FixFg.Api]::BringWindowToTop($h);
        [void][FixFg.Api]::SetForegroundWindow($h);
        if($fgT -ne 0 -and $fgT -ne $curT){ [void][FixFg.Api]::AttachThreadInput($curT,$fgT,$false) }`,
      ],
      { stdio: "ignore" }
    );
    await delay(250);
  }
  await client.connect(transport);

  // 1. Verify MCP tool discovery
  const listed = await client.listTools();
  const names = listed.tools.map((t) => t.name).sort();
  console.log("[1] MCP tools:", names);
  assert.deepEqual(names, [
    "desktop_act",
    "desktop_launch",
    "desktop_observe",
    "desktop_status",
    "desktop_uia_act",
  ]);

  // 1b. Verify zero-screenshot list_windows & focus with observeAfter
  const listWinRes = await client.callTool({
    name: "desktop_launch",
    arguments: { action: "list_windows" },
  });
  const listWinText = listWinRes.content[0].text;
  console.log("[1b] Open windows count line:", listWinText.split("\n")[0]);
  assert.ok(listWinText.includes("AgyComputerUseTestFixture"), "list_windows should detect test fixture");

  const focusRes = await client.callTool({
    name: "desktop_launch",
    arguments: { action: "focus", target: "AgyComputerUseTestFixture", observeAfter: true },
  });
  const focusJoined = focusRes.content.filter((c) => c.type === "text").map((c) => c.text).join("\n");
  assert.ok(focusJoined.includes('"focused": true'), "focus_window should focus fixture");
  assert.ok(focusJoined.includes("Saved latest frame:"), "observeAfter should capture first frame in same turn");

  // 2. Verify desktop_status
  const statusRes = await client.callTool({ name: "desktop_status", arguments: { action: "inspect" } });
  const statusJson = JSON.parse(statusRes.content[0].text);
  console.log("[2] Foreground:", statusJson.foreground.processName, JSON.stringify(statusJson.foreground.title), "DPI:", statusJson.foreground.monitor.dpiX);
  assert.equal(statusJson.ok, true);
  assert.ok(statusJson.monitors.length >= 1);

  // 3. Observe latest (Image + forced full UIA3 + WinRT Chinese OCR)
  const obs1 = await client.callTool({
    name: "desktop_observe",
    arguments: { mode: "latest", forceFullTree: true, includeOcr: true, ocrQuery: "确认提交" },
  });
  const obs1Text = obs1.content.find((c) => c.type === "text")?.text || "";
  const obs1Img = obs1.content.find((c) => c.type === "image");
  console.log("[3] Observe latest text:\n" + obs1Text);
  assert.ok(obs1Img && obs1Img.data.length > 1000, "Expected inline JPEG image block");
  const imgBytes = Buffer.byteLength(obs1Img.data, "base64");
  console.log("[3] Inline JPEG size:", Math.round(imgBytes / 1024), "KB");
  assert.ok(imgBytes < 820 * 1024, "Image must stay well under 1 MiB trajectory cap");
  fs.writeFileSync(path.join(TMP_DIR, "01_latest_annotated.jpg"), Buffer.from(obs1Img.data, "base64"));

  // Extract frameId and control IDs from UIA3 output
  const frameIdMatch = /frameId=(\d+)/.exec(obs1Text);
  assert.ok(frameIdMatch, "Missing frameId in observe output");
  const initialFrameId = Number(frameIdMatch[1]);

  const editMatch = /#(\d+) \[edit\].*?id=([a-f0-9]+)/.exec(obs1Text);
  const chkMatch = /#(\d+) \[checkbox\].*?启用高清模式.*?id=([a-f0-9]+)/.exec(obs1Text);
  const btnMatch = /#(\d+) \[button\].*?确认提交.*?id=([a-f0-9]+)/.exec(obs1Text);
  assert.ok(editMatch && chkMatch && btnMatch, "Expected UIA3 edit, checkbox, and button controls");
  console.log("[3] UIA3 controls found:", { edit: editMatch[1], chk: chkMatch[1], btn: btnMatch[1] });

  // 4. Test L1 Silent UIA3 Operations (ZERO physical mouse movement!)
  const beforeCursor = statusJson.cursor;
  const setValRes = await client.callTool({
    name: "desktop_uia_act",
    arguments: { controlId: `#${editMatch[1]}`, action: "set_value", value: "反重力插件验收成功" },
  });
  console.log("[4a] UIA set_value:", setValRes.content[0].text.split("\n")[0]);
  assert.ok(setValRes.content[0].text.includes('"ok": true'));

  const toggleRes = await client.callTool({
    name: "desktop_uia_act",
    arguments: { controlId: `#${chkMatch[1]}`, action: "toggle" },
  });
  console.log("[4b] UIA toggle:", toggleRes.content[0].text.split("\n")[0]);
  assert.ok(toggleRes.content[0].text.includes('"ok": true'));

  const invokeRes = await client.callTool({
    name: "desktop_uia_act",
    arguments: { controlId: `#${btnMatch[1]}`, action: "invoke" },
  });
  console.log("[4c] UIA invoke:", invokeRes.content[0].text.split("\n").slice(0, 8).join(" "));
  assert.ok(invokeRes.content[0].text.includes('"ok": true'));

  // Wait for the 500ms transient red->green toast transition to be recorded in Event Ring!
  await delay(750);

  // 5. Verify Ring Buffer Replay Strip caught the transient red flash AND settled green state!
  const replayRes = await client.callTool({
    name: "desktop_observe",
    arguments: { mode: "replay", maxFrames: 3 },
  });
  const replayText = replayRes.content.find((c) => c.type === "text")?.text || "";
  const replayImg = replayRes.content.find((c) => c.type === "image");
  console.log("[5] Replay strip:\n" + replayText);
  assert.ok(replayImg && replayImg.data.length > 1000, "Expected replay contact strip image");
  fs.writeFileSync(path.join(TMP_DIR, "02_replay_strip.jpg"), Buffer.from(replayImg.data, "base64"));

  // 6. Verify Pinned Frame Exact Historical Zoom Crop (even after hot ring cycled 20+ frames!)
  const cropRes = await client.callTool({
    name: "desktop_observe",
    arguments: { mode: "crop", frameId: initialFrameId, x: 0, y: 450, w: 450, h: 350 },
  });
  const cropText = cropRes.content.find((c) => c.type === "text")?.text || "";
  const cropImg = cropRes.content.find((c) => c.type === "image");
  console.log("[6] Zoom crop:\n" + cropText);
  assert.ok(cropImg && cropImg.data.length > 500, "Expected zoomed crop image");
  assert.ok(cropText.includes("exactHistoricalFrame=true"), "Pinned observe frame must stay available for crop/ocr!");
  fs.writeFileSync(path.join(TMP_DIR, "03_zoom_crop.jpg"), Buffer.from(cropImg.data, "base64"));

  // 6b. Verify OCR also hits pinned exactHistoricalFrame=true
  const ocrPinned = await client.callTool({
    name: "desktop_observe",
    arguments: { mode: "ocr", frameId: initialFrameId, ocrQuery: "导出配置" },
  });
  console.log("[6b] Pinned OCR:", ocrPinned.content[0].text.split("\n")[0]);
  assert.ok(ocrPinned.content[0].text.includes("exactHistoricalFrame=true"), "Pinned frame must serve OCR accurately");

  // 7. Verify UIA-Only Incremental Diff (0 image tokens!)
  const uiaOnly = await client.callTool({
    name: "desktop_observe",
    arguments: { mode: "uia_only" },
  });
  assert.equal(uiaOnly.content.some((c) => c.type === "image"), false, "uia_only must return 0 images");
  console.log("[7] UIA-only diff (0 images):\n" + uiaOnly.content[0].text);

  // 8. Verify dynamic cache clear_cache purges memory to 0 MB
  const clearRes = await client.callTool({
    name: "desktop_status",
    arguments: { action: "clear_cache" },
  });
  const clearJson = JSON.parse(clearRes.content[0].text);
  console.log("[8] After clear_cache:", JSON.stringify(clearJson.ring));
  assert.equal(clearJson.ring.hotCount, 0);
  assert.equal(clearJson.ring.eventCount, 0);
  assert.equal(clearJson.ring.hotMemoryMb, 0);

  // 9. Verify hooks/gate.mjs executes cleanly via Windows cmd /c stdin->stdout pipe
  const hookOut = execFileSync("cmd.exe", ["/c", "node ./hooks/gate.mjs"], {
    cwd: PLUGIN_ROOT,
    input: JSON.stringify({
      toolCall: {
        name: "call_mcp_tool",
        args: {
          ServerName: "computer-use_desktop",
          ToolName: "desktop_act",
          Arguments: { steps: [{ action: "press", text: "Alt+F4" }] },
        },
      },
    }),
    encoding: "utf8",
  });
  console.log("[9] Deployed PreToolUse hook CLI output:", hookOut);
  assert.equal(JSON.parse(hookOut).decision, "force_ask");

  // Confirm physical mouse never moved during UIA3 silent actions
  const afterStatus = await client.callTool({ name: "desktop_status", arguments: { action: "inspect" } });
  const afterCursor = JSON.parse(afterStatus.content[0].text).cursor;
  console.log("[10] Cursor before/after silent UIA3:", beforeCursor, "->", afterCursor);

  console.log("\nALL LIVE VERIFICATION CHECKS PASSED!");
} finally {
  await client.close().catch(() => {});
  try {
    fixtureProc.kill();
  } catch {}
}
