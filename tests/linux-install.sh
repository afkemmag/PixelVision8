#!/bin/sh
# Installs, updates and removes a packaged Linux ZIP in a temporary home folder.
#   sh tests/linux-install.sh <pixel-vision-8-linux.zip>
set -eu

zip=$1
scratch=$(mktemp -d)
trap 'rm -rf "$scratch"' EXIT
export HOME="$scratch/home dir"
unset XDG_DATA_HOME
mkdir -p "$HOME/Documents/PixelVision8/Workspace/Game"

fail() {
    echo "FAILED: $1" >&2
    exit 1
}

python3 -m zipfile -e "$zip" "$scratch/unpacked" # drops the executable bits, like some desktop tools

app=$HOME/.local/opt/pixel-vision-8
entry=$HOME/.local/share/applications/pixel-vision-8.desktop

sh "$scratch/unpacked/install.sh"
[ -x "$app/Pixel Vision 8" ] || fail "launcher is not executable"
[ -s "$app/Icon.png" ] || fail "icon is missing"
grep -Fqx "Exec=\"$app/Pixel Vision 8\"" "$entry" || fail "wrong Exec"
grep -Fqx "Icon=$app/Icon.png" "$entry" || fail "wrong Icon"
grep -Fqx "StartupWMClass=Pixel Vision 8" "$entry" || fail "wrong StartupWMClass"
if command -v desktop-file-validate >/dev/null; then desktop-file-validate "$entry"; fi

touch "$app/left-over"
sh "$scratch/unpacked/install.sh"
[ ! -e "$app/left-over" ] || fail "update kept an old file"
sh "$app/install.sh"
[ -f "$app/Pixel Vision 8.dll" ] || fail "installing from the installed copy broke it"

sh "$app/install.sh" --uninstall
[ ! -e "$app" ] && [ ! -e "$entry" ] || fail "uninstall left files behind"
[ -d "$HOME/Documents/PixelVision8/Workspace/Game" ] || fail "uninstall removed projects"

mkdir -p "$app"
touch "$app/something-else"
if sh "$scratch/unpacked/install.sh" 2>/dev/null; then fail "replaced a folder that isn't the app"; fi
if sh "$scratch/unpacked/install.sh" --uninstall 2>/dev/null; then fail "deleted a folder that isn't the app"; fi
[ -e "$app/something-else" ] || fail "touched a folder that isn't the app"

echo "Linux install, update and uninstall passed."
