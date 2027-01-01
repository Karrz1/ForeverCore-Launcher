#!/usr/bin/env bash
# WoW Forever Bots - launcher (Play button, server list).
here="$(cd "$(dirname "$(readlink -f "$0" 2>/dev/null || printf %s "$0")")" && pwd -P)"
if [[ -d "$here/WoW Forever Launcher.app" ]]; then   # macOS
  exec open "$here/WoW Forever Launcher.app" --args "$@"
fi
if [[ -x "$here/WowForeverLauncher" ]]; then
  cd "$here" && setsid ./WowForeverLauncher "$@" >/dev/null 2>&1 </dev/null &
  exit 0
fi
exec "$here/repack/run-ps.sh" Play-WoWForever.ps1 "$@"
