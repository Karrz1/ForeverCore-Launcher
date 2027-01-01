#!/bin/bash
# Signs the launcher so macOS runs it with the entitlements it needs (see forever-launcher.entitlements): the debugger entitlement for
# task_for_pid on the Wine game, and the ones .NET needs under the hardened runtime.
#
#   sign-launcher.sh [<path to WowForeverLauncher or to the .app>]
#
# Without a path it signs publish/mac/WoW Forever Launcher.app. The signature is ad hoc (no Apple account needed) unless SIGN_IDENTITY names
# a certificate, for example SIGN_IDENTITY="Developer ID Application: Your Name (TEAMID)". Signing again replaces an earlier signature, so
# run it after anything changed the file (a self-update, a copy that dropped the signature).
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../.." && pwd)
target=${1:-"$repo/publish/mac/WoW Forever Launcher.app"}
identity=${SIGN_IDENTITY:--}
entitlements="$here/forever-launcher.entitlements"

[ "$(uname -s)" = Darwin ] || { echo "sign-launcher.sh runs on macOS only." >&2; exit 1; }
[ -e "$target" ] || { echo "Not found: $target" >&2; exit 1; }

# A downloaded file carries the quarantine flag, which makes Gatekeeper refuse a program that is only ad-hoc signed.
xattr -dr com.apple.quarantine "$target" 2>/dev/null || true

options=(--force --options runtime --entitlements "$entitlements" --sign "$identity")
# a certificate signature wants a secure timestamp (notarization requires it); an ad-hoc one has no authority to give it
[ "$identity" = - ] || options+=(--timestamp)

codesign "${options[@]}" "$target"
codesign --verify --strict --verbose=1 "$target"
echo "Signed ($([ "$identity" = - ] && echo ad hoc || echo "$identity")): $target"
