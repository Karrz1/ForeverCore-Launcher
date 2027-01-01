#!/bin/bash
# Double-click in Finder: opens Terminal and runs Install.sh from this folder; the window stays until you press Enter.
cd "$(dirname "$0")" || exit 1
/bin/bash ./Install.sh "$@"; rc=$?
echo
read -r -p "Press Enter to close this window. " _
exit $rc
