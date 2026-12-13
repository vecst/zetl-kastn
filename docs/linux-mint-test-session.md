# Mint deployment and tests — December 12, 2026

- Host: `lukas@10.0.0.181`, fresh Linux Mint 22.3 Zena, x86_64.
- Cinnamon 6.6.4, X11; kernel `6.14.0-37-generic`.
- NVIDIA GeForce RTX 4070 Ti initially using `nouveau`. The existing Linux
  setup guide records Cinnamon freezing with this driver. Mint's local
  `ubuntu-drivers devices` output recommends `nvidia-driver-620-open`.
- Desktop account has no `input` membership. All helper installer
  prerequisites are present, with no existing Zetl installation found.

The exact Bazzite/Ubuntu test bundle is staged under
`/home/lukas/zetl-test-20261212/bundle`. Archive SHA256 matches
`b40861a1245c46ae7f9081f0f68f546de8a16f7ab9d3a53569731d4b351fdb4f`;
app and helper manifests also pass. Both apps report
`1.0.0-rc.3.1+027face3.linux-test.20261211`, and the native helper reports
protocol 3. Version checks succeeded; the GUI and keyboard helper have not
been installed or started on this Mint setup.

Opened Mint Driver Manager for Lukas to select its recommended NVIDIA driver
and reboot before GUI testing. No driver package was installed automatically.
Helper/app installation and all attended workflow checks remain pending.

After Lukas rebooted, the driver was still `nouveau`, `nvidia-smi` was absent,
and the recommended driver package was not installed. The previous boot's
PackageKit journal records failed authentication for source refresh and both
package-install attempts. Secure Boot is disabled; no driver module/signing
failure has been established.

Prepared `/home/lukas/zetl-test-20261212/install-mint-test.sh` and opened it in
a native terminal titled `Zetl Mint setup`. It waits for direct sudo
authentication, installs Mint's recommended `nvidia-driver-620-open` with
`apt-get --no-remove`, then installs the matching helper and user apps with
XDG autostart. The simulated package transaction reported zero removals.
The script deliberately leaves the GUI closed until the next reboot loads the
driver. Installation completion and post-reboot checks are not yet established.

When launching after installation, match Cinnamon's actual desktop environment,
including its XDG session ID. Initially Cinnamon has `XDG_SESSION_ID=c2`, while
the user manager omits that variable. Launching unmodified through the user
manager would therefore recreate the IPC mismatch seen on Ubuntu, in reverse.
Read the current Cinnamon process environment after reboot and use its session
identity for both Zetl and Kastn; do not inherit the remote SSH session ID.

## Installation, reboot, and attended tour — passed

The attended terminal installation completed with exit 0. After the next reboot,
NVIDIA `620.73.04` is active (`Kernel driver in use: nvidia`), and Zetl started
automatically from `~/.local/share/zetl/Zetl`. Both the app and Cinnamon use
`XDG_SESSION_ID=c2`, `DISPLAY=:0`, and X11. The helper socket is enabled; its
dedicated-account service is active with zero restarts and acquired both
physical Keychron keyboard nodes. The helper executable is root-owned, 0755.

Lukas completed the startup guide and reported everything working as intended.
Logs corroborate the complete tour: hold calibration (265 ms selected), saved
Quick Note and copy capture, restored cancelled cut, Board, Compose paste,
indicator, and `Tutorial closed: Completed` at 20:24:32. The clipboard connects
through X11's CLIPBOARD selection. This passes the tour and reboot/autostart
checkpoint, not all physical or cross-application checks.

## Post-reboot uinput permission finding

The account and running app have no `input` membership. Keyboard reads are
denied, but a fresh SSH audit after reboot returns 1 because `/dev/uinput` has
a named `user:lukas:rw-` ACL. This differs from the passing pre-reboot audit.
The device is correctly owned by `root:zetl-key-helper`, mode 0660; a static
uaccess marker exists at `/run/udev/static_node-tags/uaccess/uinput`.

Mint runs systemd 255. Its static-node rule pass collects tag values without
checking assignment operators, so the old combined `TAG-="uaccess"` and
`OPTIONS+="static_node=uinput"` line creates a static uaccess grant despite the
tag removal intended for normal device events. See
[systemd v255's static-node pass](https://github.com/systemd/systemd/blob/v255/src/udev/udev-rules.c#L2657).

The packaging correction separates tag removal from static-node permission
setup. The installer also removes only the exact generated uinput uaccess
symlink before resetting the ACL, and restores it on a failed live installation.
It refuses unexpected file types or symlink targets. App and native helper
binaries remain unchanged.

Validation before live installation:

- Bash syntax, payload hashes, and `udevadm verify` pass.
- `tools/LinuxKeyHelperInstallProbe/test_static_uaccess.py` runs the actual
  Mint udev daemon in isolated user/mount/network namespaces. It examines only
  read-only `/dev/null`, strips permission assignments, and masks host rules
  and runtime state. The old rule grants static uaccess; the corrected rule
  does not. Both expected outcomes pass.
- The offline installer suite on Mint passes 18 tests, skips the optional
  protocol-2 rollback test, and fails two rollback/failure-injection cases.
  The exact same two failures occur against the untouched original bundle;
  this comparison does not establish a fully passing offline suite on Mint.

Lukas authenticated the attended repair under
`/home/lukas/zetl-test-20261212/uinput-rule-fix/`. It completed with exit 0,
after backing up the profile to
`before-permission-repair-20261212-203135.tar.gz`. The helper packaging is now
updated, the static uaccess marker is absent, and `/dev/uinput` has only the
intended owner/group/other ACL entries. A fresh ordinary-user audit passes:
keyboard reads and uinput writes are denied. The helper is active with zero
restarts, and the relaunched app matches Cinnamon's session identity. Subsequent
logs show held Board and Quick Note actions after the repair.

The installed app's retained `key-helper` directory also contains the corrected
payload, for subsequent installation or uninstall commands. Use that payload
or the verified correction for future installs; the original test archive still
contains the old rule and is retained for comparison.

Saved the corrected helper payload and probe/test/repair logs off the Mint drive
to `artifacts/mint-20261212/verified-uinput-packaging-fix.tar.gz`. Both copies'
SHA256 matches `791a8a606ce5026441078897262b1c63b3aca7fdef59e4b80cbc6fc45802d79a`.
Post-correction reboot persistence is verified by the later diagnostic visit
below. Lock/unlock permission persistence and the broader physical/
cross-application/Kastn test matrix remain open.

Lukas subsequently reported a Replay error on an image left in the same bucket
after capture testing. At his request this is recorded for later discussion,
without changing Replay behavior. Preserve mixed text/image support, improve
the error wording, and discuss optional per-session skipping of failed images;
see [the Replay notes](replay-image-failure-notes.md).

Lukas worked around that error by pasting the image successfully into Drawing,
then returning to Notepad and continuing Replay. The mixed-content,
cross-application workflow is user-confirmed; the original error's precise
mechanism was not established by that report alone. Subsequent diagnostics show
six unread paste attempts for the same image item, then a successful 4 ms read
matching the Drawing paste and continuation to Replay completion. The text app
is Xed. The retained-image behavior is corroborated; improve the explanation
and retain the cross-application workflow. Details and separate clipboard-backup
warnings are in the Replay notes.

The diagnostic visit also verifies a later boot (boot ID
`13ad4992-c538-416e-aa65-039840df746d`, startup 20:39:37): the corrected uinput
static marker remains absent, the fresh access audit passes, the helper is
active with zero restarts, and Zetl is running. The permission correction now
has post-reboot evidence; lock/unlock persistence remains a separate check.

## Additional attended feedback

Lukas exported a simple Wikipedia page to PDF on Mint and reported success.
This is an attended export result; that PDF has not been independently rendered
or inspected here, and a longer document has not been tested by this report.

He also reported that held `Ctrl+B` returns to the last viewed slip despite
new captures. Recorded the desired capture-versus-view recency behavior in
[the Kastn/Zetl roadmap](kastn-roadmap.md#board-opening-after-capture--december-12-2026).
No navigation behavior changed during this notes session.

## Suspend/resume — automatic shortcut recovery failed

Lukas reports the other Mint checks worked, but after suspend the desktop
resumed and Zetl's shortcuts did not. Selecting the tray icon's shortcut
reconnect action restored everything without restarting the app. This is a
shortcut recovery failure, not the AerynOS NVIDIA/kernel resume failure.

The app, helper, and kernel logs corroborate the sequence:

- 21:15:43–44: logind starts suspend and the kernel enters deep sleep.
- 21:15:44: the helper logs `Key helper connection released: desktop context
  lease expired.`
- 21:15:55: kernel suspend exit and successful completion of the suspend unit.
  Zetl reports an unclassified helper disconnect and requires manual reconnect.
- 21:16:24: the user reconnects shortcuts; both Keychron nodes are acquired.
- 21:16:26: held Ctrl+X works again. Zetl's PID is unchanged; the helper remains
  active with zero restarts.

The fresh device-access audit still passes after resume, and the static uaccess
marker remains absent. Suspend did not undo the packaging permission repair.

The current automatic recovery is deliberately limited to a positively
identified same-session lock notice. A context lease expiry retains manual
reconnect; the logs identify this as the path taken during Mint's suspend.
Investigate an explicit, trusted sleep/resume lifecycle path with fresh desktop
authorization and safe device acquisition. Do not fix this by extending stale
authorization or retrying every disconnect, which could undo panic release or
cross a user/session change. No suspend recovery implementation changed during
this diagnostic visit.

Mint's attended result is: suspend/resume of the desktop passes; automatic
shortcut recovery fails; manual tray reconnect passes. The report that other
checks worked is user evidence, not completion of every broader Linux release
matrix item or the two outstanding offline rollback test failures.

## Suspend recovery correction — protocol-4 candidate

At Lukas's request, implemented and installed a targeted sleep lifecycle path.
`LinuxKeyHelperIdentity.ReadSeat` now reads logind's public `PreparingForSleep`
property; sleep preparation denies new admissions. For the originally authorized
local UID/session, a positively observed preparation revokes the old connection,
disposes its keyboard, and sends the payloadless server-only `SessionSleeping`
terminal notice. A prior panic, lease expiry, metadata failure, or unclassified
disconnect cannot be reclassified into a resumable event. No lease was extended.

The helper keeps a logind `sleep`/`delay` inhibitor, whose lifetime is bounded
by logind. It releases that descriptor only after the active connection finishes
device cleanup and terminal delivery. This gives the helper time to identify
the sleep transition before Mint freezes the desktop app. After wake, it
reacquires the delay inhibitor. The app waits for the same UID/session to be
active, unlocked, and no longer preparing for sleep, then uses the existing
bounded fresh-Hello/context/all-keys-up acquisition path. The UI's pause and
restoration wording now covers wake and unlock. Manual/panic behavior remains
manual. Missing sleep metadata fails closed.

The new terminal kind changes the helper protocol to 4. Install a matching app
and helper; explicit installer rollback still accepts prior protocol-2/3 native
helpers. Existing Bazzite/Ubuntu/Aeryn installations were not updated by this
Mint deployment.

Validation before installation:

- Full Linux suite: 2,032 passed, 26 skipped; full Windows suite: 2,014 passed,
  44 skipped. Each platform ran the same 2,058-test candidate.
- Real Unix-socket service/client tests cover repeated sleep/wake, locked wake,
  fresh handshakes, session/UID rejection, retained panic/manual release, and
  the rule that later sleep cannot reclassify an earlier expired lease.
- Inhibitor tests verify that it waits for connection cleanup, remains released
  during sleep preparation, is reacquired after wake, and closes on shutdown.
- A read-only native-call probe on Mint acquired/released the real logind delay
  descriptor and read current sleep/seat metadata without touching input.
- NativeAOT helper publish succeeds with only the allowed libc/libm/loader
  dependencies and no RPATH/RUNPATH. SDK 10.0.405/runtime 10.0.16 is isolated
  under the staging directory; GCC and locally unpacked zlib development files
  were used without installing host build packages.
- Bundle app/helper manifests and versions verify. Offline installation passes
  19 tests, including rollback to Mint's actual protocol-3 helper; the same two
  previously recorded failure-injection tests still fail. No claim is made that
  the complete offline installer gate passes.

The attended update completed with exit 0 at 21:34:59, after Kastn's normal
shutdown confirmation and backup to
`/home/lukas/zetl-suspend-fix-20261212/before-update-20261212-213457/`.
All ten profile files were byte-for-byte unchanged across installation before
reopening apps. Both apps report
`1.0.0-rc.3.1+027face3.mint-suspend.20261212`; the installed helper reports
protocol 4. Both apps are running, Kastn connects, the helper is active with
zero restarts, the socket remains enabled, and the device-access audit passes.
`systemd-inhibit --list` confirms the dedicated helper account's real sleep
delay inhibitor. Physical repeated suspend/resume and panic-preservation checks
are pending at this checkpoint.

The verified reusable bundle is
`/home/lukas/zetl-suspend-fix-20261212/Zetl-mint-suspend-20261212.tar.gz`, SHA256
`2f34b82242dee6a90ea2c689a91ad35879276cc18e6b8540c080e71ea4285411`.

### First physical test and post-wake context ordering adjustment

The first candidate did not pass the attended suspend test: Lukas still needed
manual reconnect. Its logs establish that sleep preparation was now correctly
identified at 21:36:32 and the app received the sleep pause notice. The desktop
resumed at 21:36:50, but the first new helper connection ended on its read
deadline at 21:36:51; the app reported the failed reconnect at 21:36:56.

The client previously opened Hello before collecting its initial desktop
context. X11 foreground/clipboard queries can block during wake, exceeding the
helper's deadline for that first context. Moved initial context collection
before opening the transport. Slow samples are discarded and recollected with
bounded attempts, with their timestamps taken before collection so a delayed
sample is never presented as fresh. Regular refreshes also reject stale
samples. The helper's deadlines and policy leases remain unchanged; there is
still no general retry after a connection may have armed input.

The new real-socket regression holds context collection beyond the first-context
deadline, verifies that no handshake or keyboard owner exists during that wait,
then verifies that the stale sample is discarded and a fresh context arms the
connection successfully. Targeted Linux helper tests pass (97 cases). The
updated full Linux suite passes 2,033 tests with 26 skips; Windows passes 2,014
with 45 skips, for the same 2,059-test candidate on both platforms.

Published matching on-disk app binaries identifying
`1.0.0-rc.3.1+027face3.mint-suspend2.20261212`. Applied the app-only correction
at 21:44:27 after backup to
`/home/lukas/zetl-suspend-fix-20261212/before-app-adjustment-20261212-214423/`.
The protocol-4 helper did not need reinstallation. Zetl restarted and Kastn
reconnected; the already-running Kastn process keeps its original loaded
executable until its next normal restart, while both on-disk app files match
the revised candidate.

The revised candidate passes the next attended test: Lukas confirms automatic
recovery without tray reconnect. Logs corroborate sleep pause at 21:45:08,
successful system resume at 21:45:22, automatic restoration at 21:45:22.785,
and held Ctrl+B opening the Board afterward. The helper remains active with
zero restarts, its delay inhibitor is reacquired, and the ordinary-user access
audit still passes. A further normal cycle and explicit panic-release across
sleep were the remaining focused verification steps at that checkpoint.

### Final attended result — passed

Lukas confirms the additional normal suspend/resume recovered automatically,
then both Shift keys + Esc kept shortcuts off across another suspend/resume.
He manually reconnected afterward and separately confirmed held Ctrl+B works
again. Logs show normal automatic recovery at 21:45:22 and 21:47:30, with Board
actions after each. An additional normal cycle after an explicit app restart
also restores at 21:48:53. The final physical panic release is recorded at
21:49:12; the 21:49:26–49 suspend/resume does not cause an automatic re-grab.
The final logs then confirm explicit manual reconnect at 21:53:21 and held
Ctrl+B opening the Board at 21:53:23.

The helper remains active with zero restarts. Its sleep-delay inhibitor is
reacquired after wake, and the post-test ordinary-user keyboard/uinput audit
passes. The focused Mint automatic suspend recovery and panic-preservation
checks now pass. This does not close the two pre-existing offline installer
failure-injection cases or the broader Linux release gate.

Preserved the final matching bundle and evidence off the Mint drive under
`artifacts/mint-20261212/`, verified against the remote SHA256 values:

- `Zetl-mint-suspend2-20261212.tar.gz`:
  `bcef8b83232f751f0ba28defcbf80779e01d2241660c6a98d356d72abbf62cc9`.
- `suspend-recovery-evidence-20261212.tar.gz`:
  `d21f6f8eca9f5f55075d2fc867e61b0f7ef48d40ffb5bcfc9a247ad90720dd4e`.

The `suspend2` archive is the verified suspend-recovery checkpoint. The first
`mint-suspend` archive is retained as evidence of the initial candidate that
still failed the first post-wake context deadline; it is superseded for
deployment. The later Board candidate below includes the suspend correction.

## Held Board capture/view recency — December 12, 2026

Implemented successful-capture notifications and session-only viewing history
for each Board lane. Held Ctrl+B now selects and reveals the latest capture
when it is newer than deliberate viewing activity. Without a newer capture,
it returns to the previously viewed slip. Capture order does not depend on
timestamps. Background capture preserves a currently open editing draft until
the next deliberate opening. Redirected captures can open their destination
project without changing project activation.

Verification:

- Focused Board/refresh/draft/capture/hold tests: 86 passed on each platform.
- Full Windows suite: 2,027 passed, 45 skipped.
- Full Linux suite: 2,046 passed, 26 skipped (same 2,072-case suite).
- Matching packaged apps report
  `1.0.0-rc.3.1+027face3.board-recent.20261212`; manifests verified.
- App/profile backup:
  `/home/lukas/zetl-board-fix-20261212/before-app-adjustment-20261212-233831/`.
  Zetl restarted and Kastn reconnected. The existing Kastn process retains its
  loaded executable until its next normal restart; its on-disk binary matches.
- Protocol-4 helper unchanged, active with zero restarts; ordinary-user direct
  keyboard/uinput access remains denied.
- Lukas confirmed all three attended checks: reopen an older viewed slip;
  capture two slips and open on the newest; deliberately view an older slip
  and reopen on it without a new capture.

Preserved off the Mint drive in `artifacts/board-recent-20261212/`:
`Zetl-board-recent-20261212.tar.gz`, SHA256
`00aecfd5144b76bd6ce68a964ccc8a7f2d1087db0453ffe4ca340dd3f4d527cf`.
Use this matching bundle for the next distro. This app-only follow-up does
not change the previously verified suspend/panic recovery protocol or close
the broader Linux release gate. The Kastn layout discussion brief is prepared;
no ribbon redesign is implemented at this checkpoint.
