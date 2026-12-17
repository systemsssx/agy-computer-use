import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { execSync } from "node:child_process";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const PROJECT_ROOT = path.resolve(__dirname, "..");
const PLUGIN_DEST = path.join(os.homedir(), ".gemini", "config", "plugins", "computer-use");
const FRESH_MODULES = process.argv.includes("--fresh-modules");

function copyRecursive(src, dst) {
  if (!fs.existsSync(src)) throw new Error(`Missing source path: ${src}`);
  const stat = fs.statSync(src);
  if (stat.isDirectory()) {
    fs.mkdirSync(dst, { recursive: true });
    for (const entry of fs.readdirSync(src)) {
      copyRecursive(path.join(src, entry), path.join(dst, entry));
    }
  } else {
    fs.mkdirSync(path.dirname(dst), { recursive: true });
    fs.copyFileSync(src, dst);
  }
}

function safeCleanDir(dir) {
  if (!fs.existsSync(dir)) return;
  try {
    fs.rmSync(dir, { recursive: true, force: true, maxRetries: 10, retryDelay: 150 });
  } catch (err) {
    // On Windows a recently-stopped process directory handle may linger briefly; overwrite contents in place
    console.warn(`[deploy] Note: could not remove ${dir} (${err.code}); overwriting files in place.`);
  }
}

console.log("[deploy] Building AgyDesktopSidecar...");
execSync("npm run build:sidecar", { cwd: PROJECT_ROOT, stdio: "inherit" });

console.log(`[deploy] Deploying plugin bundle to ${PLUGIN_DEST}...`);
fs.mkdirSync(PLUGIN_DEST, { recursive: true });

// Stop any running deployed AgyDesktopSidecar.exe so Windows releases the binary file lock
try {
  execSync("taskkill /F /IM AgyDesktopSidecar.exe", { stdio: "ignore" });
  Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 250);
} catch {}

for (const sub of ["server", "sidecar-bin", "hooks", "skills", "agents", "rules", "assets"]) {
  safeCleanDir(path.join(PLUGIN_DEST, sub));
}

copyRecursive(path.join(PROJECT_ROOT, "plugin"), PLUGIN_DEST);
copyRecursive(path.join(PROJECT_ROOT, "server"), path.join(PLUGIN_DEST, "server"));
copyRecursive(path.join(PROJECT_ROOT, "dist", "sidecar"), path.join(PLUGIN_DEST, "sidecar-bin"));

const rootPkg = JSON.parse(fs.readFileSync(path.join(PROJECT_ROOT, "package.json"), "utf8"));
fs.writeFileSync(
  path.join(PLUGIN_DEST, "package.json"),
  JSON.stringify(
    {
      name: "agy-computer-use-plugin",
      version: rootPkg.version,
      private: true,
      type: "module",
      dependencies: rootPkg.dependencies,
    },
    null,
    2
  ) + "\n",
  "utf8"
);

const destModules = path.join(PLUGIN_DEST, "node_modules");
if (!fs.existsSync(destModules) || FRESH_MODULES) {
  safeCleanDir(destModules);
  copyRecursive(path.join(PROJECT_ROOT, "node_modules"), destModules);
} else {
  console.log("[deploy] Keeping existing node_modules (pass --fresh-modules to recopy).");
}

console.log("[deploy] Done! Installed files:");
for (const f of fs.readdirSync(PLUGIN_DEST)) {
  console.log("  -", f);
}
