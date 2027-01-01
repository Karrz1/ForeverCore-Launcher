#!/usr/bin/env bash
# Lets other people join your server (internet, home network or VPN), or turns that off again.
here="$(cd "$(dirname "$(readlink -f "$0" 2>/dev/null || printf %s "$0")")" && pwd -P)"
"$here/repack/run-ps.sh" HostForOthers.ps1 "$@"; rc=$?
[[ -t 0 ]] && read -r -p "Press Enter to close. " _
exit $rc
