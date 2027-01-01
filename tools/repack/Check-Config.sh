#!/usr/bin/env bash
# Checks the server settings files and shows the file and line number of anything the server would stop on.
here="$(cd "$(dirname "$(readlink -f "$0" 2>/dev/null || printf %s "$0")")" && pwd -P)"
exec "$here/repack/run-ps.sh" Check-Config.ps1 "$@"
