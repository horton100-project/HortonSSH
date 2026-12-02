#!/bin/sh
# Horton SSH for the current user: a menu entry with the icon (also in the dock / taskbar),
# and the command "hortonssh". Run it from the unpacked folder:  ./install.sh
# Remove:  ./install.sh --uninstall
set -e
dir="$(cd "$(dirname "$0")" && pwd)"
apps="$HOME/.local/share/applications"
icons="$HOME/.local/share/icons/hicolor/256x256/apps"
bin="$HOME/.local/bin"

if [ "$1" = "--uninstall" ]; then
  rm -f "$apps/hortonssh.desktop" "$icons/hortonssh.png" "$bin/hortonssh"
  update-desktop-database "$apps" 2>/dev/null || true
  echo "Horton SSH menu entry removed (the program folder and your data are left in place)."
  exit 0
fi

mkdir -p "$apps" "$icons" "$bin"
cp "$dir/hortonssh.png" "$icons/hortonssh.png"
chmod +x "$dir/HortonSSH"
ln -sf "$dir/HortonSSH" "$bin/hortonssh"
cat > "$apps/hortonssh.desktop" <<DESKTOP
[Desktop Entry]
Type=Application
Name=Horton SSH
Comment=SSH client with tabs and pinned commands
Exec="$dir/HortonSSH"
Icon=hortonssh
Terminal=false
Categories=Network;RemoteAccess;
StartupWMClass=HortonSSH
DESKTOP
update-desktop-database "$apps" 2>/dev/null || true
gtk-update-icon-cache -q "$HOME/.local/share/icons/hicolor" 2>/dev/null || true
echo "Horton SSH installed: find it in the applications menu (or run: hortonssh)."
echo "If you move this folder, run ./install.sh again."
