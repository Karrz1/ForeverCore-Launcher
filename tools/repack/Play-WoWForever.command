#!/bin/bash
# Double-click in Finder: opens Terminal and runs Play-WoWForever.sh from this folder.
cd "$(dirname "$0")" || exit 1
exec /bin/bash ./Play-WoWForever.sh "$@"
