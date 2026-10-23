# Linux Key Helper Worklist

Started October 23, 2026 on `codex/linux-key-helper`, following Priority 5 in
[`linux-roadmap.md`](linux-roadmap.md). The goal is to remove the desktop
user's need for the `input` group without changing Zetl's tap/hold behavior.

## KH-01: Boundary, authorization, and NativeAOT harness

Implemented as a foundation, **not an installed service or app migration**.

- `Zetl.KeyHelper` depends only on Chordl. No Avalonia, clipboard, user state,
  plugin loading, or user-supplied configuration loader is reachable here.
- A versioned 24-byte protocol carries Hello, cached paste policy, allowlisted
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

## KH-03: Device-owning service

- Add a daemon host using the real Linux backend and the KH-01 engine.
  One authorized connection, bounded handshake/read/write deadlines, bounded
  queues, and serialized connection state are required.
- Use a system-owned socket directory and executable. Verify the service peer
  from the app too; a user-controlled socket path must not impersonate it.
- On disconnect, overload, policy suspension, panic, session lock/switch,
  metadata failure, or service termination, release virtual keys and all grabs.
  Discard queued events and close the revoked connection before reauthorizing.
  Re-arm only with a new valid session and an all-keys-up boundary.
- Monitor session changes independently of requests. Decide and test the seat
  policy, lock detection, multi-seat filtering, and remote-session behavior.
  Do not grab every seat's keyboards for one authorized desktop user.
- Test only synthetic devices whose output is captured by the harness before
  involving physical keyboards. The existing Zetl process must not compete
  with the test service for physical devices.

## KH-04: Installation and migration

- Root-owned NativeAOT executable, dedicated service account, minimal input
  device access, restrictive systemd unit, no user-controlled environment or
  executable/configuration inputs. Audit dynamic-library loading as well.
- Ship a versioned protocol and clear mismatch/setup diagnostics.
- Add package/AppImage helper installation, update, rollback, and uninstall.
  Aeryn's SSH account currently cannot use noninteractive sudo; privileged
  installation needs a separate attended deployment step after testing.
- Only after the service works, remove the desktop user's `input` membership
  and broad uinput rule. Verify that the desktop app and another unprivileged
  process cannot open input devices while shortcuts still work.
- Decide whether a physical-device developer fallback remains; never silently
  fall back to broad device access in the normal installed application.

## KH-05: Hardware and release gate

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

The logind integration check requires an existing local graphical session;
it does not unlock that session or modify it. Locked desktops must be denied.

- [Linux Unix sockets and SO_PEERCRED](https://man7.org/linux/man-pages/man7/unix.7.html)
- [systemd active-seat lookup](https://www.freedesktop.org/software/systemd/man/latest/sd_seat_get_active.html)
- [logind session properties, including LockedHint](https://freedesktop.org/software/systemd/man/latest/org.freedesktop.login1.html)
- [NativeAOT deployment](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)
