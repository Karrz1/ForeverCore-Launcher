#!/usr/bin/env bash
# WoW Forever Bots: removes it from this PC (menu entries, add-ons, certificates, hosts lines). It asks before it starts,
# and asks whether to delete this folder too (your characters are in it).
here="$(cd "$(dirname "$(readlink -f "$0" 2>/dev/null || printf %s "$0")")" && pwd -P)"
cd /tmp && exec "$here/repack/run-ps.sh" uninstall.ps1 "$@"
