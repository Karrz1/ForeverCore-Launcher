#!/bin/bash
# Builds "WoW Forever Launcher.app" for Apple Silicon: publishes the launcher as one self-contained osx-arm64 program, wraps it in an
# application bundle with its icon, and signs it (sign-launcher.sh).
#
#   build-app.sh [-o <output folder>] [--no-sign]
#
# -o         where the .app goes (default: publish/mac in the repository)
# --no-sign  leave it unsigned (the .NET SDK's own ad-hoc signature stays; the debugger entitlement is then missing)
# VERSION    environment: the version written to Info.plist (default 0.1.0)
set -euo pipefail

here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../.." && pwd)
out="$repo/publish/mac"
sign=1

usage() { sed -n '2,9p' "$0" | sed 's/^# \{0,1\}//' >&2; exit 2; }
while [ $# -gt 0 ]; do
    case "$1" in
        -o) [ $# -ge 2 ] || usage; out=$2; shift 2 ;;
        --no-sign) sign=0; shift ;;
        -h|--help) usage ;;
        *) usage ;;
    esac
done
[ "$(uname -s)" = Darwin ] || { echo "build-app.sh runs on macOS only (sips and iconutil make the icon)." >&2; exit 1; }

version=${VERSION:-0.1.0}
app="$out/WoW Forever Launcher.app"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

parts="$repo/src/WowForeverLauncher.Core/Resources/mac-client"
if [ ! -f "$parts/forever-trust.dylib" ] || [ ! -f "$parts/hook-template.json" ]; then
    echo "The native Mac client can't be prepared by this build: files are missing (see $parts/README.md)." >&2
    [ "${ALLOW_NO_MAC_CLIENT:-0}" = 1 ] || { echo "Set ALLOW_NO_MAC_CLIENT=1 to build without them." >&2; exit 1; }
fi

dotnet publish "$repo/src/WowForeverLauncher.App" -c Release -r osx-arm64 --self-contained true \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "$work/publish"

rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp "$work/publish/WowForeverLauncher" "$app/Contents/MacOS/WowForeverLauncher"
chmod +x "$app/Contents/MacOS/WowForeverLauncher"

# the icon: an .icns made from the 256 px picture (the sizes above 256 px would only be enlargements of it)
png="$repo/src/WowForeverLauncher.App/Assets/forever-launcher.png"
iconset="$work/forever-launcher.iconset"
mkdir "$iconset"
for size in 16 32 64 128 256; do
    sips -z "$size" "$size" "$png" --out "$work/icon-$size.png" >/dev/null
done
cp "$work/icon-16.png"  "$iconset/icon_16x16.png"
cp "$work/icon-32.png"  "$iconset/icon_16x16@2x.png"
cp "$work/icon-32.png"  "$iconset/icon_32x32.png"
cp "$work/icon-64.png"  "$iconset/icon_32x32@2x.png"
cp "$work/icon-128.png" "$iconset/icon_128x128.png"
cp "$work/icon-256.png" "$iconset/icon_128x128@2x.png"
cp "$work/icon-256.png" "$iconset/icon_256x256.png"
iconutil -c icns "$iconset" -o "$app/Contents/Resources/forever-launcher.icns"

cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleDevelopmentRegion</key><string>en</string>
    <key>CFBundleExecutable</key><string>WowForeverLauncher</string>
    <key>CFBundleIconFile</key><string>forever-launcher</string>
    <key>CFBundleIdentifier</key><string>com.wowforever.launcher</string>
    <key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
    <key>CFBundleName</key><string>WoW Forever Launcher</string>
    <key>CFBundleDisplayName</key><string>WoW Forever Launcher</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>$version</string>
    <key>CFBundleVersion</key><string>$version</string>
    <key>LSApplicationCategoryType</key><string>public.app-category.games</string>
    <key>LSMinimumSystemVersion</key><string>13.0</string>
    <key>NSHighResolutionCapable</key><true/>
    <key>NSPrincipalClass</key><string>NSApplication</string>
</dict>
</plist>
PLIST
plutil -lint "$app/Contents/Info.plist" >/dev/null

if [ "$sign" = 1 ]; then
    "$here/sign-launcher.sh" "$app"
else
    echo "Built (not signed): $app"
fi
