#!/bin/sh
# Installs Zetl and Kastn for the current user from an unpacked linux-x64
# bundle, or removes them. The separate system-helper installer needs root;
# this desktop installer never grants device access to the logged-in user.
#
#   ./install.sh               install (or update) from this bundle
#   ./install.sh --autostart   also start Zetl when you log in
#   ./install.sh --uninstall   remove the installed files (your notes stay)
set -eu
[ "$(id -u)" != 0 ] || { echo "Run the desktop installer as yourself; use sudo only for key-helper/install-key-helper.sh." >&2; exit 1; }

bundle=$(cd "$(dirname "$0")" && pwd)
data_home=${XDG_DATA_HOME:-$HOME/.local/share}
config_home=${XDG_CONFIG_HOME:-$HOME/.config}
app_dir=$data_home/zetl
bin_dir=$HOME/.local/bin
applications=$data_home/applications
icons=$data_home/icons/hicolor
autostart=$config_home/autostart

autostart_wanted=0
action=install
for arg in "$@"; do
    case $arg in
        --autostart) autostart_wanted=1 ;;
        --uninstall) action=uninstall ;;
        -h|--help) sed -n '2,9p' "$0"; exit 0 ;;
        *) echo "Unknown option: $arg" >&2; exit 2 ;;
    esac
done

refresh_desktop() {
    command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$applications" >/dev/null 2>&1 || true
    command -v gtk-update-icon-cache >/dev/null 2>&1 && gtk-update-icon-cache -q "$icons" >/dev/null 2>&1 || true
}

if [ "$action" = uninstall ]; then
    rm -f "$bin_dir/zetl" "$bin_dir/kastn" \
        "$applications/zetl.desktop" "$applications/kastn.desktop" \
        "$autostart/zetl.desktop" \
        "$icons/scalable/apps/zetl.svg" "$icons/256x256/apps/kastn.png"
    rm -rf "$app_dir"
    # Self-contained single-file apps unpack their native libraries here.
    rm -rf "$HOME/.net/Zetl" "$HOME/.net/Kastn"
    refresh_desktop
    echo "Removed Zetl and Kastn. Your notes and settings in $config_home/Zetl are untouched."
    echo "To undo the keyboard permission setup as well, see docs/linux-setup.md."
    exit 0
fi

for required in Zetl Kastn hotkeys.json LICENSE zetl.desktop kastn.desktop zetl.svg kastn.png key-helper/install-key-helper.sh key-helper/SHA256SUMS; do
    if [ ! -f "$bundle/$required" ]; then
        echo "This bundle is incomplete: $required is missing." >&2
        exit 1
    fi
done

# Stage beside the install, then swap, so a failed copy never leaves half an app.
mkdir -p "$data_home"
staging=$(mktemp -d "$data_home/.zetl-install.XXXXXX")
trap 'rm -rf "$staging"' EXIT
cp "$bundle/Zetl" "$bundle/Kastn" "$bundle/hotkeys.json" "$bundle/LICENSE" "$staging/"
cp -R "$bundle/key-helper" "$staging/key-helper"
# Keep the installer beside the apps so --uninstall needs no bundle.
cp "$0" "$staging/install.sh"
chmod 755 "$staging/Zetl" "$staging/Kastn" "$staging/install.sh"
rm -rf "$app_dir.previous"
[ -d "$app_dir" ] && mv "$app_dir" "$app_dir.previous"
mv "$staging" "$app_dir"
rm -rf "$app_dir.previous"
trap - EXIT

mkdir -p "$bin_dir" "$applications" "$icons/scalable/apps" "$icons/256x256/apps"
ln -sf "$app_dir/Zetl" "$bin_dir/zetl"
ln -sf "$app_dir/Kastn" "$bin_dir/kastn"
sed "s#@BINDIR@#$app_dir#g" "$bundle/zetl.desktop" > "$applications/zetl.desktop"
sed "s#@BINDIR@#$app_dir#g" "$bundle/kastn.desktop" > "$applications/kastn.desktop"
cp "$bundle/zetl.svg" "$icons/scalable/apps/zetl.svg"
cp "$bundle/kastn.png" "$icons/256x256/apps/kastn.png"
if [ "$autostart_wanted" = 1 ]; then
    mkdir -p "$autostart"
    cp "$applications/zetl.desktop" "$autostart/zetl.desktop"
fi
refresh_desktop

echo "Installed $("$app_dir/Zetl" --version) to $app_dir."
[ "$autostart_wanted" = 1 ] && echo "Zetl will start when you log in."

if bash "$app_dir/key-helper/install-key-helper.sh" --status >/dev/null 2>&1; then
    echo "System key helper is installed and active. Start Zetl as your normal user."
else
    echo "Install the matching system key helper once (also rerun this when updating):"
    echo "  sudo bash \"$app_dir/key-helper/install-key-helper.sh\""
    echo "The Linux setup guide covers testing and removing legacy input-group access."
fi
