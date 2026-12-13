# AerynOS startup repair — November 18, 2026

## Source checkpoint

This chat initially opened at `91eb9a3` on the older `linux-port` branch.
The latest available Linux work is `codex/linux-key-helper` at `027face`;
it includes the application cleanup and the privileged keyboard-helper work.
The repair branch, `codex/linux-startup-repair`, starts there. Fetching `origin`
and `github` succeeded; the old `intake` remote returned repository not found.

The desktop at `lukas@10.0.0.10:2449` runs AerynOS 2026.11 with KDE Wayland.
Its installed desktop application identifies `1.0.0-rc.3.1+0405993`, while its
source checkout in `~/Projects/zetl` is the older RC build at `ad0168b`.
The intervening executable change through `027face` is the keyboard backend's
wheel/volume capability support, included in the rebuilt native helper.

## Failure and fix

The enabled XDG autostart entry correctly names
`/home/lukas/.local/share/zetl/Zetl`. The system socket was active, but the
service repeatedly failed with `203/EXEC`: its executable under
`/usr/libexec/zetl-key-helper` no longer existed. The root-owned `/etc` units,
permission rule, and helper account remained. This is consistent with an OS
update replacing `/usr`. Zetl consequently timed out waiting for the helper.

Manual helper installs now use `/var/lib/zetl-key-helper`, with rollback history
alongside it. The installer migrates intact legacy installations and can recover
when only exact shipped `/etc` assets survived. It refuses customized orphan
assets. Rollback retains the persistent-path installer. The desktop installer
now checks helper integrity and service status rather than trusting an active
socket alone.

The native helper was rebuilt from `027face` with these packaging changes using
an isolated, checksum-verified .NET SDK 10.0.404 (runtime 10.0.15). The existing
Linux SDK 10.0.401 failed the NativeAOT restore because its ILCompiler 10.0.12
was flagged by NuGet advisory `GHSA-p3jp-9v83-76w9`; no audit warning was suppressed.

## Verification and deployment

- Windows suite: 1,996 passed, 37 skipped, no failures.
- Linux suite: 2,007 passed, 26 skipped, no failures.
- Offline installer suite: 20 passed, including simulated `/usr` replacement,
  exact-asset recovery, legacy migration/rollback, and restoration after a failed
  migration. Tests ran in rootless user/mount namespaces.
- Native production bootstrap: all five isolated scenarios passed at the new
  path, including ownership rejection and signal shutdown. No physical keyboard
  was accessed by these isolated checks.
- The user authenticated the helper installation in a foot terminal. The
  installed executable is root-owned at `/var/lib/zetl-key-helper/zetl-key-helper`.
  The socket is enabled, the service is running, and `NRestarts=0` after repair.
- The installed desktop application's input-access audit returned 0: ordinary
  user processes still cannot read supported keyboards or write uinput.
- Normal desktop startup loaded all 20 shortcuts, connected to
  `ext-data-control-v1`, and authenticated to the helper. The journal confirms
  acquisition of the Keychron keyboard nodes. No new acknowledgement timeout
  occurred. The user confirmed ordinary typing and held Ctrl+B both work.
- The installed application's helper-maintenance payload and desktop installer
  were updated too, so subsequent maintenance uses the repaired installer.

The build, logs, and prior installed maintenance files are retained under
`/home/lukas/zetl-startup-repair-20261118/`. The desktop executable remains the
compatible `0405993` build; this was a helper/packaging repair, not a new desktop
application or AppImage release. Updated AppImage probe paths have not been
retested against a newly packaged AppImage.

After the repair, Lukas confirmed that Zetl starts on boot (November 18).
Boot startup is therefore user-verified; the earlier automated checks also cover
normal desktop startup, simulated `/usr` replacement, and physical shortcuts.
Broader remaining hardware/release gates stay in
[`linux-key-helper-worklist.md`](linux-key-helper-worklist.md).

## Hotplug follow-up

Lukas reported needing to re-enable shortcuts after unplugging/replugging the
keyboard. The November 18 current-boot logs show the helper released the desktop
connection at 07:59:37 with `desktop authorization unavailable or denied`.
The physical Keychron USB disconnect/reconnect occurred at 20:07:33/20:07:38,
and explicit shortcut reconnect succeeded at 20:07:56. The service had no restarts.
Shortcuts were therefore already off before this unplug/replug; this sequence
does not establish a hotplug regression. Lukas repeated the test with held Ctrl+B
working immediately before unplugging and confirmed it still worked after
replugging, without using the tray menu. Same-keyboard unplug/replug therefore
passes on the current AerynOS setup. Additional-keyboard and held-key removal
cases remain separate coverage.

## Monitor sleep / screen-lock finding

Lukas observed that monitor sleep disables shortcuts. At 20:16:08 on November
18, KDE's `kscreenlocker_greet` logged startup while the helper logged
`desktop authorization unavailable or denied`, and Zetl reported shortcuts off.
KDE is configured to turn the display off after 300 seconds; system autosuspend
is disabled. This is a screen-lock/session-authorization transition, not evidence
of a Zetl crash or system suspend.

The protocol-2 `ZetlReconnectableGestureSource` reconnected only on explicit user
action, including after lock/unlock. Releasing keyboard ownership while locked
is intentional; remaining disabled after the desktop returns was the usability
issue. Lukas selected cause-aware reconnection for a confirmed lock, preserving
manual reconnect after panic release or unknown failures.

## Protocol-3 unlock recovery

The helper now preserves the first connection-release cause. Only a positively
identified lock of the same active local session emits a terminal `SessionLocked`
notice, after the keyboard is disposed and the ordinary message writer has
stopped. The terminal write has a 250 ms deadline. Metadata failures, changed
users/sessions, expired context, panic, and service failures close without that
notice. Protocol 3 makes mismatched app/helper copies fail explicitly.

The desktop cancels pending gestures on the notice and waits for logind to report
the original user/session active and unlocked. It then makes a fresh trusted
connection with new context; the existing all-keys-up device-grab gate applies.
Reconnect attempts are serialized and bounded. Manual reconnect and app shutdown
cancel the unlock waiter. Panic and unknown disconnects never start it. The tray
shows the paused state and is restored when reconnection succeeds.

Validation before attended installation:

- Full Windows suite: 2,006 passed, 40 expected skips, no failures.
- Full Linux suite: 2,020 passed, 26 expected skips, no failures.
- Real Unix socket integration verifies two automatic lock/unlock cycles,
  fresh keyboard owners, injection after restoration, and panic staying disabled
  across a subsequent lock/unlock.
- Protocol/client tests reject malformed lock notices, notices before handshake
  completion, and protocol-2 packets; recovery rejects other users/sessions,
  unavailable metadata, and inactive/non-desktop sessions. Cancellation, timing,
  context transfer, and armed-failure behavior are covered.
- All 21 rootless installer tests pass, including explicit rollback to an actual
  protocol-2 native helper while retaining the current persistent installer.
- All five isolated NativeAOT bootstrap/ownership/signal scenarios pass.
- Matching self-contained Zetl/Kastn builds identify
  `1.0.0-rc.3.1+027face3.unlock-recovery`. The protocol-3 helper, app hashes, and
  manifest checks pass. This is a local validation bundle, not a tagged release.

The bundle is staged at
`/home/lukas/zetl-startup-repair-20261118/unlock-bundle/`, using the isolated
.NET 10.0.404 SDK. Logs use the `unlock-` prefix in the same staging area's
`logs/` directory.

The first sudo prompt was cancelled while Lukas dealt with a spilled keyboard.
After replacing it with an HP USB Business Slim Keyboard, Lukas confirmed held
capture worked on the old build. The attended update was restarted and completed
at 20:59:52 on November 18 with exit 0. Installed Zetl and Kastn report the local
unlock-recovery version above, and the root-owned system helper reports protocol
3. The helper took the HP keyboard, native Wayland clipboard connection succeeded,
all 20 shortcut definitions loaded, and the helper has no restarts. The ordinary
user's input-access audit still returns 0; autostart points to the installed app.

The previous app and profile are backed up at
`/home/lukas/zetl-startup-repair-20261118/before-unlock-update-20261118-205951/`.
Lukas confirmed two physical lock/unlock cycles with the Board opening on held
Ctrl+B after each unlock, without tray reconnect. App/helper logs match:
pause at 21:01:49, automatic restoration at 21:01:51, and held Ctrl+B at 21:01:55;
pause at 21:02:04, restoration at 21:02:12–13, and held Ctrl+B at 21:02:16.
The helper remains active with `NRestarts=0`. Normal screen-lock recovery is
therefore verified on this AerynOS/KDE/HP keyboard setup.

Lukas then verified panic preservation physically: both Shifts + Esc released
the keyboard at 21:03:19; after a subsequent lock/unlock, held Ctrl+B remained
disabled. Explicit Reconnect Shortcuts restored operation. The helper journal
identifies the panic chord and `keyboard backend stopped` release, rather than
a resumable lock. This completes the attended normal-unlock and panic-preservation
checks for this local build. No system suspend was exercised.

## Hold indicator panel entry

Lukas reported a panel/taskbar icon for the Linux hold indicator. Although its
Avalonia `ShowInTaskbar` property is false, `xprop` showed the reused hidden
indicator and notification windows had an empty `_NET_WM_STATE`. The window
manager clears the skip-taskbar state on hide, and Avalonia only reapplies it
when the property changes.

The passive-overlay pre-show hook now refreshes `ShowInTaskbar` while the window
is still hidden, before every map, alongside the existing non-focus hints.
This covers the reused indicator and toast. The Windows app build succeeds with
zero warnings/errors. A disposable indicator preview on KDE Wayland repeatedly
showed/hid the real native window; `_NET_WM_STATE_SKIP_TASKBAR` remained present
across 14 maps and 23 visible samples. The preview did not use keyboard hooks or
the real profile.

The app-only local build identifies
`1.0.0-rc.3.1+027face3.unlock-recovery.panel-fix`; it retains protocol-3 unlock
recovery and does not require a helper update.

The app-only update was installed at 21:11:48, with the previous executable and
profile backed up to
`/home/lukas/zetl-startup-repair-20261118/before-panel-fix-20261118-211148/`.
Lukas clarified that this desktop has no unlock password and authorized waking
the display for future checks. Waking this display is separate from enabling or
exercising system suspend, which remains excluded on this NVIDIA setup.
Lukas confirmed on the installed build that held shortcuts show the indicator
without a panel/taskbar icon. The helper remained active with no restarts, all
20 shortcuts loaded, and native Wayland clipboard connected after the update.
