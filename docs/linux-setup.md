# Zetl on Linux

Zetl's Linux port is in testing. It has been used on KDE Plasma 6 (Wayland),
GNOME 50 (Ubuntu 26.04), and Cinnamon on X11 (Linux Mint 22.3) with a USB
keyboard; other desktops may work but have not been checked. With an NVIDIA
card, use NVIDIA's driver: the open-source `nouveau` driver froze Cinnamon.

## What it needs

- **A 64-bit Linux desktop.** The bundle is self-contained: no .NET install.
- **The matching system key helper, systemd, and logind.** The helper owns
  keyboard access and forwards ordinary typing locally. Zetl receives only
  its supported Ctrl/Shift gestures. The helper serves the active, unlocked
  local desktop on seat0.
- **A clipboard Zetl can watch.** On KDE Plasma 6 and wlroots compositors
  (Sway, labwc, Wayfire, and desktops built on them) Zetl uses the Wayland
  protocol clipboard managers use: `ext-data-control-v1`, or wlroots' older
  `zwlr-data-control`. Elsewhere it uses X11's clipboard: in an X11 session, and
  on GNOME through Xwayland, which GNOME keeps in step with its own clipboard.
  Zetl's diagnostics log says which one it connected through.

## One-time keyboard setup

Install the helper bundled with the app, then start Zetl as your regular desktop
user. The helper installer needs `systemd-sysusers`, `readelf` (binutils), udev
tools, `modprobe`, and `setfacl`/`getfacl` (the `acl` package).

On an enforcing SELinux system such as Fedora/Bazzite, configure the native
helper's persistent executable label once, before installing it:

```bash
sudo semanage fcontext -a -t bin_t /var/lib/zetl-key-helper/zetl-key-helper
```

Keep an existing custom helper policy/type if your administrator already supplied
one. The installer uses `restorecon` to apply configured labels to the final
helper and system assets after copying or rolling back files. This also covers
staging-directory labels retained by a rename. `semanage` and `restorecon` are
required on that setup; the `/var/lib` and `/etc` installation works with a
read-only `/usr`.

The installer runs as root and copies the helper to `/var/lib/zetl-key-helper`.
It installs the root-owned socket and service under `/etc/systemd/system`.
The service has dedicated keyboard and uinput permissions and runs under the
locked `zetl-key-helper` account.

The installer writes to `/var/lib` and `/etc`, so replacing `/usr` during an OS
update does not remove the helper. Older installations under `/usr/libexec` are
migrated on update, preserving the previous helper for rollback. Distributions
that restrict those persistent paths need to deploy the assets through their
system-image/package mechanism; do not make `/usr` writable or grant the desktop
account raw device access as a workaround. Non-systemd/non-logind and
additional-seat setups are not supported.

## Install

There are two ways to run Zetl. Both use the system helper above.

### AppImage

Download the Linux x86_64 AppImage from the
[latest release](https://github.com/vecst/zetl-kastn/releases/latest). From the
download folder, replace `<version>` with the version in your filename and run
these commands to make the AppImage executable, install its helper, and launch
Zetl.

```bash
appimage='./Zetl-v<version>-linux-x86_64.AppImage'
chmod +x "$appimage"
sudo "$appimage" --install-key-helper
"$appimage"
```

To open Kastn from the same terminal, run `"$appimage" --kastn`.

The AppImage needs FUSE, which most desktops have. Zetl and Kastn launch each
other through the AppImage file, so either can be closed independently.
To start Zetl when you log in, turn on **Start at login** in Zetl's Settings.
It adds an autostart entry for the AppImage file, and repairs that entry if
you move the AppImage and run it from its new place.

### Build from source

Follow the [Linux build guide](building.md#linux) to create an AppImage or an
unpacked `linux-x64` bundle. For an AppImage, use the steps above. For an
unpacked bundle, run these commands from the bundle directory to install the
matching helper and desktop apps.

```bash
sudo bash ./key-helper/install-key-helper.sh
./install.sh --autostart
```

It installs to `~/.local/share/zetl`, adds `zetl` and `kastn` to
`~/.local/bin`, menu entries, and icons, and with `--autostart` starts Zetl when
you log in. It reports whether the helper socket is active. Run it again to update;
quit Zetl first.

Your notes and settings live in `~/.config/Zetl` (`$XDG_CONFIG_HOME/Zetl`), with
the diagnostics log beside them.

## No tray icon?

Some desktops show no tray icons; stock GNOME is one, and so is Ubuntu's GNOME
without its tray extension. Open Zetl again from your app menu (or run it
again) and it shows its menu in a small window: Settings, the tour, Open Kastn,
Quit, and the rest.

## niri

niri tiles windows and places floating ones itself, and Zetl's windows reach
it through `xwayland-satellite`, which passes on no positions. Add these rules
to the end of `~/.config/niri/config.kdl` (niri reloads it on save) so Zetl's
popups float, the toast and hold indicator sit in corners without taking the
keyboard, and see-through popups show what is behind them:

```kdl
window-rule {
    match app-id="^Zetl$"
    open-floating true
    draw-border-with-background false
}
window-rule {
    match app-id="^Zetl$" title="^Zetl (hold indicator|Notification)$"
    open-focused false
}
window-rule {
    match app-id="^Zetl$" title="^Zetl hold indicator$"
    default-floating-position x=16 y=16 relative-to="top-right"
}
window-rule {
    match app-id="^Zetl$" title="^Zetl Notification$"
    default-floating-position x=16 y=16 relative-to="bottom-right"
}
window-rule {
    match app-id="^Zetl$" title="^(Save Zetl Note|Save Zetl Image|Zetl Board|Compose|Start a template)$"
    default-floating-position x=0 y=200 relative-to="top"
}
```

With `focus-follows-mouse` on, moving the mouse off a capture popup counts as
clicking away from it, which saves and closes it. Turn it off, or keep the
mouse still while a popup is open. Zetl's popup position setting has no effect
on niri; the rules above decide where popups go.

## Hyprland

Hyprland tiles resizable windows, so add a rule (in Hyprland 0.56's Lua config,
`~/.config/hypr/hyprland.lua`) that floats Zetl's popups. Zetl places them on
the monitor the mouse is on:

```lua
hl.window_rule({
    name    = "zetl-float",
    match   = { class = "^Zetl$" },
    float   = true,
    no_anim = true,
})
```

In the `input` section, turn off `follow_mouse` and
`float_switch_override_focus`; either moves the keyboard off a capture popup
as the mouse leaves it, which saves and closes the popup. Toasts go to the X11
primary monitor, which Hyprland leaves unset; `xrandr --output <name> --primary`
at startup picks one.

## COSMIC

COSMIC places Zetl's capture popups, the Board, and Compose
itself (near the middle of the screen) and ignores where Zetl asks for them;
the toast and hold indicator still go where they belong. Install the system
helper as described above.

## If something goes wrong

- **Your keyboard stops responding:** hold both Shift keys and press Escape.
  The helper releases every keyboard. Re-arm explicitly with **Reconnect
  Shortcuts** in Zetl's menu, or restart Zetl. It does not automatically undo
  a panic release. Closing Zetl, even killing it, also hands the keyboard back.
- **Shortcuts are off:** Zetl says which setup step is missing (with a link to
  this guide) and closes if startup fails. A later disconnect marks the tray
  as off and keeps the menu available. During a confirmed screen lock or system
  sleep, shortcuts pause and return automatically when the same desktop session
  is awake, active, and unlocked again. The protocol-4 helper uses a bounded
  logind sleep-delay inhibitor to release keyboard ownership before the desktop
  freezes, then requires a fresh authenticated connection after wake. Panic
  release, switching sessions, service failures, or an
  unexplained disconnect still require **Reconnect Shortcuts**. The normal app
  never silently falls back to raw input access. Diagnostics:

```bash
systemctl status zetl-key-helper.socket zetl-key-helper.service
journalctl -u zetl-key-helper.service -b
bash /var/lib/zetl-key-helper/install-key-helper.sh --status
```

If the protocol/app versions differ, install the helper from the same release.
If the journal reports `203/EXEC` and a missing `/usr/libexec/zetl-key-helper`
executable after an OS update, rerun the updated helper installer from your
bundle/AppImage. It restores the helper to `/var/lib` and accepts surviving
`/etc` assets only when they exactly match the shipped files. Customized assets
require review rather than being overwritten. An active socket alone does not
mean the helper service is healthy.
The socket is accessible to local users but only the active unlocked seat0 uid
is authorized. That uid authenticates a user, not a trusted executable; another
process of that user can request the same narrow allowlisted Ctrl chords.

### Roll back a helper update

Quit Zetl, then run:

```bash
sudo bash /var/lib/zetl-key-helper/install-key-helper.sh --rollback
# AppImage alternative: sudo ./Zetl-v<version>-linux-x86_64.AppImage --rollback-key-helper
```

Restore the corresponding desktop app too if protocol versions differ. Only
one previous helper is retained. A failed installation attempts to restore
the prior payload, unit/rule assets, service enablement, and saved uinput ACLs.

## Uninstall and undo the setup

```bash
~/.local/share/zetl/install.sh --uninstall   # or ./install.sh --uninstall from the bundle
```

This removes the program, menu entries, icons, and autostart, and leaves your
notes. To remove the system helper as well:

```bash
sudo bash /var/lib/zetl-key-helper/install-key-helper.sh --uninstall
# AppImage alternative: sudo ./Zetl-v<version>-linux-x86_64.AppImage --uninstall-key-helper
```

The locked helper account is retained to avoid reusing its uid.

If you added the SELinux file-context rule above, remove that local rule after
uninstalling the helper:

```bash
sudo semanage fcontext -d /var/lib/zetl-key-helper/zetl-key-helper
```
