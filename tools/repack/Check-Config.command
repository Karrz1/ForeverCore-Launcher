#!/bin/bash
# Double-click in Finder: opens Terminal and runs Check-Config.sh from this folder.
cd "$(dirname "$0")" || exit 1
exec /bin/bash ./Check-Config.sh "$@"
