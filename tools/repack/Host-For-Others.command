#!/bin/bash
# Double-click in Finder: opens Terminal and runs Host-For-Others.sh from this folder.
cd "$(dirname "$0")" || exit 1
exec /bin/bash ./Host-For-Others.sh "$@"
