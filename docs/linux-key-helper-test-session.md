# Linux key helper: attended test session

Use this procedure for a staged helper installation and permission migration.
Aeryn requires an interactive sudo password for the system installation. Keep
the running desktop copy separate until the backup and test steps are complete.

The October 24 Aeryn session completed installation, input-group removal, reboot,
the direct-access audit, and post-reboot physical verification; see the
[worklist results](linux-key-helper-worklist.md#validation-and-remaining-gates).
Validated packages are preserved in
`/home/lukas/zetl-test-desk-20261024/releases/`, and the pre-install backup is
`/home/lukas/zetl-backup-before-key-helper-20261024.6QNGtq`.

The disposable build is under
`/tmp/zetl-key-helper-kh04.b7z5rh/artifacts/publish/`: `linux-x64/` contains the
bundle and `linux-x64-appimage/` the AppImage. This original staging path may be
cleared on reboot; replace the example directory below with your current extracted
bundle. Confirm the version/commit before installing; these are local validation
artifacts, not a published release.

## Establish a reversible baseline

1. Quit the old Zetl from its tray/menu. Keep an ordinary terminal available.
   Do not run the old raw-input copy alongside the new helper client.
2. Back up `~/.config/Zetl` while Zetl is closed, or begin with a fresh test
   profile using the command below. The helper never opens that profile.
3. From the new bundle, install only the helper with the attended root step:

   ```bash
   cd /tmp/zetl-key-helper-kh04.b7z5rh/artifacts/publish/linux-x64
   sudo bash key-helper/install-key-helper.sh
   systemctl status zetl-key-helper.socket zetl-key-helper.service
   ```

4. Start the bundle's Zetl as your normal desktop user, initially with a
   disposable profile:

   ```bash
   test_profile=$(mktemp -d /tmp/zetl-key-helper-desktop.XXXXXX)
   ./Zetl --data-dir="$test_profile"
   ```

   Do not pass `--allow-injected-input-for-testing`; that is a developer raw
   backend switch, not the helper path. Keep the desktop unlocked on seat0.

## Functional checks before removing old permissions

- Type ordinary letters and punctuation in an editor; use Ctrl/Shift modifiers
  and autorepeat. Nothing should disappear or stay held.
- Tap copy/cut and hold copy/cut on both lanes. Check the copied content,
  automatic capture, held capture, hold ring, and clipboard restoration.
- Change Shift during a held shortcut. Release Ctrl before the target key and
  verify the progress indicator stops correctly.
- Exercise native paste, Replay, pass-through, Board, Compose, and focus changes
  between an editor, file view, and Zetl's own windows. Confirm no double paste.
- Change hold timing and run tap/hold measurement. Measurement should preserve
  native taps without consuming Replay or creating captures.
- Hold both Shifts and press Escape. Typing must remain available; the tray
  should report shortcuts off. It must stay released until **Reconnect
  Shortcuts** is chosen from Zetl's menu. Reconnect with all keys released.
- Lock/unlock twice. Shortcuts should release while locked and return
  automatically in that same active, unlocked session, with all keys released.
  Confirm ordinary typing and held Ctrl+B after each unlock without using the
  tray. Screen power-off is separate from system suspend; do not enable suspend
  on an installation with a known resume failure.
- Use panic release, then lock/unlock: shortcuts must remain off until explicit
  **Reconnect Shortcuts**. Also verify that switching sessions, missing metadata,
  or a helper failure never silently rearms shortcuts.
- Quit Zetl and restart it. Restart/stop the helper through systemctl and check
  release/reconnect. Try hotplugging a keyboard and starting with a key held.

Do not remove account-wide device access until these checks pass. Actual
sleep/resume, forced termination with held keys, additional desktop environments,
and full systemd-sandbox behavior remain part of KH-05; synthetic tests are not
substitutes for those checks.

## Complete permission migration

Before rebooting, quit the disposable-profile client and install the new desktop
bundle as yourself. The build under `/tmp` may be cleared during restart, and the
old installed copy still uses raw device access. Keep a separate backup of the
old application directory as well as your profile if you want to compare it.

```bash
cd /tmp/zetl-key-helper-kh04.b7z5rh/artifacts/publish/linux-x64
./install.sh --autostart
"$HOME/.local/share/zetl/Zetl" --version
```

Launch the newly installed copy normally, verify your real profile and shortcuts,
and only then proceed. This installer does not replace your notes/settings.

Follow the migration section in [linux-setup.md](linux-setup.md): remove only
the old Zetl broad uinput rule, leave `input` if other tools do not need it,
then restart. The installer never edits a human account's group memberships.

From a fresh login as the normal user, run the new app's audit:

```bash
"$HOME/.local/share/zetl/Zetl" --audit-linux-input-access
```

Expected: supported keyboard nodes deny read access and uinput denies write
access, with exit 0. Re-test shortcuts successfully through the helper. This
also checks the access available to another ordinary process of that user.
An old SSH/desktop session can retain old groups; do not count that as a fresh
post-migration check. Any remaining ACL/group grant needs investigation.

## Recovery and evidence

If input feels wrong, use both Shifts + Escape or stop the helper from the
terminal. Do not troubleshoot by running the desktop app as root.

```bash
sudo systemctl stop zetl-key-helper.socket zetl-key-helper.service
journalctl -u zetl-key-helper.service -b
```

Before migrating permissions, the old desktop binaries remain available for
comparison. To roll back a helper update, use the root-owned installer:

```bash
sudo bash /var/lib/zetl-key-helper/install-key-helper.sh --rollback
```

There is no previous helper before its first installation. Uninstalling it
does not add the desktop user back to `input` or restore a broad-access rule.
Keep the old app/profile backup separate from the helper rollback.

Record the app version, helper protocol, desktop/session type, audit output,
and relevant journal lines with any failure. The helper journal contains device
lifecycle messages, not ordinary keystrokes or clipboard content.
