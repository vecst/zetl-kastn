# Documentation Map

The repository documentation is organized by purpose. Roadmaps describe current
open work; design and contract documents explain stable decisions or preserve
implementation context.

## Using And Building

- [`guide.md`](guide.md) — the user guide: every Zetl and Kastn feature
- [`building.md`](building.md) — running from source, tests, publishing,
  previews, and diagnostics
- [`releases/`](releases/) — release notes, one file per release

## Current Roadmaps

- [`code-reduction-worklist.md`](code-reduction-worklist.md) — behavior-preserving
  source reduction batches, validation gates and experiment outcomes
- [`rc-code-health-worklist.md`](rc-code-health-worklist.md) — P1/P2 release
  risks, cleanup sequencing, and acceptance gates

- [`kastn-roadmap.md`](kastn-roadmap.md) — current Kastn/Zetl product work
- [`kastn-layout-discussion.md`](kastn-layout-discussion.md) — top ribbon/editor
  layout discussion, current controls, and grouping feedback
- [`linux-roadmap.md`](linux-roadmap.md) — current Linux platform work
- [`linux-key-helper-worklist.md`](linux-key-helper-worklist.md) — removal of
  account-wide input access through a dedicated key helper, with staged gates
- [`linux-key-helper-test-session.md`](linux-key-helper-test-session.md) — attended
  helper deployment, desktop checks, permission migration, and recovery
- [`linux-solus-gnome-test-session.md`](linux-solus-gnome-test-session.md) — Solus
  GNOME deployment, Logitech wheel/volume compatibility, and Replay verification
- [`linux-startup-repair-2026-11-18.md`](linux-startup-repair-2026-11-18.md) — AerynOS
  startup recovery and persistent helper installation after `/usr` replacement
- [`linux-bazzite-test-session.md`](linux-bazzite-test-session.md) — current helper
  deployment on Bazzite with SELinux enforcing and a read-only OS image
- [`linux-ubuntu-test-session.md`](linux-ubuntu-test-session.md) — fresh Ubuntu
  GNOME Wayland deployment and attended test progress
- [`linux-mint-test-session.md`](linux-mint-test-session.md) — Cinnamon X11 tour,
  reboot/autostart, and systemd 255 uinput ACL finding
- [`linux-gnome-clipboard.md`](linux-gnome-clipboard.md) — plan for GNOME's
  clipboard through a Shell extension and D-Bus, with Clipman as prior art
- [`linux-setup.md`](linux-setup.md) — installing Zetl on Linux, keyboard
  permissions, and undoing them
- [`rc-testing-workflow.md`](rc-testing-workflow.md) — ordered Windows RC gate,
  disposable-profile procedure, and failure evidence workflow
- [`windows-parity-checklist.md`](windows-parity-checklist.md) — manual Windows
  dogfood and release-candidate smoke pass

These are the authoritative places to answer “what remains?”

Ideas not yet committed to any roadmap are collected in [`ideas.md`](ideas.md).

## Product And Architecture

- [`kastn.md`](kastn.md) — product boundary between Zetl and Kastn
- [`kastn-workbench.md`](kastn-workbench.md) — current Kastn workbench behavior
- [`kastn-process.md`](kastn-process.md) — process, single-instance, reconnect,
  tray, and shutdown lifecycle
- [`linux-port.md`](linux-port.md) — Linux keyboard/UI architecture background

## Contracts And Measurements

- [`kastn-contracts.md`](kastn-contracts.md) — mutation, revision, snapshot, and
  protocol invariants
- [`kastn-ipc.md`](kastn-ipc.md) — named-pipe framing and lifecycle
- [`delta-ipc.md`](delta-ipc.md) — cursor-based project change reads, resets
  and retention; adoption plan in
  [`kastn-delta-ipc-handoff.md`](kastn-delta-ipc-handoff.md)
- [`kastn-storage-baseline.md`](kastn-storage-baseline.md) — repeatable JSON
  storage measurements
- [`kastn-rendering-performance.md`](kastn-rendering-performance.md) — large-project
  layout measurements, tree row reuse and the remaining rendering costs
- [`zetl-popup-memory.md`](zetl-popup-memory.md) — native quick-note/hold-indicator
  lifetime checks and Windows renderer memory measurements
- [`board-compose-load-measurements.md`](board-compose-load-measurements.md) —
  large Board/Compose load costs, real offscreen rendering and next optimization targets

## Focused Design Records

- [`review-bucket-placement-notes.md`](review-bucket-placement-notes.md) — attended
  JSON findings for nesting review/pass-through archives under their source;
  deferred without behavior changes
- [`code-reduction-pattern-audit.md`](code-reduction-pattern-audit.md) — cross-project
  repetition, behavior boundaries and ranked experiments for reducing total source
- [`mutation-completion-tail-review.md`](mutation-completion-tail-review.md) — CR-05
  prototype counts and the decision to retain explicit completion sequences
- [`control-pipe-lifetime-cleanup.md`](control-pipe-lifetime-cleanup.md) — shared
  listener ownership, host protocol boundaries and Windows/Unix validation
- [`board-picture-selection-investigation.md`](board-picture-selection-investigation.md) —
  VF-01 reproduction, picture layout stability and viewport test readiness
- [`zetl-app-cleanup-audit.md`](zetl-app-cleanup-audit.md) — Zetl.App file map,
  functional owners, helper reuse and source/runtime reduction candidates
- [`kastn-mainwindow-audit.md`](kastn-mainwindow-audit.md) — MainWindow ownership
  map, confirmed stale code, and the proposed cleanup sequence
- [`hold-shortcut-ideas-discussion.md`](hold-shortcut-ideas-discussion.md) — post-RC
  Hold-shortcut and portable text-interaction ideas; discussion only
- [`hold-routing-discussion.md`](hold-routing-discussion.md) — routing held
  gestures by context, file-reference slips, and move tracking; discussion only
- [`kastn-compile-split.md`](kastn-compile-split.md) — historical product
  rationale for the Zetl, Compile, and Kastn boundary
- [`kastn-ui-roadmap.md`](kastn-ui-roadmap.md) — Kastn UI work already landed
  and the remaining linked-slip/board designs
- [`kastn-templates-roadmap.md`](kastn-templates-roadmap.md) — template and
  creation-type design, including temporary consumables

- [`kastn-undo-roadmap.md`](kastn-undo-roadmap.md) — in-Kastn undo via
  client-side inverse commands, distinct from Zetl's held-Ctrl+Z undo

- [`kastn-project-board-roadmap.md`](kastn-project-board-roadmap.md) - proposed
  project-level board, workspace asset store, and cross-project link/export
  design

Focused design records are not the master project queue. Their remaining work
is summarized in [`kastn-roadmap.md`](kastn-roadmap.md).
