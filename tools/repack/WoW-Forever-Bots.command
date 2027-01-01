#!/bin/bash
# Double-click in Finder: opens Terminal and runs WoW-Forever-Bots.sh from this folder.
cd "$(dirname "$0")" || exit 1
exec /bin/bash ./WoW-Forever-Bots.sh "$@"
