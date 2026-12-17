import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import { execSync } from "node:child_process";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const PROJECT_ROOT = path.resolve(__dirname, "..");
const pkg = JSON.parse(fs.readFileSync(path.join(PROJECT_ROOT, "package.json"), "utf8"));
const VERSION = pkg.version;
const TAG = `v${VERSION}`;
const ZIP_NAME = `agy-computer-use-${TAG}-win-x64.zip`;
const DIST_DIR = path.join(PROJECT_ROOT, "dist");
const ZIP_PATH = path.join(DIST_DIR, ZIP_NAME);
const STAGE_ROOT = "C:\\z place\\tmp\\agy-cu-release-stage";
const STAGE_DIR = path.join(STAGE_ROOT, `agy-computer-use-${TAG}-win-x64`);

function copyRecursive(src, dst) {
  if (!fs.existsSync(src)) throw new Error(`Missing source: ${src}`);
  const st = fs.statSync(src);
  if (st.isDirectory()) {
    fs.mkdirSync(dst, { recursive: true });
    for (const entry of fs.readdirSync(src)) {
      copyRecursive(path.join(src, entry), path.join(dst, entry));
    }
  } else {
    fs.mkdirSync(path.dirname(dst), { recursive: true });
    fs.copyFileSync(src, dst);
  }
}

console.log("[package] Running offline unit tests...");
execSync("npm test", { cwd: PROJECT_ROOT, stdio: "inherit" });

console.log("[package] Building AgyDesktopSidecar...");
execSync("npm run build:sidecar", { cwd: PROJECT_ROOT, stdio: "inherit" });

if (fs.existsSync(STAGE_ROOT)) fs.rmSync(STAGE_ROOT, { recursive: true, force: true });
fs.mkdirSync(STAGE_DIR, { recursive: true });

copyRecursive(path.join(PROJECT_ROOT, "plugin"), STAGE_DIR);
copyRecursive(path.join(PROJECT_ROOT, "server"), path.join(STAGE_DIR, "server"));
copyRecursive(path.join(PROJECT_ROOT, "dist", "sidecar"), path.join(STAGE_DIR, "sidecar-bin"));
copyRecursive(path.join(PROJECT_ROOT, "node_modules"), path.join(STAGE_DIR, "node_modules"));
fs.copyFileSync(path.join(PROJECT_ROOT, "scripts", "install.ps1"), path.join(STAGE_DIR, "install.ps1"));
fs.copyFileSync(path.join(PROJECT_ROOT, "LICENSE"), path.join(STAGE_DIR, "LICENSE"));

fs.writeFileSync(
  path.join(STAGE_DIR, "package.json"),
  JSON.stringify(
    {
      name: "agy-computer-use-plugin",
      version: VERSION,
      private: true,
      type: "module",
      dependencies: pkg.dependencies,
    },
    null,
    2
  ) + "\n",
  "utf8"
);

fs.mkdirSync(DIST_DIR, { recursive: true });
if (fs.existsSync(ZIP_PATH)) fs.rmSync(ZIP_PATH, { force: true });

console.log(`[package] Creating ${ZIP_NAME}...`);
execSync(`tar.exe -a -c -f "${ZIP_PATH}" -C "${STAGE_DIR}" .`, { stdio: "inherit" });

const buf = fs.readFileSync(ZIP_PATH);
const sha256 = crypto.createHash("sha256").update(buf).digest("hex").toUpperCase();
const bytes = buf.length;
const mb = (bytes / (1024 * 1024)).toFixed(2);

fs.rmSync(STAGE_ROOT, { recursive: true, force: true });

console.log("\n=== RELEASE PACKAGE READY ===");
console.log(JSON.stringify({ file: ZIP_NAME, path: ZIP_PATH, bytes, mb: `${mb} MB`, sha256 }, null, 2));
