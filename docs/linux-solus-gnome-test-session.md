# Solus GNOME deployment: October 27, 2026

## Environment and installation

- Solus 4.9 Serenity, GNOME Shell 51.1, Wayland, systemd 261.3,
  kernel `7.2.12-367.current`; local unlocked seat0 session for `tim`.
- No existing Zetl profile or installed desktop bundle was found in the default
  locations. The user installer installed Zetl and Kastn without enabling autostart.
- Desktop applications are the Aeryn-validated
  `1.0.0-rc.3.1+0405993b58809ca2fab63347898dd8880b21124c` bundle.
  Archive SHA256: `da693ff0b2b5d6a56232c8d215eca5a157c800937fa29daae28f22264c3078e7`.
- Installed the missing `binutils` prerequisite using eopkg, with the user entering
  sudo credentials locally. Other helper prerequisites were already available.
- GNOME's AppIndicator extension is enabled. Zetl starts successfully, and its
  diagnostics select the X11 CLIPBOARD bridge after finding no Wayland
  clipboard-manager protocol.

## Logitech keyboard compatibility finding

The only physical typing keyboard is `Logitech Wireless Keyboard PID:4023`
(`046d:4023`, behind USB receiver `046d:c534`). Its event node advertises
`EV_REL` with bits `0x1040` (horizontal wheel and high-resolution horizontal
wheel) and `EV_ABS` with bit `0x100000000` (absolute volume). The Logitech mouse
has a separate event node. The original backend rejected the keyboard simply
because either axis event type was present, reporting no keyboard while the
desktop UI and helper connection otherwise worked.

The fix shares one capability policy between the sysfs candidate scan and evdev
validation: require A/C/left Ctrl, allow only wheel axes and absolute volume,
and continue rejecting pointer coordinates, touch axes, and unhandled axes.
Key events still use the existing router and shared virtual keyboard. Each
keyboard with accessory controls gets a separate virtual keyboard-class output
for those controls, preserving wheel deltas, frame boundaries, and the volume
axis's complete metadata. Dropped-event recovery refreshes absolute volume;
source removal, panic, and shutdown destroy the accessory output too.

The system helper and desktop's bundled helper now both have SHA256
`c7a63cf16ca345c6450d7f6ce4c17efd79216eb1413478f5913bcdfbdf1521c0`.
The protocol remains version 2; the desktop client did not require replacement.
The root installer retains the previous helper for rollback. The previous
desktop payload is also saved at
`/home/tim/zetl-solus-20261027/desktop-helper-before-logitech`.

## Validation

- 15 capability regression cases include the recorded Logitech bitmap, ordinary
  keyboards, supported wheels, missing metadata, and rejected pointer/touch axes.
- Windows focused keyboard/helper tests: 122 passed, 20 expected Linux skips.
- Linux focused capability/protocol/service tests: 113 passed, no skips.
- Full Windows suite: 1,996 passed, 37 expected skips. The first run had one
  image-viewport UI failure; it passed in isolation and on the complete rerun,
  with no UI code changes.
- NativeAOT helper and probe published on Aeryn without compiler warnings.
- Solus's actual kernel passed all 139 synthetic probe checks. The added
  accessory case captures both virtual outputs before injecting anything, checks
  exact wheel/volume frames and initial axis metadata, then exercises typing,
  tap/hold behavior and release. The existing lifecycle cases also pass.
- The first test launch used root, which the protocol correctly rejects as a
  desktop client. Solus's sudo policy also rejected a direct alternate-group
  invocation. The successful launch used sudo to execute `setpriv`, then ran the
  probe as Tim with a helper primary group and the normal supplementary groups.
  This changes only the test process's identity, not account memberships.
- Only after all kernel checks passed did the script install the helper. The
  production journal then confirmed it took the physical Logitech keyboard.
- The user then confirmed **everything is working** in response to the physical
  checklist: ordinary typing/copy-paste, held Ctrl+R and sequential Replay,
  mouse movement/scrolling, and available media controls. This is an attended
  confirmation, not a claim that every optional hardware control exists.

## Remaining checks

November 18 scope clarification from Lukas: this was a one-off job on someone
else's machine. Permission migration and the remaining checks below are deferred
and do not block the next Linux release. A future visit may provide another test
opportunity; the machine is not a required ongoing test target. The recorded
legacy device access remains an observation, not a completed migration.

- Kastn is installed but its full functional regression has not been performed.
- Tim already belonged to `input` before installation. The initial normal-user
  audit reported keyboard read access remains; uinput writes were denied.
  No account group membership was changed. Determine whether another tool needs
  that membership, then remove the legacy grant if appropriate, restart the
  session/machine, and repeat the audit plus physical shortcuts.
- Reboot/autostart, lock/reconnect, suspend/resume, hotplug and forced termination
  on this machine remain open. This session does not complete the KH-05 matrix.

Staging and logs are under `/home/tim/zetl-solus-20261027`. A temporary user
service hosts the loopback-only test page at `http://127.0.0.1:8765`; it does not
survive logout/reboot and page replies do not wake an idle Codex chat. Local
evidence and TRX files are ignored under `artifacts/analysis/solus-20261027` and
`artifacts/test-results/solus-20261027`.

Kernel interface references: [uinput documentation](https://docs.kernel.org/input/uinput.html),
[uinput setup implementation](https://github.com/torvalds/linux/blob/master/drivers/input/misc/uinput.c),
[udev input classification](https://github.com/systemd/systemd/blob/main/src/udev/udev-builtin-input_id.c).
