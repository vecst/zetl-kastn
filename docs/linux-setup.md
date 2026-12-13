# Zetl on Linux

Zetl's Linux port is in testing. It has been used on KDE Plasma 6 (Wayland),
GNOME 50 (Ubuntu 26.04), and Cinnamon on X11 (Linux Mint 22.3) with a USB
keyboard; other desktops may work but have not been checked. With an NVIDIA
card, use NVIDIA's driver: the open-source `nouveau` driver froze Cinnamon.

## What it needs

- **A 64-bit Linux desktop.** The bundle is self-contained: no .NET install.
- **The matching system key helper, systemd, and logind.** The helper owns
  keyboard access and forwards ordinary typing locally. Zetl receives only
  its supported Ctrl/Shift gestures. Your desktop account does not need the
  `input` group or permission to write `/dev/uinput`. This implementation
  supports the active, unlocked local desktop on seat0.
- **A clipboard Zetl can watch.** On KDE Plasma 6 and wlroots compositors
  (Sway, labwc, Wayfire, and desktops built on them) Zetl uses the Wayland
  protocol clipboard managers use: `ext-data-control-v1`, or wlroots' older
  `zwlr-data-control`. Elsewhere it uses X11's clipboard: in an X11 session, and
  on GNOME through Xwayland, which GNOME keeps in step with its own clipboard.
  Zetl's diagnostics log says which one it connected through.

## One-time keyboard setup

Install the helper bundled with the app, then start Zetl as your normal user.
Do not run the desktop app as root. The helper installer needs systemd-sysusers,
readelf (binutils), udev tools, modprobe, and setfacl/getfacl (the `acl` package).
For an unpacked bundle:

```bash
sudo bash ./key-helper/install-key-helper.sh
```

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

For the AppImage, the equivalent command is:

```bash
sudo ./Zetl-v<version>-linux-x86_64.AppImage --install-key-helper
```

Only install a release you trust: this is a root installation. The helper is
copied to `/var/lib/zetl-key-helper` with root-owned files; it never runs
from the AppImage mount or your home folder. Its locked `zetl-key-helper`
account has no login shell/home. The root-owned socket and service are installed
under `/etc/systemd/system`; only the service joins `input`. A dedicated uinput
rule grants its own group access and removes named uinput ACLs left by older
rules. No human account is added to a device group.

The installer writes to `/var/lib` and `/etc`, so replacing `/usr` during an OS
update does not remove the helper. Older installations under `/usr/libexec` are
migrated on update, preserving the previous helper for rollback. Distributions
that restrict those persistent paths need to deploy the assets through their
system-image/package mechanism; do not make `/usr` writable or grant the desktop
account raw device access as a workaround. Non-systemd/non-logind and
additional-seat setups are not supported.

When updating, quit the old Zetl copy, install the matching helper from the new
bundle/AppImage, then launch the new desktop app. The installer retains the prior
helper for rollback. Windows keeps its existing keyboard hook.

### If you used the old input-group setup

First test the new helper with copies, held captures, paste/Replay, both lanes,
and your normal typing. Quit any older Zetl process before testing: two device
owners must not compete for the same keyboards.

After those tests pass, remove the old Zetl-specific broad uinput rule and your
supplementary `input` membership, **only if no other tool needs that membership**:

```bash
sudo rm /etc/udev/rules.d/70-zetl-uinput.rules  # only the old Zetl rule, if present
sudo gpasswd -d "$USER" input
sudo udevadm control --reload-rules
```

If that file contains custom rules, review them instead of deleting the file.
Restart the computer: existing desktop/user-manager/SSH processes retain their
old supplementary groups. From a fresh login, run this as your normal user:

```bash
zetl --audit-linux-input-access
# AppImage: ./Zetl-v<version>-linux-x86_64.AppImage --audit-linux-input-access
```

The audit only opens and closes handles; it never reads events, grabs a
keyboard, or creates a virtual keyboard. Exit 0 means direct access to supported
keyboard nodes and uinput is denied; 1 means access remains, and 2 is an
inconclusive/missing-metadata result. Re-test shortcuts through the helper too.
Leaving an account-wide grant in place keeps that grant available to other apps.
The installer intentionally does not remove human group memberships automatically.

## Install

There are two ways to run Zetl. Both use the system helper above.

### AppImage

`Zetl-v<version>-linux-x86_64.AppImage` is one file that runs on most distributions:

```bash
chmod +x Zetl-*-linux-x86_64.AppImage
./Zetl-*-linux-x86_64.AppImage            # Zetl
./Zetl-*-linux-x86_64.AppImage --kastn    # Kastn
```

It needs FUSE, which most desktops have. Zetl and Kastn launch each other
through the AppImage file, so either can be closed without affecting the other.
To start Zetl when you log in, turn on **Start at login** in Zetl's Settings.
It adds an autostart entry for the AppImage file, and repairs that entry if
you move the AppImage and run it from its new place.

### Installed bundle

Unpack the `linux-x64` bundle and run its installer as yourself (not root):

```bash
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
helper as above, including its rule that removes broad uinput access; do not
join `input` for Zetl.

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

The locked helper account is retained to avoid reusing its uid. Uninstallation
does not grant raw device access back to a desktop user. If you still have
legacy input-group membership, follow the migration steps above.

If you added the SELinux file-context rule above, remove that local rule after
uninstalling the helper:

```bash
sudo semanage fcontext -d /var/lib/zetl-key-helper/zetl-key-helper
```
