# Linux Key Helper Worklist

Started October 23, 2026 on `codex/linux-key-helper`, following Priority 5 in
[`linux-roadmap.md`](linux-roadmap.md). The goal is to remove the desktop
user's need for the `input` group without changing Zetl's tap/hold behavior.

## Release checkpoint

KH-01 through KH-04 are implemented, with deployment and permission migration
verified on AerynOS. `1.0.0-rc.3.2` is the first release candidate to ship the
helper. KH-05 tracks the remaining hardware and installer qualification.

- [x] AerynOS helper installation and removal of the desktop user's broad device
      access, with physical shortcuts verified.
- [x] Repair installation persistence across `/usr` replacement. Offline recovery,
      migration, rollback, and failure-restoration tests pass; Lukas confirmed
      startup on boot after the November 18 repair.
- [x] Same-keyboard unplug/replug on AerynOS: Lukas confirmed held Ctrl+B worked
      before and after reconnecting the keyboard, without a tray reconnect.
- [x] Resolve normal screen-lock/wake recovery on AerynOS. On November 18 KDE started its
      screen locker at 20:16:08, coincident with helper authorization revocation;
      the app/service stayed alive but shortcuts required tray reconnect.
      Protocol 3 now reports a confirmed same-session lock after releasing the
      keyboard, and the app reconnects when that user/session is active and
      unlocked. Automated repeated-lock and panic-preservation tests pass;
      Lukas confirmed two physical lock/unlock cycles with held Ctrl+B working
      after each without tray reconnect. Logs confirm both automatic restorations
      and no helper restarts. Lukas also verified that panic release stays off
      across lock/unlock and explicit tray reconnect restores it. Unknown failures and session
      changes retain manual reconnect. Display power-off is not system suspend.
- [x] Verify normal suspend/resume and emergency release across sleep on Mint.
- [ ] Finish physical lifecycle checks: additional-keyboard and held-key removal
      cases, held-key startup, forced termination, user switching, and compositor
      restart.
- [ ] Verify the helper-based candidate across the intended desktop/session
      support matrix, including GNOME and X11, and complete desktop workflow,
      scaling, and Kastn regression checks.
- [ ] Complete the release/security review and qualify clean matching bundle,
      AppImage, and helper builds, including fresh install, upgrade/rollback,
      checksums, and current setup/support documentation.

Lukas has a spare drive available for installing distributions for testing.
Use the existing AerynOS/KDE machine as the baseline and that drive for additional
desktop/session coverage. No distribution installation or drive selection has
been performed as part of this checkpoint.

Suspend is disabled on Lukas's AerynOS installation because resuming caused a
kernel panic with the NVIDIA drivers. Do not enable suspend or exercise resume
on that installation for Zetl testing. Cover suspend/resume on another setup
with working system sleep; the driver/kernel failure is not a Zetl regression.

Hotplug means unplugging/reconnecting the same physical keyboard while Zetl is
running, checking ordinary typing and shortcuts afterward. Adding a different
keyboard or a second simultaneous keyboard is additional coverage when available.
Recovery means returning input to the desktop without stuck keys after Zetl or
its helper exits, fails, or uses panic release, then restoring shortcuts by
restarting/reconnecting. These checks need an SSH or secondary-input recovery
path and must not begin while unsaved work could be affected.

The Solus deployment was a one-off job. Its permission migration and remaining
machine-specific checks are deferred, not release blockers. A later visit may
offer another test opportunity; equivalent GNOME coverage can use the spare
drive instead.

## KH-01: Boundary, authorization, and NativeAOT harness

Implemented as a foundation, **not an installed service or app migration**.

- `Zetl.KeyHelper` depends only on Chordl. No Avalonia, clipboard, user state,
  plugin loading, or user-supplied configuration loader is reachable here.
- The initial versioned 24-byte protocol carries Hello, cached paste policy, allowlisted
  Ctrl-chord injection, suspension requests, Ping, results, and gesture events.
  There are no raw key up/down messages, text payloads, paths, executable names,
  arbitrary key subscriptions, or client-supplied identity fields.
- Packet validation rejects unknown versions, opcodes, flags, extra fields,
  wrong directions, invalid sizes, zero ids, unsupported keys, and unbounded
  timing values. Connections require one Hello and increasing request ids.
- `SO_PEERCRED` supplies the peer's pid/uid/gid. Authorization requires the
  active local X11/Wayland `user` session on the configured seat, matching uid,
  and an unlocked hint. Missing or unknown metadata is denial. A session change
  or lock permanently revokes that connection; the service must keep checking
  even when no client request arrives.
- The gesture engine uses the real ChordlProcessor. Its fixed twenty bindings
  are checked against shipped `hotkeys.json`; the client cannot register bare
  keys. Native tap replay stays local. Paste interception uses a cached policy
  for each lane, never a synchronous call to the desktop app.
- A bounded nonblocking queue separates gesture publication from socket I/O.
  Overflow or injection failure stops the engine and signals its owner to
  release devices. Callbacks must only signal release, not join the input
  thread from inside a Chordl callback. Stop serializes with publication and
  injection; no event is enqueued after Stop returns.
- `tools/LinuxKeyHelperProbe` builds with NativeAOT. It tests a real Unix
  socket with a child process and the production Linux router feeding an
  in-memory output. It has no live-device mode and never opens or grabs input
  devices. It is a test executable, not a privileged daemon.

The protocol is still a draft until KH-02/KH-03 establish complete workflow
semantics. A matching uid does **not** authenticate the Zetl executable: another
process of the active user can request the same narrow capabilities. This
boundary prevents it from subscribing to ordinary typing or injecting arbitrary
text, not from misusing an allowed Ctrl chord. Existing X11 session access and
other independently granted device permissions are outside this boundary.
`LockedHint` is reported by the desktop; its reliability needs verification on
each supported desktop, not an assumption that it is a universal lock detector.

### Validation

- Windows: protocol, authorization, queue, timing, binding parity, lane policy,
  hold, overload, injection failure, and concurrent-stop regression tests.
  There are 31 new cases; the full Release suite passes 1,905 tests with 23
  existing platform/probe skips.
- AerynOS 2026.08, kernel 7.2.9, systemd 261.3, .NET SDK 10.0.401:
  NativeAOT publish succeeds with warnings treated as errors and no AOT/trim
  warnings. The harness verifies actual child-process credentials, fragmented
  socket packets, logind lookup, authorization/revocation, and simulated
  routing. Aeryn's real desktop was locked: authorization correctly returned
  false; acceptance-path tests use explicitly synthetic unlocked metadata.
  All 18 native harness checks pass.
- Initial executable: approximately 2.9 MiB. The short-lived harness reported
  approximately 36.5 MiB working set after sockets, a child process, logind,
  and routing tests; this is not a measurement of an idle production helper.
  `libsystemd.so.0` is loaded for identity/session queries in addition to the
  executable's libc/libm dependencies.
- Logs and source archive are under ignored `artifacts/analysis/key-helper/`
  and test reports under `artifacts/test-results/key-helper/`. The disposable
  remote build is `/tmp/zetl-key-helper.gnCrZJ`.
- No installed app, device permission, group membership, or system service was
  changed. The desktop app still uses its original keyboard backend.

## KH-02: Gesture-level app integration

Implemented October 23, 2026. The app now consumes `IZetlGestureSource` while
injection is the independent `IZetlChordSender` contract. `ZetlLocalGestureSource`
keeps the existing raw backend and Chordl processor together; Windows retains
its native hook and synchronous tap decision. `ZetlHelperGestureSource` consumes
only gesture messages and can be supplied to the host without a raw backend.
At this stage the Linux factory still selected the in-process backend. KH-04
now switches new builds to the helper; the installed copy is not migrated yet.

The following design gates are implemented and covered by the tests below:

- Add an explicit gesture-source seam. `IKeyboardBackend.Start` currently
  sends raw key events into the desktop Chordl processor; implementing that
  contract by forwarding remote raw events would defeat the security goal.
- Capture clipboard-generation and foreground-origin context at the correct
  boundary for native copies. The helper cannot read the clipboard, and a
  Press notification arriving after the clipboard changed must not lose the
  captured copy. Define gesture correlation across Shift changes, timer/key-up
  races, and reconnects before freezing the protocol.
- Publish paste policy ahead of time, including lane Replay/restoration state,
  file views, own-window focus, pause, tutorial, and hold calibration. Specify
  what happens when policy is stale; never wait for an IPC reply on a tap.
- Detect effective hotkey configurations that differ from the helper's fixed
  bindings. Custom keys/dispatch modes must not silently change or expand the
  helper's capabilities; define supported changes and explicit diagnostics.
- Carry timing updates, hold-ring start/end, action dispatch, clipboard restore,
  and successful/failed injection acknowledgements through this seam.
- Gate on the existing copy/cut, Replay, Compose, pass-through, focus, and
  tutorial regressions, plus helper-driven equivalents. Windows keeps its hook.

### Protocol and workflow decisions

- Draft protocol **v2 is 40 bytes**, superseding KH-01's initial v1 format.
  It adds a physical-combo id, opaque desktop-context id, and monotonic start
  timestamp. Shift changes restart the hold counter without replacing the
  original copy's context or combo identity. A delayed Hold arriving after End
  remains associated with its original copy rather than a newer press.
- The desktop samples clipboard-generation, lazy capture origin, foreground
  target, focus policy, and measurement state before publishing a context.
  Only its opaque id, timestamp, lease, policy bits, and measurement flag cross
  into the helper. Clipboard tokens, clipboard content, and foreground metadata
  stay inside Zetl. Explicitly unknown foreground targets remain unknown.
- Context refresh runs every 50 ms with a 250 ms helper lease. On receipt of a
  gesture, the desktop uses the newest locally observed snapshot that predates
  the helper's key-down timestamp, never a token read after the copy happened.
  Both peers must run on the same Linux machine/monotonic clock. Unknown ids,
  invalid ordering, or context older than 500 ms at key-down end the connection.
  This fixes delayed-notification loss; sampling is **not** an atomic transaction
  with clipboard ownership. Real-device clipboard/focus timing remains a
  KH-03/KH-05 gate, including changes between a sample and the physical key.
- Native tap replay remains inside the helper. A Tap explicitly reports whether
  the helper intercepted it. If it did and the current app/focus policy declines
  the action, Zetl sends exactly one acknowledged native chord. If the helper
  already replayed it, Zetl can observe pass-through but cannot consume a newly
  activated Replay queue or inject another paste. Stale policy favors native
  behavior rather than consuming a note twice.
- Expired context cannot arm a new gesture: it requests device release. The
  service must recreate/re-arm at an all-keys-up boundary. A fresh context does
  not revive the stopped engine over a held key. Authorization/revocation is
  independent of this freshness lease and still belongs to the service.
- Remote automatic capture waits for an explicit tap confirmation. A local
  timeout cannot turn a delayed Hold notification into an automatic capture.
  Pending captures are correlated by combo id, can follow a Shift change, and
  are removed on confirmed tap/claim. Completed taps do not retain picture
  snapshots in a gesture history. Disconnect cancels unresolved gestures.
- Replies correlate with their own request ids. Injection completes only on
  the service's actual result; refusal returns false, and a missing reply ends
  the connection. At most 32 requests, 256 metadata samples, and 64 unresolved
  gestures are retained. The transport must enqueue without blocking and close
  without joining its own callback thread; KH-03 implements that transport.
- Timing changes have an explicit command. Start reports the helper's effective
  hold threshold, End reports physical elapsed time for calibration, and
  `HoldCounterStopped` ends progress when Ctrl is released before a TapOnly
  target's key-up. Calibration/tutorial measurement suppress capture and Replay
  while preserving native taps. Existing app pause-through-measurement behavior
  is supported; device suspension/re-arm is KH-03's lifecycle operation.
- Edited shortcut bindings outside the helper's fixed twenty are rejected with
  setup guidance. Hold-action routing remains editable in the desktop. There is
  no silent fallback that grants the helper arbitrary subscriptions.

### Validation

- 35 new cases, including four copy/cut/lane combinations, delayed notifications
  and holds, private copies, changing Shift, stale focus/Replay policy, real
  injection refusal/timeout, Compose, pass-through, popup holds, measurement,
  hotkey compatibility, leases, local-adapter parity, and early Ctrl release.
- The 66 helper/source tests pass on Windows and AerynOS. The full Windows
  Release suite passes **1,940 tests, 23 existing skips, zero failures**.
- Protocol-v2 NativeAOT compilation on AerynOS has no AOT/trim warnings; all 20
  no-device Unix-socket/router checks pass. The local test transport encodes and
  decodes real protocol packets but intentionally has no physical-device mode.
- Reports and logs: ignored `artifacts/test-results/key-helper-kh02/` and
  `artifacts/analysis/key-helper-kh02/`; remote build
  `/tmp/zetl-key-helper-kh02.cStRHI`. Neither installed app nor keyboard/device
  permissions changed. Privileged service installation is still KH-04.

## KH-03: Device-owning service

Implemented October 23, 2026 as a tested daemon/transport, **not an installed
service or permission migration**. `Zetl.KeyHelper.Service` compiles the existing
kernel backend and Chordl engine without referencing desktop/runtime assemblies.
The shared source list also builds its separate NativeAOT kernel test harness.

- One authorized socket connection owns devices. Additional clients are
  rejected immediately. Hello has a 2-second deadline, subsequent fixed-size
  reads 1 second, writes 250 ms. The daemon's outgoing queue holds 64 packets;
  the app transport holds 32. Input callbacks only enqueue; they never wait for
  an app/socket reply. Commands run on one owner loop, and one writer orders
  replies and gesture notifications.
- Devices are not opened until the first valid context arrives. The daemon
  uses the stock bindings, local native tap replay, and acknowledged allowlisted
  injection. Startup first obtains a bounded initial authorization sample so
  the client queued by socket activation is not rejected before the monitor ran.
- The executable accepts only systemd's inherited listening descriptor at
  `/run/zetl-key-helper/control.sock`. It requires a root-owned socket, parents
  owned by root without group/other write access, and a root-owned native
  executable with the same parent restrictions. Symlinks are rejected. A JIT
  `dotnet` host cannot substitute for verifying the actual executable.
- `ZetlUnixKeyHelperTransport` uses that fixed path, validates the parent/socket
  ownership and the server's `SO_PEERCRED` uid, and supplies only gesture packets
  to the KH-02 source. The listener must be created by systemd as root, before
  the daemon runs under its dedicated account; the peer credential belongs to
  the process that called `listen`. No user path/uid override is exposed through
  settings, environment, or the production command line. Installation and
  environment/library hardening remain KH-04.
- A separate worker samples logind every 50 ms after each query. Input callbacks
  read immutable samples with a 350 ms freshness limit; they never call D-Bus.
  A 25 ms watchdog revokes stale/unauthorized connections even with no keys or
  client requests. A generation records observed lock, session, metadata, and
  freshness changes: a later unlock/recovery cannot revive an old connection
  if the watchdog missed an intermediate sample. Polling still has a detection
  window; `LockedHint` remains desktop-reported, requiring the KH-05 desktop audit.
- A connection also compares Linux `CLOCK_BOOTTIME` with the monotonic gesture
  clock. An offset change of 100 ms revokes it across suspend/resume even if its
  monotonic policy lease still appears fresh. Unit tests simulate that offset;
  actually suspending the desktop remains KH-05.
- Disconnect, malformed/order violations, queue overflow, failed injection,
  suspension, backend panic/failure, expired policy, authorization loss, listener
  failure, and service shutdown close the connection and discard queued output.
  The owner stops Chordl, releases virtual keys, and disposes all grabs before
  accepting a replacement. Callbacks only signal shutdown; they never join the
  reader from inside Chordl. A new connection must supply Hello/context again;
  the existing all-keys-up/settle gate controls device acquisition.
- **Seat policy: seat0 only.** Devices must be initialized in udev; absent
  `ID_SEAT` means seat0, while other seats and lookup errors are denied. The
  backend checks before opening, before grabbing, and during operation; a node
  moved to another seat is released. Physical devices only in production.
  Remote/greeter/inactive/locked sessions never authorize. Multiple seats and
  non-logind systems are intentionally unsupported in this implementation.

### Validation

- 34 new cases cover ownership/type/mode checks, seat filtering, initial/stale
  metadata, persistent revocation, real fragmented Unix sockets, single-client
  ownership, idle/partial-frame deadlines, malformed/replayed requests, slow
  readers, lifecycle cleanup, listener failure, simulated resume, and the actual
  transport/source/service path with native replay and injection refusal.
- All **100 helper/source/service cases pass on AerynOS**. Windows runs the
  portable checks and skips the 12 Linux socket cases; the full Release suite
  passes **1,962 tests, 35 platform/probe skips, zero failures**.
- The daemon and both harnesses publish as NativeAOT on AerynOS with warnings
  treated as errors and no AOT/trim warnings. The original no-device harness
  still passes all 20 boundary checks, including denial of the actual locked
  desktop.
- `LinuxKeyHelperServiceProbe --synthetic-only` uses real evdev/uinput and the
  production backend/service. Before injecting any key, it grabs the helper's
  output. A unique synthetic input name is the only accepted keyboard. It
  verifies ordinary forwarding, native tap replay, held gestures, virtual-key
  release, and grab release across nine scenarios: disconnect, lock, session
  switch, missing metadata, policy expiry, suspension command, panic, service
  cancellation, and device-seat reassignment. Reconnect with Ctrl still held
  stays ungrabbed until all keys are released. Even cleanup key-ups are captured
  on the raw synthetic input before emission.
- Synthetic authorization/seat transitions are injected test metadata, not
  changes to the real desktop's lock state or udev rules. The production daemon's
  signal registrations, root-owned socket activation, physical keyboards,
  multi-user desktop transitions, actual sleep, and forced process termination
  still require KH-04/KH-05 deployment/hardware checks.
- Evidence: ignored `artifacts/analysis/key-helper-kh03/` and
  `artifacts/test-results/key-helper-kh03/`; disposable remote build
  `/tmp/zetl-key-helper-kh03.UJn7Mi`. No installed app, services, user groups,
  device rules, or physical keyboard grabs were changed.

## KH-04: Installation and migration

**Deployment and permission migration verified on AerynOS/KDE Wayland on
October 24, 2026.** The additional hardware/platform matrix remains KH-05.

Implementation prepared October 23, 2026. Attended system installation,
physical testing, and human-account permission migration were subsequently
verified on AerynOS on October 24; see the validation record below.

- New Linux builds select the trusted helper source. Missing/invalid/incompatible
  helpers produce setup guidance; there is no implicit raw fallback. The existing
  `--allow-injected-input-for-testing` switch still needs a disposable profile
  and explicitly selects the developer backend. Windows keeps its local hook.
- Disconnection cancels pending gestures, marks the tray off, and leaves a
  **Reconnect Shortcuts** menu action. Reconnect disposes the prior source and
  makes a fresh connection/context. An explicit reconnect can retry a closing
  service up to three times, only before Hello was accepted. An armed connection
  is never blindly retried. Protocol 3 adds automatic restoration only after an
  authenticated same-session lock notice and a subsequent active/unlocked check.
  Panic, other session loss, and unknown disconnects stay off until the user
  reconnects. Injection failures are never retried.
- The standalone NativeAOT payload includes service/socket units, sysusers,
  module-load and dedicated uinput rules, installer, license, and an exact
  SHA256 manifest. Both the Linux bundle and AppImage include it. AppImage
  entrypoints cover installation, status, rollback, and uninstall without needing
  to keep an AppImage mounted while the privileged service runs.
- Installation now uses `/var/lib/zetl-key-helper` and root-owned `/etc` assets
  (the November 18 persistence repair migrates the former `/usr/libexec` location).
  It refuses symlink/writable destinations and unmanaged conflicting assets,
  stages before swapping, keeps a previous payload, and restores files/history
  after a failed swap. Live recovery also attempts to restore service enablement
  and saved uinput ownership/ACLs. A locked system account is created, never a
  human device-group grant. Existing login accounts cannot be reused as the helper.
- The unit drops capabilities and uses NoNewPrivileges, ProtectSystem/Home,
  PrivateTmp/Network, AF_UNIX-only sockets, device cgroup restrictions, MDWE,
  a syscall filter, and task/fd limits. Only input character devices and uinput
  are allowed beyond standard pseudo-devices. PrivateDevices is deliberately
  disabled because it hides the required hardware. Loader/managed-startup/D-Bus
  address variables are stripped; no user EnvironmentFile or settings are loaded.
- Library audit: no RPATH/RUNPATH, only libc/libm/ELF loader in DT_NEEDED;
  libsystemd and its system dependencies are loaded for public identity/udev APIs.
  An isolated startup exposed implicit ICU loading despite NativeAOT. Invariant
  globalization removes it from the daemon and both ASCII-only harnesses.
  The boundary harness's end-of-run working set fell from about 36.5 MiB to
  about 7.2 MiB; this is still a short-lived harness, not an idle-service benchmark.
- `Zetl --audit-linux-input-access` opens/closes handles without reading events,
  grabbing keyboards, or creating uinput devices. It distinguishes remaining
  keyboard-read and uinput-write grants and fails inconclusively on missing
  metadata. The migration guide requires a fresh login/restart and successful
  helper shortcuts alongside denied direct device access.

### Validation and remaining gates

- Full Windows Release suite: **1,977 passed, 37 platform/probe skips, zero
  failures**. **123** helper/reconnect/tray/audit cases pass on AerynOS, including
  native replay/injection, explicit reconnect and armed-session retry guards,
  protocol diagnostics, factory selection, and permission-audit outcomes.
- Both invariant-globalization NativeAOT harnesses build without AOT/trim
  warnings and retain all **20** boundary and **119** synthetic kernel checks.
  Test fixtures now wait for complete session cleanup, not just a backend-dispose
  callback, before claiming a replacement can connect.
- **13** rootless offline installer tests cover install/update/rollback/uninstall,
  manifest tampering, unsafe/unmanaged destinations, account collisions, systemd
  unit verification, and a real read-only-mount failure after the payload swap.
  Recovery preserves both the active payload and its previous rollback history.
- **5** isolated production-bootstrap scenarios run the real installed daemon
  under its staged non-root uid, with root-owned fixed-path listener/fd 3 and
  executable-memory protection. They verify root listener peer credentials,
  metadata denial, orderly SIGTERM/SIGINT/SIGHUP, and rejection of writable
  executable/socket parents. The chroot has no input/uinput devices or logind
  session and cannot authorize a desktop client. These do not execute the full
  systemd sandbox on host hardware.
- The full bundle and AppImage publish successfully. **4** AppImage checks cover
  both app versions, offline helper install/update/status, rollback, and uninstall.
  Build-only CLI calls use isolated extraction caches and never launch a GUI.
- Evidence is in ignored `artifacts/analysis/key-helper-kh04/` and
  `artifacts/test-results/key-helper-kh04/`; remote build directory
  `/tmp/zetl-key-helper-kh04.b7z5rh`. The original unattended validation did not
  change live services, human groups, device permissions, or the app profile.
- Attended installation on Aeryn exposed an ACL migration bug: udev's mode 0660
  can coexist with an ACL group entry of `---` and a mask of `rw-`. Removing named
  entries with `setfacl -b` then produces mode 0600. The installer now replaces
  the ACL with the intended three base entries and uses physical ACL restoration
  on rollback. A disposable-file reproduction and all 13 installer tests pass.
  The live retry succeeded: socket/service are active, `/dev/uinput` is
  `root:zetl-key-helper:660`, and no named user ACL remains. A disposable-profile
  client was used before the persistent installation and membership migration
  described below.
  The first directory-bundle retry contained this installer correction; the
  complete corrected packages have since been rebuilt as described below.
- The first graphical client then exposed synchronization-context capture in
  the packet reader: synchronous desktop startup blocked the UI thread while
  both asynchronous read continuations could require that same thread. Both
  reads now avoid capturing the caller's context. Two regression cases time out
  before the fix and pass afterward, covering delayed first-byte and remainder
  reads. Targeted checks pass on Linux (96) and Windows (83, 13 Linux skips).
  A separately published test client under
  `/home/lukas/zetl-test-desk-20261024/client-fix` now completes the live handshake;
  the real helper has taken both physical Keychron keyboard nodes. Physical
  behavior was then checked in the attended steps below. The initial bundle and
  AppImage lacked this packet-reader correction; the rebuilt packages include it.
- Ordinary physical typing passed on the Keychron keyboard, including nearly
  every key except the function keys. Timing then exposed an unintended client
  disconnect after roughly 13 seconds: dictionary enumeration was being used
  as insertion order when evicting the 256-sample context history. Reused slots
  caused newly received context samples to be discarded, so the next gesture
  failed its context match. A bounded FIFO now selects the oldest ID to evict.
  Regression cases at 300 and 1,024 refreshes fail before the fix and pass after;
  all 126 targeted Linux cases pass (Windows: 113 pass, 13 Linux skips).
  The corrected attended client is under `client-history-fix` in the same test
  directory. Physical timing now passes all 10 taps and 10 holds, with 275 ms
  selected and no disconnect past the history boundary. Held Ctrl+X also opens
  one blank quick note, saves with Ctrl+Enter, and advances the tour correctly.
  The user completed the full tour successfully, including copy capture,
  cut dismissal/restoration, Board, and Compose. The user also verified Replay,
  the Shift lane, alternating dual Replay, and Shift pass-through. Both-Shifts +
  Escape releases typing and leaves shortcuts off until explicit reconnect;
  lock/unlock also revokes access and requires explicit reconnect. The user
  verified both behaviors, and the helper journal confirms both releases.
  The live diagnostic helper now logs one release reason away from input
  callbacks; its NativeAOT build, 35 service cases, and 13 installer cases pass.
  The full updated Windows suite passes: 1,981 tests, 37 expected skips, no failures.
- Both complete packages were rebuilt from clean commit `0405993`: Zetl and
  Kastn identify `1.0.0-rc.3.1+0405993b58809ca2fab63347898dd8880b21124c` in
  the directory bundle and AppImage. The fresh payload passes all 13 offline
  installer checks, 5 isolated production-bootstrap scenarios, and 4 AppImage
  entrypoint checks. These packages include the ACL, packet-read, history FIFO,
  and release-diagnostic changes.
- The persistent desktop installation and matching system helper are now updated
  to that build. Before replacement, the old application, real profile, and
  desktop integration were backed up to
  `/home/lukas/zetl-backup-before-key-helper-20261024.6QNGtq`; archive checksums
  pass. A profile-file digest confirms the desktop installer did not alter the
  real profile. Existing autostart was preserved. The user verified normal-profile
  holdcuts before migration.
- `gpasswd -d lukas input` succeeded. No old `/etc/udev/rules.d/70-zetl-uinput.rules`
  was present; the helper's dedicated systemd supplementary input group remains.
  After the user's reboot (boot ID `87565988-51af-4645-b320-bd456606a2c5`), a fresh
  non-root SSH process has no `input` membership. The installed app's access audit
  returns **0**: reads of supported keyboard nodes event25/event10/event6 are
  denied, and writes to the existing `/dev/uinput` are denied. Its base ACL is
  `root:zetl-key-helper:660`, with no named user grant. Zetl and the helper start
  automatically, and the helper takes both physical Keychron nodes. The user
  then confirms ordinary typing, copy/paste, and holdcuts work after reboot.
- Validated packages survive the reboot under
  `/home/lukas/zetl-test-desk-20261024/releases/` (bundle archive and AppImage).
  A loopback-only conversation page at `http://127.0.0.1:8765` also returns at
  login. Windows speech generation plus PipeWire playback and foot server were
  used for attended instructions/terminal commands; the page has no shell-execution
  endpoint. Build/test/install/migration evidence and an audit transcript are
  saved under the ignored workspace analysis directory.
- **Still required for KH-05:** actual suspend/resume, keyboard hotplug and held-key
  startup/forced-termination cases, user switching/compositor restart, broader
  desktop/X11 coverage, and the remaining release/security review. These are not
  implied by the completed Aeryn permission migration. The separately observed
  [review/pass-through placement issue](review-bucket-placement-notes.md) is
  recorded for later work; its behavior and saved hierarchy were not changed.

Use [the attended test session](linux-key-helper-test-session.md) when available.
The installer supports an offline `--root=DIR` image for packaging/tests;
rootless user namespaces let these tests run without host administrator access.

## KH-05: Hardware and release gate

The [December 11 Bazzite deployment](linux-bazzite-test-session.md) updates its
older raw-input app to the current protocol-3 test bundle. It builds in a
rootless container and runs with SELinux enforcing, using a persistent `bin_t`
mapping for the helper and restored file contexts at final install paths.
Ordinary typing and held shortcuts are user-verified. Permission migration and a
full restart are complete: the running app has no `input` group, the direct-access
audit passes, autostart works, and the helper has zero restarts. Logs also show a
successful normal lock/unlock recovery and deep sleep/resume with subsequent
capture. Lukas reports no issues in hotplug/panic, capture/Compose/Replay and both
lanes, Kastn persistence/PDF, and sleep/resume. The controlled repeat installation
also passes with profile fingerprints unchanged, SELinux enforcing, correct
labels, and the access audit still passing. The broader release matrix remains
in that deployment record.

The [October 27 Solus GNOME deployment](linux-solus-gnome-test-session.md)
exposed a Logitech wireless keyboard with wheel/volume axes that the original
keyboard-only filter skipped. The targeted accessory-forwarding fix passes the
kernel probe and is installed there. The user confirms normal typing, mouse
behavior, and Replay work. Its legacy input-group migration, broader lifecycle,
and Kastn regression checks are deferred: Lukas clarified on November 18 that
this was a one-off job, not a required release-test machine. The spare test drive
can provide equivalent desktop coverage. See the current checkpoint above.

The [December 12 Mint deployment](linux-mint-test-session.md) passes the full
Cinnamon/X11 tour and reboot/autostart with NVIDIA's driver. Its post-reboot
audit found a named uinput ACL from systemd 255 interpreting `TAG-=` as a grant
in a static-node rule. The corrected packaging passes a real-daemon isolated
regression probe and is installed; the fresh access audit now passes, with the
helper active and the app matching Cinnamon's session. A subsequent reboot
also passes the access audit, with no static uaccess marker and zero helper
restarts. Lock/unlock permission persistence verification remains pending.
Mint's suspend test resumes the desktop, but the helper's desktop-context lease
expires as sleep begins and shortcuts require manual tray reconnect. The user
confirms reconnect restores them; logs corroborate the sleep/lease/reconnect
sequence and the post-resume access audit still passes. Automatic suspend
recovery was an open platform finding, distinct from AerynOS's kernel panic.
The subsequent protocol-4 candidate explicitly identifies sleep preparation,
uses a bounded logind delay inhibitor to release devices before the desktop is
frozen, and reconnects only after the same session is awake and unlocked. Full
Linux/Windows suites and real socket sleep/panic tests pass; the matching update
is installed on Mint and its live inhibitor, IPC connection, and access audit
verify. The first physical attempt exposed a slow desktop-context query before
the first policy packet; collecting a fresh bounded context before opening the
transport fixes that startup race. The revised candidate passes repeated normal
suspend/resume and preserves physical panic release across sleep, with explicit
manual reconnect afterward. Both full platform suites pass (2,059 cases each).
See
the deployment record for exact tests and retained installer-test limitations.
The two previously failing offline rollback cases exposed an installer cleanup
bug: skipping an unchanged asset could return the status of the failed update
and interrupt recovery. RC 3.2 returns success explicitly for an unchanged
asset. All 21 Mint offline installer cases pass, including both failure
injections and rollback to the actual protocol-3 helper.

- Native typing and tap latency, held copy/cut, both lanes, Replay and Compose,
  custom timing, calibration, and focus behavior under actual use.
- Multiple keyboard nodes, hotplug, held-key startup, exception, orderly stop,
  forced termination, backpressure, panic release, and immediate re-grab.
- Lock/unlock, switching users, logout/login, suspend/resume, and compositor
  restart on supported Wayland and X11 desktops.
- Audit protocol parsing, session authorization, device filtering, injection
  limits, service ownership, and downgrade/rollback before normal use.

## Primary references

Reproduce the no-device NativeAOT check from a Linux checkout:

```bash
dotnet publish tools/LinuxKeyHelperProbe/LinuxKeyHelperProbe.csproj -c Release -r linux-x64 -o artifacts/key-helper-probe
./artifacts/key-helper-probe/LinuxKeyHelperProbe --self-test
```

Build the device-owning daemon and run its isolated kernel checks on Linux:

```bash
dotnet publish Zetl.KeyHelper.Service/Zetl.KeyHelper.Service.csproj -c Release -r linux-x64 -o artifacts/key-helper-service
dotnet publish tools/LinuxKeyHelperServiceProbe/LinuxKeyHelperServiceProbe.csproj -c Release -r linux-x64 -o artifacts/key-helper-service-probe
./artifacts/key-helper-service-probe/LinuxKeyHelperServiceProbe --synthetic-only
```

The synthetic probe needs access to evdev/uinput; do not grant those permissions
to an ordinary desktop account just to run it. Production has no synthetic or
arbitrary-device CLI mode. Root-owned installed socket/service units are KH-04.

The logind integration check requires an existing local graphical session;
it does not unlock that session or modify it. Locked desktops must be denied.

- [Linux Unix sockets and SO_PEERCRED](https://man7.org/linux/man-pages/man7/unix.7.html)
- [systemd active-seat lookup](https://www.freedesktop.org/software/systemd/man/latest/sd_seat_get_active.html)
- [logind session properties, including LockedHint](https://freedesktop.org/software/systemd/man/latest/org.freedesktop.login1.html)
- [systemd socket descriptor validation](https://www.freedesktop.org/software/systemd/man/latest/sd_is_socket_unix.html)
- [systemd seat assignment and ID_SEAT](https://www.freedesktop.org/software/systemd/man/latest/sd-login.html)
- [Linux statx ownership and type fields](https://man7.org/linux/man-pages/man2/statx.2.html)
- [NativeAOT deployment](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)
