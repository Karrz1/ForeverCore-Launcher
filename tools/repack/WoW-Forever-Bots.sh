#!/usr/bin/env bash
# WoW Forever Bots - control panel. Optional: give a key to run it first (WoW-Forever-Bots.sh 1 = start the server).
here="$(cd "$(dirname "$(readlink -f "$0" 2>/dev/null || printf %s "$0")")" && pwd -P)"
exec "$here/repack/run-ps.sh" Menu.ps1 "$@"
