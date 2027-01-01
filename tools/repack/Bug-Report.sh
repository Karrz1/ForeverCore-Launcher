#!/usr/bin/env bash
# Makes an archive of the logs on your Desktop to post in our Discord when something goes wrong. Names and IPs are masked.
here="$(cd "$(dirname "$(readlink -f "$0" 2>/dev/null || printf %s "$0")")" && pwd -P)"
exec "$here/repack/run-ps.sh" bug-bundle.ps1 "$@"
