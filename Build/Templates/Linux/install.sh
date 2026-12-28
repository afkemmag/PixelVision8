#!/bin/sh
# Installs %appname% for the current user and adds it to the applications menu. No root needed.
#   sh install.sh               install, or update an installed copy
#   sh install.sh --uninstall   remove it again; projects and settings are kept
set -eu

name='%appname%'
id='%appid%'
source=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd -P)
target=$HOME/.local/opt/$id
menu=${XDG_DATA_HOME:-$HOME/.local/share}/applications
entry=$menu/$id.desktop

fail() {
    echo "$1" >&2
    exit 1
}

refresh_menu() {
    if command -v update-desktop-database >/dev/null 2>&1; then
        update-desktop-database "$menu" >/dev/null 2>&1 || true
    fi
}

# Never replace or delete a folder that isn't a copy of this app.
if [ -e "$target" ] && [ ! -f "$target/$name.dll" ]; then
    fail "$target exists but is not $name. Move it away first."
fi

case ${1:-} in
    '') ;;
    --uninstall)
        rm -rf -- "$target"
        rm -f -- "$entry"
        refresh_menu
        echo "$name was removed. Your projects and settings were kept."
        exit 0
        ;;
    *) fail "Usage: sh install.sh [--uninstall]" ;;
esac

[ -f "$source/$name" ] && [ -f "$source/$name.dll" ] || fail "Run install.sh from the unpacked $name folder."

# These characters have a special meaning in a menu entry.
case $target in
    *[\"\`\$\\%]*) fail "Can't make a menu entry for the folder $target." ;;
esac

if [ "$source" != "$(cd -- "$target" 2>/dev/null && pwd -P)" ]; then
    # Copy first and swap after, so a failed copy leaves the installed version alone.
    rm -rf -- "$target.new"
    mkdir -p -- "$target.new"
    cp -R -- "$source/." "$target.new/"
    rm -rf -- "$target"
    mv -- "$target.new" "$target"
fi

# Some unzip tools drop the permission to run.
chmod +x -- "$target/$name"

# StartupWMClass is the name the window reports. Without it docks can't match the window to this entry.
mkdir -p -- "$menu"
cat > "$entry" <<EOF
[Desktop Entry]
Type=Application
Name=$name
Exec="$target/$name"
Icon=$target/Icon.png
Terminal=false
Categories=Game;
StartupWMClass=$name
EOF
refresh_menu

echo "$name was installed in $target."
echo "Open it from your applications menu. To remove it: sh \"$target/install.sh\" --uninstall"
