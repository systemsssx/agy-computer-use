# One-click Windows installer for AGY Computer Use (Antigravity Plugin)
param(
    [string]$TargetDir = (Join-Path $env:USERPROFILE ".gemini\config\plugins\computer-use")
)

$ErrorActionPreference = "Stop"
$SourceDir = Split-Path -Parent $MyInvocation.MyCommand.Path

Write-Host "[AGY Computer Use] Installing to $TargetDir ..."
try {
    taskkill /F /IM AgyDesktopSidecar.exe 2>$null | Out-Null
    Start-Sleep -Milliseconds 250
} catch {}

New-Item -ItemType Directory -Force -Path $TargetDir | Out-Null

$Items = @(
    "plugin.json",
    "mcp_config.json",
    "hooks.json",
    "package.json",
    "LICENSE",
    "assets",
    "agents",
    "hooks",
    "rules",
    "server",
    "sidecar-bin",
    "skills",
    "node_modules"
)

foreach ($item in $Items) {
    $src = Join-Path $SourceDir $item
    $dst = Join-Path $TargetDir $item
    if (Test-Path $src) {
        if (Test-Path $dst) {
            Remove-Item -Recurse -Force $dst -ErrorAction SilentlyContinue
        }
        Copy-Item -Recurse -Force $src $dst
    }
}

Write-Host "[AGY Computer Use] Installed successfully!"
Write-Host "Restart Antigravity or refresh Plugins / MCP Servers to start using computer-use."
