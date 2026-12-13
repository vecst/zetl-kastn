# Bazzite deployment — December 11, 2026

## Environment and starting point

- Test desktop: `lukas@10.0.0.115`, Bazzite 44.20261002.0 Kinoite,
  `bazzite-nvidia-open`, kernel `7.2.8-ogc5.1.fc44.x86_64`, KDE Wayland.
- This is the same physical machine used for the AerynOS tests, booted into the
  spare-drive Bazzite installation. The AerynOS files/build host are unavailable
  while Bazzite is running; no OS switch was needed for this update.
- The previous app ran from `/var/home/lukas/zetl-test-30` and identified
  `1.0.0-rc.3+3f374394689382029e201d06c66b88575aaae6ea`. Its XDG autostart entry
  named that test directory. There was no installed system helper.
- The account had supplementary `input` membership from the old Zetl setup,
  and `/dev/uinput` initially granted a named ACL to Lukas. SELinux was enforcing.

## Build and installation

The current `codex/linux-startup-repair` working source includes the protocol-3
helper, same-session unlock recovery, persistent helper installation, and the
hold-indicator panel fix. Zetl and Kastn were published as matching self-contained
applications identifying `1.0.0-rc.3.1+027face3.linux-test.20261211`. This is a local
test build, not a new tagged release.

The build ran in a disposable rootless Podman container, without changing the
read-only OS image. Microsoft's SDK image used .NET SDK 10.0.405 and runtime
10.0.16, with clang/zlib development tools installed only inside the container.
The exact image ID/digests are recorded in the staging logs.

SELinux's default label for the helper path was `var_lib_t`. The attended setup
registered the exact persistent executable mapping:

```bash
sudo semanage fcontext -a -t bin_t /var/lib/zetl-key-helper/zetl-key-helper
```

The helper installer now restores configured labels on its final helper and
system assets after copying or rollback, rather than retaining staging labels.
The installed native helper is root-owned, mode 0755, and labeled `bin_t`.
SELinux remains enforcing; the service runs as its dedicated helper account
in Fedora's generic `unconfined_service_t` domain with the existing systemd
sandbox. No OS image unlock or package layering was used.

Lukas authenticated the system installation in Konsole. Zetl and Kastn are now
installed under `~/.local/share/zetl`, with user menu/command entries and autostart
updated to that location. The old test directory remains available. The old app,
profile, and integration entries were backed up to:

```text
/home/lukas/zetl-update-20261211/before-update-20261211-205036/
```

## Validation

- Both published applications run on Bazzite and report the matching test version.
- The NativeAOT helper reports protocol 3; all payload manifest hashes match.
- Rootless offline installer suite: 20 passed, one optional protocol-2-binary
  downgrade test skipped because that prior native helper was unavailable.
- Five isolated production-bootstrap scenarios passed, covering signal shutdown
  and ownership rejection without opening physical input devices.
- The installed socket is enabled and the helper is active with no restarts.
  Its journal confirms acquisition of both physical Keychron C2 Pro keyboard nodes.
- Zetl connects through `ext-data-control-v1` and loads all 20 shortcuts.
- Lukas confirmed ordinary typing and held shortcuts work. Logs confirm a held
  Ctrl+X capture and a held Ctrl+B Board opening after the update.

Build source, bundle, terminal commands, image identity, and logs are retained
under `/home/lukas/zetl-update-20261211/`.

## Permission migration and remaining checks

The first post-install audit returned 1: uinput writes were denied, but keyboard
read access remained through the old `input` membership. The installer did not
remove human account memberships automatically. Lukas confirmed this grant was
only for Zetl and authorized its removal. The attended `gpasswd -d lukas input`
completed with exit 0, leaving `input:x:104:` and account groups `lukas wheel`.
A fresh SSH process has no `input` membership, and its access audit returns 0:
reads of both Keychron nodes are denied and uinput writes are denied. The helper
remains active with no restarts.

Lukas performed a full restart (boot at 20:57:42 on December 11) and confirmed
everything still works and runs well. Post-restart verification passes:

- Zetl started automatically from the new installed location and reports the
  December 11 test version.
- Both the fresh SSH process and the running Zetl process have groups 10/1000
  (`wheel`/`lukas`), with no `input` membership.
- The ordinary-user audit returns 0: all candidate keyboard reads and uinput
  writes are denied.
- The helper socket is enabled; the service is active with zero restarts.
- SELinux remains enforcing.
- Logs confirm successful held capture and Board actions after reboot. They also
  show a normal lock pause at 21:04:29 and automatic restoration at 21:04:42.

The Bazzite update, permission migration, reboot/autostart, and post-reboot basic
shortcut checks are passed. The normal lock/unlock path is also observed working;
that observation is not a full repeated-lock/panic test.

## Attended exit checklist

Lukas completed the proposed checklist except repeat installation and explicitly
reported that everything was good, with no problems:

- Hotplug and panic-release behavior, including manual re-arm after panic.
- Multiline/picture capture, Compose, Replay order and clipboard restoration,
  and the normal/Shift lanes.
- Kastn editing/persistence and a small PDF export.
- Bazzite suspend/resume. The kernel confirms `PM: suspend entry (deep)` at
  21:19:58 and `PM: suspend exit` at 21:20:11. Zetl paused at lock, restored
  shortcuts at 21:20:33, and captured a held Ctrl+X note at 21:20:36–41.

These workflow outcomes are attended user reports; the suspend and subsequent
shortcut sequence also has kernel/app-log evidence. The successful Bazzite
resume result is independent of the AerynOS NVIDIA resume-panic limitation.

The controlled repeat-install test,
`/home/lukas/zetl-update-20261211/reinstall-bazzite.sh`, also passed. It completed
at 21:25:22 with exit 0 after backing up the current app/profile to
`/home/lukas/zetl-update-20261211/before-reinstall-20261211-212520/`.
All eight profile files were byte-for-byte unchanged across both installers,
checked before reopening the apps. The reinstalled helper remained root-owned,
mode 0755, correctly labeled `bin_t`, and active with zero restarts. SELinux
remained enforcing, autostart/socket enablement was preserved, and the access
audit still returned 0. The prior helper payload was retained for rollback.
Lukas confirmed both apps reopened and ran normally; subsequent logs confirm
held Ctrl+X capture and Ctrl+B Board actions.

All five items in this Bazzite exit checklist are passed. This is an attended
platform checkpoint, not completion of the entire Linux release gate.

Before replacing the distro, the exact tested bundle, build-source snapshot,
logs/manifests/commands, and consistent pre-reinstall profile backup were copied
to the Windows worktree under `artifacts/bazzite-20261211/`. All four archives'
SHA256 hashes were verified against the Bazzite originals. The tested bundle is
`Zetl-linux-test-20261211.tar.gz`; it can be reused for the next distro so the
platform comparison uses the same binaries. These archives are ignored build/test
artifacts, separate from the repository documentation.

The broader release matrix still includes display scaling/multiple monitors,
additional session/termination scenarios, and packaging qualification beyond
this Bazzite exit checklist.
