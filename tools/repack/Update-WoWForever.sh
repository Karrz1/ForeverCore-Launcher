#!/usr/bin/env bash
# Update WoW Forever Bots to the latest release.
here="$(cd "$(dirname "$(readlink -f "$0" 2>/dev/null || printf %s "$0")")" && pwd -P)"
exec "$here/repack/run-ps.sh" Update-Window.ps1 "$@"
