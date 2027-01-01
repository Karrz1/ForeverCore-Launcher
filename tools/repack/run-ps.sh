#!/usr/bin/env bash
# Runs a repack PowerShell script with PowerShell 7: the one in tools/pwsh of this package, else the one on the PATH.
#   repack/run-ps.sh Install.ps1 [script arguments...]      (the scripts are in this folder)
# Linux and macOS (bash 3.2 of macOS too: no readlink -f, mapfile or ${var,,} here).
set -euo pipefail
REPACK="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd -P)"
ROOT="$(dirname "$REPACK")"
script="${1:?usage: run-ps.sh <script.ps1> [arguments]}"; shift
if [[ -x "$ROOT/tools/pwsh/pwsh" ]]; then PWSH="$ROOT/tools/pwsh/pwsh"
elif command -v pwsh >/dev/null 2>&1; then PWSH="$(command -v pwsh)"
else
    echo "PowerShell 7 (pwsh) was not found. It is part of the package in tools/pwsh; unpack the whole package again," >&2
    if [[ "$(uname -s)" == Darwin ]]; then
        echo "or install it: brew install powershell/tap/powershell   (https://learn.microsoft.com/powershell/scripting/install/installing-powershell-on-macos)" >&2
    else
        echo "or install it: https://learn.microsoft.com/powershell/scripting/install/installing-powershell-on-linux" >&2
    fi
    exit 1
fi
if [[ "$(uname -s)" == Darwin ]]; then
    # Gatekeeper does not start programs that came in a browser download: take that mark off the package once (Install does it too)
    if xattr -p com.apple.quarantine "$PWSH" >/dev/null 2>&1; then xattr -dr com.apple.quarantine "$ROOT" 2>/dev/null || true; fi
    # telemetry and update checks off (macOS has the ICU library the PowerShell build needs)
    export POWERSHELL_TELEMETRY_OPTOUT=1 POWERSHELL_UPDATECHECK=Off DOTNET_CLI_TELEMETRY_OPTOUT=1
else
    # the bundled PowerShell then needs no ICU library; telemetry and update checks off
    export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 POWERSHELL_TELEMETRY_OPTOUT=1 POWERSHELL_UPDATECHECK=Off DOTNET_CLI_TELEMETRY_OPTOUT=1
fi
exec "$PWSH" -NoProfile -File "$REPACK/$script" "$@"
