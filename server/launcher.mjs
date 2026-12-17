// L0 direct allowlisted Windows launcher (zero shell interpolation).
// Adapted from saadkamal/opensky app/headless/open.js & app/windows-apps.js (MIT License)

import { spawn } from "node:child_process";
import { once } from "node:events";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import koffi from "koffi";
import { FOLDERS, PROGRAMS, WINDOWS_PACKAGED_APPS, isAllowedUri, normalizeAppName } from "./commands.mjs";

const FOLDER_NAMES = Object.freeze({
  desktop: "Desktop",
  downloads: "Downloads",
  documents: "Documents",
  pictures: "Pictures",
  videos: "Videos",
});

const OFFICE_REL = (exe) => [
  `Microsoft Office\\root\\Office16\\${exe}`,
  `Microsoft Office\\Office16\\${exe}`,
];

const PACKAGED_APPS = Object.freeze({
  edge: {
    label: "Microsoft Edge",
    paths: ["Microsoft\\Edge\\Application\\msedge.exe"],
  },
  word: { label: "Word", paths: OFFICE_REL("WINWORD.EXE") },
  excel: { label: "Excel", paths: OFFICE_REL("EXCEL.EXE") },
  vscode: {
    label: "VS Code",
    paths: ["Microsoft VS Code\\Code.exe"],
    user: "Programs\\Microsoft VS Code\\Code.exe",
  },
  whatsapp: {
    label: "WhatsApp",
    id: "5319275A.WhatsAppDesktop_cv1g1gvanyjgm!App",
  },
  teams: { label: "Teams", id: "MSTeams_8wekyb3d8bbwe!MSTeams" },
  wechat: {
    label: "WeChat",
    paths: [
      "Tencent\\Weixin\\Weixin.exe",
      "Tencent\\WeChat\\WeChat.exe",
    ],
    extraRoots: ["D:\\Program Files", "D:\\Program Files (x86)", "E:\\Program Files"],
  },
});

function isVerifiedFile(file) {
  try {
    return (
      fs.statSync(file).isFile() &&
      fs.realpathSync.native(file).toLowerCase() === file.toLowerCase()
    );
  } catch {
    return false;
  }
}

let getPackagesFn;
function isUwpPackageRegistered(family) {
  getPackagesFn ??= koffi
    .load("kernel32.dll")
    .func("int GetPackagesByPackageFamily(const char16_t *, void *, void *, void *, void *)");
  const count = Buffer.alloc(4);
  const result = getPackagesFn(family, count, null, Buffer.alloc(4), null);
  return result === 122 && count.readUInt32LE() > 0;
}

async function detachSpawn(file, args = []) {
  const child = spawn(file, args, {
    detached: true,
    stdio: "ignore",
    shell: false,
  });
  await once(child, "spawn");
  child.unref();
}

async function openPackagedWindowsApp(name, env = process.env) {
  const app = PACKAGED_APPS[name];
  if (!app) throw new Error(`Unsupported Windows app: ${name}`);

  const candidates = [];
  const addCandidate = (root, rel) => {
    if (root && /^[a-z]:[\\/]/i.test(root) && !root.split(/[\\/]/).includes("..")) {
      candidates.push(path.win32.join(root, rel));
    }
  };

  const args = [];
  if (app.id) {
    if (isUwpPackageRegistered(app.id.split("!")[0])) {
      addCandidate(env.SystemRoot || "C:\\Windows", "explorer.exe");
    }
    args.push("shell:AppsFolder\\" + app.id);
  } else {
    for (const root of new Set([
      env.ProgramFiles,
      env.ProgramW6432,
      env["ProgramFiles(x86)"],
      ...(app.extraRoots || []),
    ])) {
      for (const rel of app.paths) addCandidate(root, rel);
    }
    if (app.user) addCandidate(env.LOCALAPPDATA, app.user);
  }

  const exe = candidates.find(isVerifiedFile);
  if (!exe) {
    throw new Error(`${app.label} was not found in a standard Windows installation.`);
  }
  await detachSpawn(exe, args);
}

export async function launchTarget(target) {
  const trimmed = String(target ?? "").trim();
  if (!trimmed) throw new Error("Launch target is required.");

  // 1. Direct Windows URI Deep Link (e.g. ms-settings:display, ms-settings:bluetooth, vscode://...)
  if (isAllowedUri(trimmed)) {
    await detachSpawn("explorer.exe", [trimmed]);
    return { launched: trimmed, kind: "uri" };
  }

  const name = normalizeAppName(trimmed);

  // 2. Allowlisted user folder
  if (FOLDERS.includes(name)) {
    const dir = path.join(os.homedir(), FOLDER_NAMES[name]);
    if (!fs.existsSync(dir)) {
      throw new Error(`Folder '${name}' does not exist at ${dir}.`);
    }
    await detachSpawn("explorer.exe", [dir]);
    return { launched: name, kind: "folder", path: dir };
  }

  // 3. Verified Windows packaged/Office/VSCode/Edge apps
  if (WINDOWS_PACKAGED_APPS.includes(name)) {
    await openPackagedWindowsApp(name);
    return { launched: name, kind: "packaged_app" };
  }

  // 4. Built-in allowlisted programs
  if (Object.hasOwn(PROGRAMS, name)) {
    const spec = PROGRAMS[name];
    if (spec.endsWith(".exe")) {
      await detachSpawn(spec, []);
    } else {
      await detachSpawn("explorer.exe", [spec]);
    }
    return { launched: name, kind: "program" };
  }

  throw new Error(
    `Unsupported launch target '${target}'. Allowed: folders (${FOLDERS.join(", ")}), apps (${[
      ...Object.keys(PROGRAMS),
      ...WINDOWS_PACKAGED_APPS,
    ].join(", ")}), or Windows URI deep links (ms-settings:*, vscode://*).`
  );
}
