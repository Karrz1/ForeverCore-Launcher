#!/usr/bin/env bash
# WoW Forever Bots: one-click install. Run it from a terminal (root rights are asked once, for the certificate and the hosts entry).
# On macOS double-click Install.command instead (it opens Terminal and runs this).
here="$(cd "$(dirname "$(readlink -f "$0" 2>/dev/null || printf %s "$0")")" && pwd -P)"
if [[ "$(uname -s)" == Darwin ]]; then
  # Gatekeeper does not start programs that came in a browser download until the quarantine mark is taken off the package
  xattr -dr com.apple.quarantine "$here" 2>/dev/null || true
fi
chmod +x "$here"/repack/*.sh "$here"/*.command "$here/WowForeverLauncher" "$here/WoW Forever Launcher.app/Contents/MacOS/"* "$here"/server/* "$here"/mysql/bin/* "$here/tools/pwsh/pwsh" 2>/dev/null
exec "$here/repack/run-ps.sh" install.ps1 "$@"
