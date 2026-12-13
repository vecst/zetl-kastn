# Ubuntu deployment — December 11, 2026

## Environment

- Fresh test desktop: `lukas@10.0.0.180`, Ubuntu 26.04.1 LTS, x86_64.
- GNOME Shell 50.1, Ubuntu Wayland session; kernel `7.0.0-48-generic`.
- NVIDIA GeForce RTX 4070 Ti, NVIDIA driver `620.73.04`.
- Keychron C2 Pro keyboard. The desktop account has no `input` membership.
- Ubuntu's AppIndicator extension is enabled. AppArmor remains enabled.

## Installation and machine checks

Reused the exact Bazzite-tested bundle from
`artifacts/bazzite-20261211/Zetl-linux-test-20261211.tar.gz`, SHA256
`b40861a1245c46ae7f9081f0f68f546de8a16f7ab9d3a53569731d4b351fdb4f`.
The archive, app manifest, and helper manifest all verified on Ubuntu. Zetl and
Kastn identify `1.0.0-rc.3.1+027face3.linux-test.20261211`; the native helper
reports protocol 3. No rebuild or .NET installation was needed.

Lukas authenticated the prepared installer in a Ptyxis terminal. It completed
with exit 0, installed the helper under `/var/lib/zetl-key-helper`, installed the
apps under `~/.local/share/zetl`, and configured XDG autostart. The staging
directory, installer log, and pre-install backup directory are under
`/home/lukas/zetl-test-20261211/`.

- Helper executable is root-owned, mode 0755. The service runs as the dedicated
  `zetl-key-helper` account, is active, and has zero restarts at initial check.
- The helper socket is enabled. Its journal confirms acquisition of both
  physical Keychron keyboard nodes.
- The ordinary-user input audit passes: supported keyboard reads and uinput
  writes are denied, including from a fresh SSH process after startup.
- The running app is UID 1000 with no `input` membership.
- Zetl connects through X11's CLIPBOARD selection on GNOME Wayland and loads
  all 20 shortcut definitions. No clipboard-manager Wayland protocol is offered
  by this compositor; the log records the X11 fallback.
- Lukas confirmed Zetl is up.

## Attended tour — passed

Lukas completed the entire tour and reported that everything worked and looked
great. The diagnostics log corroborates the complete sequence: hold calibration,
saved Quick Note, saved copy capture, cut cancellation with restored text, Board,
Compose paste, indicator step, and `Tutorial closed: Completed` at 23:09:52.
The inspected app/helper logs contain no reported errors, and the helper remains
active with zero restarts after the tour.

This is a passing attended tour checkpoint. The tour runs inside Zetl's X11
window; it does not establish cross-application native Wayland clipboard or
focus behavior. Subsequent logs show held Ctrl+X opening and cancelling capture
from a Wayland window, but no saved native-app capture was established there.

## Kastn connection mismatch — resolved

Kastn launched from GNOME's menu could not reach the initial Zetl process.
Zetl had inherited `XDG_SESSION_ID=13` from the SSH-launched installer terminal;
GNOME's app-menu Kastn had no XDG session ID and used the DISPLAY fallback.
The IPC endpoint hashes therefore differed (`7d8d5c3a490e7c47` versus
`02802c4a84cec301`), while the single-instance mutex correctly prevented a
second Zetl. Both installed executables were present and matched versions.

Backed up the profile to
`/home/lukas/zetl-test-20261211/before-desktop-relaunch-20261211-231807.tar.gz`,
stopped the initial Zetl process, and launched the same installed binary through
the desktop user manager using a transient `systemd-run --user` unit.
The already-running Kastn automatically connected: Zetl logged
`IPC client 1 connected as 'Kastn' (subscribe=True)` at 23:18:08.
The helper remained active with zero restarts. The attended installation script
now uses the desktop user manager for its final launch, avoiding inherited SSH
session metadata. No application binary or persistent autostart change was
needed for this repair. The transient unit is not enabled for subsequent boots;
the installed XDG autostart entry remains responsible for login startup.

The post-tour logs also show a saved image capture from a Wayland window at
23:15:32, and lock pause/unlock restoration at 23:12:12/23:12:49. These observations
add native-app image and normal unlock evidence; they do not establish all
clipboard/focus or repeated-lock/panic cases.

## Kastn workflow and PDF export

Lukas confirmed Kastn works after the desktop relaunch, captured an Ubuntu Help
page, and exported `/home/lukas/Test.pdf`. The subsequent diagnostics show live
project reads and edits flowing between Kastn and Zetl.

Copied the PDF to `artifacts/ubuntu-20261211/Test.pdf` and verified its SHA256
against Ubuntu:
`18a58e0b3717faf30c2b8fded4122ed59af1e539e423a742d1d62ec9786341c0`.
The 42,751-byte PDF is two US Letter pages, produced by PDFsharp/MigraDoc 6.1.1.
Both pages render successfully in Poppler; body text, section headings, and
separator rules are legible without clipping or overlapping text. Regular and
bold Liberation Sans fonts are embedded/subsetted, and text extraction works.
This is a text-only document, so this export does not establish image export.

Functional PDF export passes. One pagination polish issue remains: the
`System menu` heading and separator end page 1 while the section body starts
page 2. Keep the heading with its first body paragraph in a future layout fix.
The original Ubuntu file was not modified. Kastn persistence across a complete
app restart/reboot is still pending.

## Attended checks still pending

Verify native Wayland text/image capture, cross-application Compose/Replay and
clipboard restoration, both lanes, hold-indicator focus/panel behavior outside
the tour, keyboard hotplug, repeated lock/unlock, panic preservation, Kastn
persistence/PDF, and reboot/autostart. Startup configuration alone does not
establish reboot/autostart success. Suspend/resume and repeat-install checks can
follow on this installation when appropriate. These remain pending checks.
