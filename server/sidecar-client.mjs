import { spawn } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import readline from "node:readline";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));

export function resolveSidecarPath(explicitPath) {
  const candidates = [
    explicitPath,
    process.env.AGY_COMPUTER_USE_SIDECAR,
    path.resolve(__dirname, "..", "sidecar-bin", "AgyDesktopSidecar.exe"),
    path.resolve(__dirname, "..", "dist", "sidecar", "AgyDesktopSidecar.exe"),
  ].filter(Boolean);

  for (const file of candidates) {
    if (fs.existsSync(file)) return file;
  }
  throw new Error(
    `AgyDesktopSidecar.exe not found. Checked: ${candidates.join(", ")}. Run "npm run build:sidecar" first.`
  );
}

export class SidecarClient {
  constructor(sidecarPath) {
    this.sidecarPath = resolveSidecarPath(sidecarPath);
    this.child = null;
    this.rl = null;
    this.nextId = 1;
    this.pending = new Map();
    this.closed = false;
  }

  ensureStarted() {
    if (this.closed) throw new Error("SidecarClient has been closed.");
    if (this.child && this.child.exitCode === null && !this.child.killed) {
      return this.child;
    }

    const child = spawn(this.sidecarPath, [], {
      shell: false,
      windowsHide: true,
      stdio: ["pipe", "pipe", "pipe"],
      cwd: path.dirname(this.sidecarPath),
    });

    this.child = child;
    this.rl = readline.createInterface({ input: child.stdout, crlfDelay: Infinity });

    this.rl.on("line", (line) => {
      if (!line.trim()) return;
      let msg;
      try {
        msg = JSON.parse(line);
      } catch (err) {
        console.error("[computer-use/sidecar] invalid JSON line:", err.message);
        return;
      }
      const req = this.pending.get(String(msg.id));
      if (!req) return;
      this.pending.delete(String(msg.id));
      clearTimeout(req.timer);
      if (msg.ok) req.resolve(msg.result);
      else req.reject(new Error(msg.error || "Sidecar request failed."));
    });

    child.stderr.setEncoding("utf8").on("data", (chunk) => {
      const text = chunk.trim();
      if (text) console.error(text);
    });

    const failAll = (reason) => {
      if (this.child === child) {
        this.child = null;
        this.rl?.close();
        this.rl = null;
      }
      for (const [id, req] of this.pending.entries()) {
        this.pending.delete(id);
        clearTimeout(req.timer);
        req.reject(new Error(reason));
      }
    };

    child.once("error", (err) => failAll(`Sidecar spawn error: ${err.message}`));
    child.once("exit", (code, sig) =>
      failAll(`Sidecar exited unexpectedly (code=${code}, signal=${sig}).`)
    );

    return child;
  }

  call(method, params = {}, timeoutMs = 15000) {
    const child = this.ensureStarted();
    const id = String(this.nextId++);
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        this.pending.delete(id);
        reject(new Error(`Sidecar timeout after ${timeoutMs}ms on method '${method}'.`));
      }, timeoutMs);

      this.pending.set(id, { resolve, reject, timer });
      try {
        child.stdin.write(JSON.stringify({ id, method, params }) + "\n");
      } catch (err) {
        clearTimeout(timer);
        this.pending.delete(id);
        reject(err);
      }
    });
  }

  async close() {
    this.closed = true;
    const child = this.child;
    this.child = null;
    this.rl?.close();
    this.rl = null;
    for (const [id, req] of this.pending.entries()) {
      this.pending.delete(id);
      clearTimeout(req.timer);
      req.reject(new Error("Sidecar closed."));
    }
    if (child && child.exitCode === null) {
      try {
        child.stdin.end();
      } catch {}
      await new Promise((resolve) => {
        const killTimer = setTimeout(() => {
          try {
            child.kill();
          } catch {}
          resolve();
        }, 600);
        child.once("exit", () => {
          clearTimeout(killTimer);
          resolve();
        });
      });
    }
  }
}
