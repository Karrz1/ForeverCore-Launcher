#!/bin/sh
# Installs the launcher's menu entry and icon for the current user, so the file manager, the application menu and the taskbar show the
# launcher's icon (an ELF program cannot carry an icon of its own). Run it from the folder that holds WowForeverLauncher.
set -e
here=$(cd "$(dirname "$0")" && pwd)
exe="$here/WowForeverLauncher"
[ -x "$exe" ] || { echo "WowForeverLauncher was not found next to this script ($here)." >&2; exit 1; }
data="${XDG_DATA_HOME:-$HOME/.local/share}"
mkdir -p "$data/icons/hicolor/256x256/apps" "$data/applications"
cp "$here/forever-launcher.png" "$data/icons/hicolor/256x256/apps/forever-launcher.png"
cat > "$data/applications/forever-launcher.desktop" <<DESKTOP
[Desktop Entry]
Type=Application
Name=WoW Forever Launcher
Comment=Launcher for the WoW Forever client and server
Exec="$exe"
Icon=forever-launcher
Terminal=false
Categories=Game;
StartupWMClass=WowForeverLauncher
DESKTOP
command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$data/applications" || true
command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q -t "$data/icons/hicolor" || true
echo "Installed: $data/applications/forever-launcher.desktop"
