# Kastn And Zetl Work Map

This is the authoritative roadmap for remaining Kastn/Zetl product work.
Product direction lives in [`kastn.md`](kastn.md); current workbench behavior
lives in [`kastn-workbench.md`](kastn-workbench.md).

The October 20 behavior-preserving source reduction pass has its own
[worklist](code-reduction-worklist.md), based on the
[pattern audit](code-reduction-pattern-audit.md). It tracks maintenance batches
and measured outcomes separately from the product/release order below.

## Working Order

Agreed with Lukas on October 8, 2026. Work top to bottom on the main track; the
Linux track runs alongside at the pace of hardware testing. Ideas not listed
here wait in [`ideas.md`](ideas.md#deferred).

**Main track**

1. **Quick wins (done).** Start at login from Settings (Windows and Linux),
   remembering each lane's last Board project, `data:image` clipboard
   payloads, the recovered-draft layout, and Kastn's idle render loop.
2. **RC 3.1.** First, the fresh-Ubuntu findings (October 10, 2026): when
   keyboard access is missing, say so in a dialog with an OK button (not a
   toast the tour covers), name the fix ("restart to finish keyboard setup"
   when the user is in the `input` group on disk but Zetl isn't running with
   it, because a surviving per-user systemd manager keeps the old groups across
   log out), close Zetl after that dialog (the tour waits for working
   shortcuts), and tell
   people to restart, not log out, in the setup guide. Then ship the
   post-RC 3 branch with the quick wins: transparency and Compose wording, delta reads, the Board overwrite
   fix, the Linux keyboard and single-instance fixes, the log settings fix.
   Publish Windows and Linux builds.
3. **Release gate.** The testing half of Priority 1, the delta IPC acceptance
   matrix and measurements, the Windows parity checklist on a published build,
   and the packaging, identity, and protocol compatibility policy.
4. **Logs as their own store** (plan in [`ideas.md`](ideas.md#logs-out-of-project-storage)),
   including recording project and bucket creation. Before find, so search
   never has logs to exclude.
5. **Find** (Priority 3): the core engine, the held `Ctrl+F` popup, result
   actions and the `Ctrl+Enter` setting, then Kastn's search on the engine.
6. **`@bucket` filing** of quick notes ([`ideas.md`](ideas.md#bucket-at-the-start-of-a-note)).
7. **Calendar** landing mode, then the timeline view; both reuse find's engine.
8. **Workbench growth:** Board spacing and interaction cleanup, then Priorities
   4, 5, and 6.

**Linux track** (details in [`linux-roadmap.md`](linux-roadmap.md))

1. Checks: the `xclip` and GNOME Shell version tests on Ubuntu and Solus, and
   `Xft.dpi` after a fresh Plasma login.
2. Daily use on the box: scaling, suspend/resume and logout, settings, templates,
   and the tray menu end to end, multiple monitors.
3. The X11 selection clipboard (the lite tier for X11 sessions and GNOME); the
   GNOME Shell extension only if Lite falls short.
4. Packaging: AppImage autostart; draft the AerynOS recipe, file the package
   request when policy allows.
5. Housekeeping: the keyboard exception exit test, retire `Zetl.Linux.Spike`,
   drop the headless milestone, tick the RC items RC 3 met.
6. **Popups open on the monitor the mouse is on, everywhere** (Lukas, October
   12, 2026, after trying it on Hyprland: "that feels incredible"). Done on
   Hyprland (5a50fac). The rest, per platform, in
   [`linux-roadmap.md`](linux-roadmap.md#popups-follow-the-mouse): Windows
   (today the screen of the app you were in), X11 desktops, KDE, GNOME,
   Sway. The toast stays in the notification area.

## October 5, 2026 Checkpoint

The application cleanup and performance pass is complete on `codex/cleanup`:

- MainWindow ownership, presenters, final wiring, and dead-code audit are
  complete. The window now delegates navigation, mutations, snapshots,
  settings, creation, rendering, and application lifetime to focused owners.
- Tree, reader, Board, and inspector rendering follows the viewport. Snapshot
  updates reuse indexes and structure; picture decoding and retention are
  bounded. Large-project and many-bucket work has been exercised interactively.
- Autosave across buckets, tree drag feedback, application icons, exported PDF
  task checkboxes, and first-use tray-menu layout have been corrected.
- Latest full automated validation: 1,271 tests passed and two intentional
  latency-probe skips. The final solution build had no warnings or errors.
- Zetl uses software rendering on Windows. An isolated 100-cycle popup probe
  settled near 103 MiB working set / 33 MiB private memory, with no closed note
  windows retained after diagnostic collection. The real-profile host measured
  about 106 MiB working set / 51 MiB private memory after disabling previously
  enabled full page heap. These are different workloads, not universal limits.
  The debugging configuration repair is separate from the renderer change;
  see [`zetl-popup-memory.md`](zetl-popup-memory.md) for evidence and reproduction.

The next requested pass is the existing GitHub Pages landing page on
`gh-pages`: correct wording and simplify overlapping download/install options
while preserving its overall design and behavior.

After that, the remaining near-term work is Kastn memory measurement (startup,
project switching, pictures, and long sessions), release reliability and
published Windows smoke checks, and Board spacing/interaction polish. Global
search, Calendar, cross-project organization, and production Linux input and
clipboard support remain subsequent product work. This checkpoint does not
close the outstanding reliability items below.

## Product Invariants

- Zetl is the resident capture, Replay, Pop, and fast-output process.
- Kastn is the deliberate browsing, organizing, editing, and publishing
  workbench.
- Zetl is the sole writer to workspace and project storage.
- Kastn uses versioned local IPC, immutable snapshots, and revision-checked
  domain commands.
- Human-readable project JSON remains the canonical live store.
- Slips are the source of truth. Views and generated artifacts are projections.
- Finished and archived projects are set aside, not made immutable.

## Current Baseline

The two-application foundation is in place:

- [x] Portable state, persistence, workflow runtime, and public contracts
- [x] Serialized sole-writer project service with durable acknowledgement
- [x] Stable IDs, record revisions, project change sequences, and command
      deduplication
- [x] Current-user named-pipe IPC with reconnect and ordered change events
- [x] Kastn startup, single-instance forwarding, Zetl launch, and offline state
- [x] Coordinated tray/minimize/shutdown behavior
- [x] Live co-editing while Zetl continues capturing
- [x] Text and picture slips, picture IPC, previews, and picture-aware exports
- [x] Dual text+picture capture (spreadsheet copies keep both formats) with a
      Kastn preferred-representation toggle
- [x] Persist captured rich text privately and stage native LibreOffice Calc
      formats before HTML/plain fallbacks, including review, restart, and
      clean-export safety
- [x] Project landing cards and lifecycle actions
- [x] Bucket/slip tree, search, filters, autosave, conflict resolution, batch
      actions, soft-delete, restore, and drag-and-drop
- [x] Optional titles, Markdown formatting, alignment, lists, and document
      structure
- [x] Whole-slip font family, font size, and text color with multi-select,
      undo/redo, rich-reader, HTML, and PDF support
- [x] Per-note block kinds (paragraph / list / heading / quote / code) as a slip
      property, blessed in-body Markdown, and an export-fidelity advisory
- [x] Whole-slip bold/italic/strike as slip properties (inline emphasis stays
      typed Markdown), and one ordered undo/redo history covering the editor
- [x] Structural elements Zetl ignores: divider slips and container Group buckets
      (Table / LaTeX reserved), with multi-select drag, a drop indicator, and
      edge auto-scroll
- [x] Formatted, Plain, TSV, Markdown, HTML, and PDF views
- [x] Global and project-scoped view documents
- [x] Template catalog, authoring, project creation, and Zetl template picker
- [x] Creation types pairing templates with default views
- [x] Shared settings and live theme consumption
- [x] Reversible Active, Finished, and Archived project states
- [x] Repeatable JSON storage measurements through 20,000 slips

The current JSON baseline is recorded in
[`kastn-storage-baseline.md`](kastn-storage-baseline.md).

## High-Win Work List

Small, user-visible fixes to pull forward while the larger Board overhaul takes
shape:

- [x] Keep empty ancestor bucket headings visible when descendant slips match the
      current View.
- [x] Switch the Deleted toggle to `Read Slips` while browsing deleted slips.
- [x] Let Board Mode card edits save with `Ctrl+Enter`.
- [x] Restore/focus Kastn for the initial coordinated Quit request when Kastn is
      minimized or hidden.
- [x] Make Markdown/HTML task export idempotent: authored task syntax is not
      double-prefixed, and HTML task output uses checkbox inputs.
- [x] Keep Zetl quick Compile `Plain` and `TSV` literal while letting
      `Formatted` stage printable rich clipboard content with plain-text
      fallback.
- [ ] Tighten Board Mode spacing. (The rest of the focused overhaul — column
      state, precise drops, incremental rendering, and inline card creation —
      is landed; see the Board Mode slices.)
- [x] Group selected slips from one bucket and place a Group between its direct
      slips. The center and tree share the selection and display the saved order.
- [x] Make held `Ctrl+B` Board selection follow new captures as well as the
      remembered viewed slip. Implemented and attended Mint checks passed
      December 12. Behavior and automated coverage below.

### Board opening after capture — December 12, 2026

Lukas reports that held `Ctrl+B` appears always to return to the last viewed
slip, even after newer captures. The desired behavior follows the most recent
capture or viewing activity:

- After capturing new content, open the Board on the newest captured slip,
  with that slip visible in the list, instead of an older remembered view.
- If several things were captured, select the last capture.
- If nothing new was captured since viewing, return to the previously viewed
  slip/location. Viewing a different slip becomes the location to return to
  until a newer capture supersedes it.
- In particular, switching projects and capturing into the destination project
  should let held `Ctrl+B` show the new captures there, rather than restoring
  an older viewed slip from before that capture activity.

Implemented December 12 using successful capture notifications and per-lane,
session-only viewing history. Capture order is independent of wall-clock
timestamps. Background captures preserve an open draft until the next explicit
Board opening; selecting or returning to a Board counts as viewing. The target
slip is scrolled into view, including when it moved within its project.

Automated coverage includes Main/Shift isolation, redirected project/bucket
captures without changing activation, text/image capture, cancelled saves,
deleted targets, background editing, moved slips, and returning to an older
view. This concerns Zetl's held-shortcut Board, distinct from Kastn's separate
Board Mode UI. Lukas confirmed all three attended Mint checks: reopening an
older viewed slip, selecting the newest of two captures, and returning to an
older slip after deliberately viewing it without another capture.

### Grouping feedback — December 11, 2026

Lukas reported that groups feel awkward: after highlighting several items and
pressing **Group**, those selected items were not grouped. Investigate the
command's selection handling; the expected action is to group the highlighted
items together, preserving their relative order. This is an attended report,
not yet a reproduced or diagnosed defect.

Lukas also could not build a layout with ordinary slips before and after a
nested group of slips inside the same bucket. Desired example:

```text
Bucket
  Slip
  Slip
  Slip
  Group
    Slip
    Slip
  Slip
```

A container holding slips should be placeable between any two ordinary slips,
rather than forcing all child containers to one side of the bucket's slips.
Implemented for Group buckets. Select slips from one bucket in the center or
tree and click **Group**. The selected slips move in their original order and
the new group takes the first selected slip's place. Drag the group's tree row
above or below a slip in its parent bucket to change that position. A group
whose anchor slip is filtered out stays at the same gap in document order.

### Kastn UI/UX overhaul: top ribbon — December 12, 2026

Lukas feels Kastn is the part of the product most in need of a UI/UX overhaul.
His proposed direction is a ribbon editor/tool area across the top of the
window, freeing space on the right for the slip editor and providing more room
for additional and different tools. Lukas clarified that it should resemble
Word/LibreOffice, with all text editing tools across the top. The slip editor
stays on the right, with less clutter and more room for its content.

December 13 clarification: move File/Edit/View/Help into a far-right hamburger
menu and reuse the existing top area for a compact icon ribbon (estimated
nearly 50 pixels). The supplied annotated screenshot shows removal of the
outer workspace frame/inset to reclaim space. Use a single compact toolbar
row with menus: the pasted LibreOffice Writer toolbar is a placement reference,
not a request for two rows or its entire tool inventory. Ribbon formatting
targets the last text selection in either the center or right-hand editor,
preserving the selection and target when a toolbar tool or menu is used.
Text formatting should work on selected words inside a slip, including bold
and underline, with formatting shown directly instead of Markdown syntax.
This requires investigating the editing model as well as moving controls.
The ribbon font picker should list installed system/user fonts rather than
the fixed eight-family catalog, while retaining Default font and preserving
authored names when a project moves to a computer without that family.
Check PDF font resolution alongside this: its current family catalog is
limited even though on-screen rendering can resolve installed fonts.

Goals to preserve when discussing the design:

- Give the slip editor more usable space by moving all text editing controls
  out of the right-hand area and into the top ribbon.
- Make room for a growing set of tools without crowding the editing surface.
- Consider this alongside the selection/grouping and mixed slip/group layout
  feedback above as part of Kastn's broader interaction design.

The ribbon's exact organization, placement of non-text tools, and which details
stay beside the editor are open design choices. This records the layout
direction for discussion; it does not change the agreed working order or request
implementation yet. The current workbench documentation still describes the
existing interface.

The [layout discussion brief](kastn-layout-discussion.md) inventories the current
panes/tools, suggests a starting ribbon/editor arrangement, and lists the open
design choices. It is preparation for discussion, not an approved redesign.

## Priority 1: Reliability And Release

The system is feature-rich enough that trustworthiness now has the highest
leverage.

- [x] Opening the Zetl Board (held Ctrl+B) while editing a slip in Kastn: Kastn
      saves on focus loss just after the Board loads that slip. The Board now
      tracks the text it loaded, reloads Kastn's newer text, and never writes
      untouched text back (`ZetlBoardNoteDraft`). Verified by hand: Board edits
      reach Kastn at once, and an edit resumed in the Board saves back to it.
      True simultaneous edits would still be last-writer-wins (the Board writes
      in-process without a revision check), but Kastn saves on focus loss
      before the Board can be typed in, so no real flow reaches that today.
- [ ] Exercise simultaneous Kastn/Zetl startup races. (Real-process runs need
      a test-only isolation switch: Kastn has no data directory, so a test Kastn
      would share the user's settings, drafts, and state; and a test Zetl shares
      the single-instance lock, control channel, and keyboard grab.)
- [ ] Test Zetl restart, Kastn restart, forced termination, login, and reboot.
      (October 15, 2026: Zetl's forced termination is covered by
      `ZetlCrashRecoveryTests`, which kills a real headless host at random
      moments mid-write and checks that every project reads back as of the last
      acknowledged change or with the one in-flight change on top: over 21,000
      acknowledged changes across 1,140 kills on Windows and Linux, nothing lost.
      It found and fixed a Windows data-loss bug, below. Kastn restart, login,
      and reboot remain.)
- [x] Saved files are replaced with one atomic rename (a0c181e). `File.Replace`
      on Windows moves the old file aside before moving the new one in, so a
      kill between its steps left no `project.json`: the project vanished on the
      next start and the stale sweep then deleted its only copies. Startup now
      also restores a missing project or workspace file from the newest temp
      copy that parses, for data an older build left behind.
- [ ] Decide whether saves should flush to disk before the rename
      (`FileStream.Flush(true)`). A killed process can't lose data now, but a
      power cut or OS crash can still leave a renamed file whose contents never
      reached the disk. The cost is one disk sync per save.
- [ ] Stress reconnect retries, duplicate command delivery, stale revisions,
      sequence gaps, and partial client messages. (Partial and malformed frames,
      gaps, same-ID retries, stale revisions, and reconnects have unit coverage;
      the crash soak adds a real-process delta follower whose cursor outlives
      every kill and must get an explicit reset. Duplicate delivery and
      reconnect storms under load across real processes remain.)
- [x] Inject project and workspace JSON write failures and verify that live
      state and revisions roll back to the last durable snapshot.
- [x] Keep the low-level Windows keyboard hook fail-open: callback and recovery
      failures cannot cross the unmanaged boundary or suppress physical input.
- [x] Serialize rapid Replay taps through durable consumption per lane while
      keeping Main and Alternate Replay independent.
- [x] Resume visible durable Replay queue items across Zetl restarts instead of
      treating prior-session slips as an empty queue and passing through paste.
- [x] Preserve the complete multi-format Windows clipboard across Replay,
      write anyway (without restoring) when the clipboard cannot be backed up
      so paste never blocks, and bind delayed restoration to the exact staged
      clipboard change token.
- [x] Replay captured text slips with allowlisted native Calc formats so cell
      styling survives without HTML import adding wrap or alignment rules.
- [x] Preserve undo/redo entries until inverse commands are confirmed; retry
      outcome-unknown IPC mutations by command ID on the same server instance,
      and generate repair entries for reconciled partial compounds.
- [x] Allowlist active authored links across the reader, HTML, Markdown,
      clipboard, and PDF paths; unsupported schemes render inert, new links are
      validated, and self-contained HTML carries a restrictive CSP.
- [x] Save-or-confirm dirty Kastn edits before normal and coordinated exits; when
      saving is unavailable, offer durable local recovery, explicit discard, or
      cancellation instead of silently closing.
- [x] Journal the one active editor draft locally with its baseline revision,
      text, and styles; reopen it on launch and surface a conflict if Zetl changed
      the authoritative slip while Kastn was away.
- [x] Test disk-full behavior and recovery from interruption between related
      project/workspace operations. (October 15, 2026: `DiskFullFailsCleanlyAndKeepsWhatWasAcknowledged`
      fills a real 2 MiB filesystem under a running host on AerynOS: refused
      saves come back as failures, the host keeps serving, a restart shows
      exactly the acknowledged slips, and saving resumes once space is freed.
      Project create, rename, and delete in the crash soak cover kills between
      the project and workspace writes.)
- [x] Re-run large-project measurements and investigate material regressions.
      (October 15, 2026: storage in [`kastn-storage-baseline.md`](kastn-storage-baseline.md),
      reads in [`kastn-delta-ipc-handoff.md`](kastn-delta-ipc-handoff.md). The
      headless UI probe matches October 5 within noise except initial project
      application, which allocates 15–19% more at the same speed. Project files
      have grown 2.7 times since K1 from new per-slip fields written with every
      default value; omitting defaults is an open option there.)
- [x] Verify diagnostics carry useful context without captured content.
      (Audited October 10, 2026: log lines carry counts, timings, device and
      window ids, and bucket/project names, never clipboard or slip text; image
      downloads now log the host instead of the full URL, whose path or query
      can hold tokens. Toasts are now logged too, as `Toast:` lines.)
- [ ] Define packaging, installation, app identity, and protocol compatibility
      policy.
- [ ] Dogfood both applications together through restart, capture, editing, and
      publishing workflows.
- [x] Make coordinated Quit re-entrant and reliably foreground its existing
      Kastn confirmation (b29ab3c: a repeated Quit waits on Kastn's pending
      answer; 02cfb4c: Zetl hands Kastn the foreground).
- [x] Remember the last selected Shift project when that lane has no explicit
      active project. (Each lane's Board reopens on the project it last showed,
      for the session, before the Journal or last-written fallbacks.) (The rest of this item is settled: the Shift Board falls
      back to the Shift Journal (2de0770), and activation became deliberate in
      1274e99, so a fresh profile no longer activates the Journals on its own.)
- [x] Keep the recovered-draft conflict comparison above Kastn's status bar at
      the supported window sizes. (While shown, the comparison and editor share
      the height; checked at 1180x620 and 1380x820.)
- [ ] Record project and bucket creation in Notification History and the
      protected `Zetl Logs` project.
- [x] Correct capture and Replay destination defaults: prefer the lane's current
      project, and within a rolling Journal prefer today's child rather than the
      first seeded Monday child. (Verified October 8, 2026: capture goes to the
      lane's active project or the Journal (`GetCaptureHome`), held captures and
      quick notes to today's day, tapped copies to today's Capture child
      (59e92d8), and a fresh Journal's active bucket is today's day.)
- [ ] Nest generated Replay Review and Passed Through buckets under their source
      bucket. Attended Linux testing found both at the Journal project root;
      pass-through currently shares one destination per project. Preserve IDs,
      slips, undo, and custom destination choices when planning a migration.
      Deferred at the user's request; see
      [the JSON findings and follow-up decisions](review-bucket-placement-notes.md).
- [ ] Investigate the image Replay failure reported during Mint testing and
      improve its error wording, retaining mixed text/image Replay support.
      Notes only for now; the optional setting to skip a failed image for the
      current Replay session and continue to text remains a discussion item.
      See [the report and proposed behavior](replay-image-failure-notes.md).
- [x] Decode valid clipboard `data:image/...;base64,...` payloads into normalized
      image slips under the same MIME, dimension, and size validation used for
      clipboard and HTTP images; malformed or unsupported data URIs stay text.
      (`ZetlDataImageUri` plus the image resolver's PNG normalization.)
- [x] Preserve lane activation when a Quick Note is submitted to the
      already-active project (1274e99 made activation deliberate;
      `RuntimeQuickNoteKeepsActiveProject` covers it).

Done when no tested crash path loses an acknowledged mutation, conflict recovery
never silently discards an edit, and capture latency remains acceptable while
Kastn is active.

## Delta IPC Adoption

Kastn reads its open project by cursor-based delta when Zetl advertises
`projectChangesV1`, instead of a full `GetProject` on every changed refresh.
This came out of the HAIUX plugin, which drives Zetl/Kastn for shared AI and
human work and needs cheap polling of large projects. Protocol:
[`delta-ipc.md`](delta-ipc.md); plan and acceptance checklist:
[`kastn-delta-ipc-handoff.md`](kastn-delta-ipc-handoff.md).

- [x] Bring the generic `GetProjectChanges` command, change feed, reducer, and
      Welcome capability onto the Kastn branch (HAIUX itself stays separate).
- [x] Transport integration: `KastnProjectSync` owns the applied snapshot and
      cursor for the open project and rebuilds full snapshots, so the editor,
      draft, tree, Board, reader, and picture reconciliation are unchanged. The
      summary fast path, navigation/client admission, and older-Zetl
      `GetProject` fallback are preserved; the cursor commits only with the
      snapshot it describes; an invalid batch gets one bootstrap retry.
- [x] Same-Zetl reconnect resumes from the retained cursor; a restarted Zetl
      answers the old cursor with an explicit reset.
- [x] Acceptance matrix through Kastn (October 10, 2026, `KastnLifecycleTests`):
      after each of styles, moves, adds, slip and bucket reorders, headings,
      soft delete, restore, purge, nested buckets, bucket and project renames,
      views, and bucket deletion, Kastn's snapshot equals a direct full read
      with no forced reloads; capacity resets and a Zetl restart (stale epoch)
      reload correctly; leaving a project and coming back shows changes made
      meanwhile; deleting the open project lands on selection. The feed and
      reducer have their own matrix in `ZetlProjectChangesTests`.
- [x] Deferred multi-command batches settle through deltas; a confirmed save
      stays a success when the read after it is lost, and Kastn catches up; a
      malformed batch gets exactly one fresh bootstrap and a bad bootstrap
      fails the read (`KastnProjectSyncTests`, via a tamperable sender).
- [ ] Concurrent same-slip edits through deltas are covered only by the
      editor's conflict tests, which predate deltas.
- [ ] Watch `BoardCommandsPreserveDraftsAndStopUnsentEdits(move, during-save)`
      (did not recur in three full Windows runs and one Linux run on October 15, 2026):
      failed once under full-suite load on October 10, 2026, then passed six
      runs alone and the next full runs; it runs through the delta path, so a
      timing link is not ruled out.
- [ ] Keep baselines for more than the open project if A-to-B-to-A bootstraps
      show up in practice (a deliberately bounded cache, kept out of the
      publication path).
- [x] Measure full, delta, reset, and idle reads in Kastn: payload bytes,
      allocations, refresh time, and UI latency on large-text, many-bucket, and
      picture-heavy projects. Count retained baselines and Zetl's indexes before
      claiming memory savings. (October 15, 2026, Windows and AerynOS: table in
      [`kastn-delta-ipc-handoff.md`](kastn-delta-ipc-handoff.md#measured-october-15-2026).
      A one-edit read on 20,000 slips is 1.1 KiB in about 10 ms against 11 MiB
      in about 210 ms for a full read. UI latency is the headless render probe's;
      retained baselines and indexes were not counted, so no memory claim.)
- [ ] Only if profiling shows value: pass changed-entity hints to indexes and
      presenters instead of rediffing full snapshots. (Not yet: Kastn's reduce
      of a one-slip edit takes about 8 ms at 20,000 slips.)
- [x] Verify on Linux (October 10, 2026, GNOME on Ubuntu 26.04): one bootstrap
      per Kastn launch, then single-slip deltas for each edit.

## Priority 2: Finish Existing Workbench Designs

### Linked Slips

Stable-ID wiki-link parsing, cached readable titles, backlink calculation, and
the editor link picker are implemented.

Landed:

- [x] Render wiki-links as interactive links in the reading view.
- [x] Add a backlinks section to the Detail pane.
- [x] Render resolved and unresolved links appropriately in exports.
- [x] Finalize the cursor-in-link repoint interaction.

The complete design is in [`kastn-ui-roadmap.md`](kastn-ui-roadmap.md).

### Board Mode

Kastn provides an alternate kanban projection where buckets are columns and
slips are cards. It reuses existing `MoveSlip`, `ReorderSlip`, editor,
picture, and include state rather than introducing board-specific content.

- [x] Nested buckets currently flatten into tree-order columns.
- [x] Add the List/Board mode switch.
- [x] Reuse drag-and-drop for cards and columns.
- [x] Auto-collapse the Tree and Detail panes while Board mode is active.
- [x] Run a small Board Mode overhaul focused on everyday capture/editing:
      clearer column state, faster card creation, and keyboard-save parity,
      without changing the underlying bucket/slip model. All four slices below
      are landed; only spacing polish remains (see the High-Win list).

The overhaul is sequenced as four slices (design in
[`kastn-ui-roadmap.md`](kastn-ui-roadmap.md#board-mode)):

- [x] **Canonical bucket order.** `project.Buckets` list order is now the one
      order: a sibling-relative `ReorderBucket` command (contract / store /
      service, revision-checked like `ReorderSlip`); the tree and board read
      storage order instead of alphabetical so they match the default view and
      export; and tree bucket drag shows an insertion line (top edge = before,
      bottom edge = after, middle = nest), reordering via `ReorderBucket` with a
      reparent step when the target sits under a different parent. Custom-section
      views keep their own order. No migration. Unblocks column reorder and the
      deferred bucket undo.
- [x] **Card placement precision + column reorder UI.** Cards and columns render
      the tree's drag feedback (insertion lines and a drop-into outline bound to
      the shared node flags); over a column's body the pointer's place among the
      cards picks the exact slot (gaps and the space below the last card mean
      "insert here"); and column headers drag via `ReorderBucket`, horizontal
      half picking before/after, never nesting.
- [x] **Incremental board rendering.** The board reconciles instead of
      rebuilding: columns and cards are keyed by id and reused while their render
      inputs are unchanged (a card rebuilds only when its slip revision or marker
      context changes), so a refresh keeps every scroll position and only touches
      the affected card/column. Card thumbnails are card-owned bitmaps disposed
      with their card rather than pooled per full rebuild.
- [x] **Faster card creation.** The column `+` opens an inline composer under
      the cards: Enter adds and keeps composing, Shift+Enter inserts a newline,
      Esc discards, and leaving the box commits typed text (a failed add keeps
      the composer open so capture is never silently lost).

### Interaction Cleanup

- [x] Add a clear live drop indicator to the existing tree drag-and-drop.
- [x] Replace the landing page's role-group project list with two stable lane
      places. Each lane uses user-configurable labels that default to Main and
      Alternate; blank settings keep the defaults.
- [x] Show active temporary consumables as stacked overlay cards on their lane,
      with a timer/replay cue and progress, while leaving the underlying lane
      project reachable from the card behind.
- [ ] Remove or demote redundant Move/parent controls after direct manipulation
      is comfortably accessible.
- [ ] Make nested bucket creation and placement faster in Zetl's quick Board.
- [ ] Finish the remaining dogfood polish notes in
      [`kastn-ui-roadmap.md`](kastn-ui-roadmap.md#dogfood-notes-from-live-kastnzetl-use):
      cross-output task/list verification, Delete-key confirmation, pane rhythm,
      Board drag jitter, reader zoom/width, and project bulk actions.

### Kastn Undo

Kastn-local slip undo/redo is landed as one ordered history over the existing
IPC, isolated from Zetl's undo stack.

- [x] Add a client-side undo history of inverse domain commands bound to in-app
      `Ctrl+Z` and isolated from the held-`Ctrl+Z` undo stack. All mutations
      route through a single `ExecuteMutationAsync` choke point; the planner and
      history are unit-tested.
- [x] Add gesture grouping (coalesce by slip id) and enable `AddSlip`, `MoveSlip`,
      and `ReorderSlip` undo. Divider insert, drag, the per-card edit dialog, and
      the batch loops each record as one entry.
- [x] Add redo via a symmetric undo/redo model, bound to `Ctrl+Y` (not
      `Ctrl+Shift+Z`, which would overload Zetl's Shift-lane undo hold shortcut).
- [x] One ordered history covering the editor: the slip editor's native TextBox
      undo is disabled, `Ctrl+Z`/`Ctrl+Y` there drive Kastn history (pending
      typing flushes in as one entry), and stacked same-slip entries re-thread
      their expected revisions so a run of undos walks the whole history.
- [x] Route undo conflicts through an Undo-anyway / Keep-newer-change choice: a
      conflicted operation opens a current-vs-target dialog (the panel's
      affordance, but visible in Board Mode too); apply-anyway re-issues against
      the record's current revision, declining keeps the newer change.
- [x] Bucket undo for rename/reparent/settings/heading/reorder, coalescing a
      drag's reparent + reorder into one entry and re-threading bucket revisions
      like the slip stacks. Bucket creation/deletion and project-level undo
      remain deliberately out of scope (their inverses need re-creation
      semantics).

The detailed design is in [`kastn-undo-roadmap.md`](kastn-undo-roadmap.md).

## Priority 3: Workspace Discovery

Find is a core Zetl feature (decided October 8, 2026): held `Ctrl+F` from any
app should be as quick as a quick note, so the search engine lives in the shared
core and Zetl, which is resident and already holds every project, answers it
with its own popup. Kastn's workspace search, Calendar, and a later timeline
view use the same engine. This is read-only work and can ship before
cross-project mutation or asset-store migration.

- [ ] Put a read-only workspace search engine in the shared core: project
      summaries and addressable slip hits, with Zetl the storage authority.
      Kastn reaches it over IPC rather than reading project files.
- [ ] Search slip title/body, project name, bucket path, and stable slip id.
      Search active, finished, and Journal projects by default; make archived
      projects opt-in.
- [ ] Held `Ctrl+F` opens a Zetl find popup over the app it was held in, without
      changing ordinary tap-`Ctrl+F` behavior in that app. It always searches
      the whole workspace, including over Kastn. Typing filters
      results live; each result shows project, bucket path, capture date, type,
      and a short matching snippet.
- [ ] Result actions: paste the slip into the app `Ctrl+F` was held in, copy it,
      or open it in Kastn with the exact project and slip selected.
- [ ] A setting chooses what `Ctrl+Enter` does on a result (paste, copy, or open
      in Kastn), like Compose's `Ctrl+Enter` setting; the other actions stay
      one key away.
- [ ] Kastn's workspace search runs on the same engine for browsing inside the
      workbench.
- [ ] Add a Calendar landing mode beside Projects. A local calendar day shows
      every project with activity that day (slips captured, the project
      created, or its details edited), with activity counts; a project may
      therefore appear on multiple days. `Zetl Logs` is hidden by default.
- [ ] Selecting a Calendar project opens it with the chosen day's filter active.
- [ ] Remember Projects or Calendar as the user's preferred Kastn landing mode.
- [ ] Measure query latency and memory across the existing 20,000-slip baseline
      before introducing a persistent index, and keep the popup's first results
      within capture-popup latency. JSON remains canonical unless the
      measurements show it is the limiting factor.

The held-shortcut background is in
[`hold-shortcut-ideas-discussion.md`](hold-shortcut-ideas-discussion.md#held-ctrlf-find-in-zetl).
Search, Calendar, and the timeline idea in [`ideas.md`](ideas.md) share one
query/result model.

Decided (October 8, 2026):

- Creating a project and editing its details count as Calendar activity, not
  only captured slips.
- `Zetl Logs` stays off the Calendar by default. (Moving the logs out of
  project storage altogether is under consideration; see [`ideas.md`](ideas.md).)
- Held `Ctrl+F` always searches the whole workspace, even over Kastn with a
  project open. Searching just the open project is a tapped `Ctrl+F` inside
  Kastn, which already focuses its project search.

## Priority 4: Project Board And Cross-Project Organization

After the read-only discovery layer, add a project-level board where projects
are columns, buckets are expandable cards, and slips can move or copy across
projects. This depends on explicit Zetl-owned cross-project transfer commands,
a workspace-level asset store, and cross-project wiki-link/export rules.

- [ ] Add a read-only Project Board projection over projects, buckets, and
      slips.
- [ ] Move live picture/file assets toward a workspace-level content-addressed
      asset store while keeping project exports self-contained.
- [ ] Add cross-project slip copy/move commands with active-project copy
      defaults.
- [ ] Add cross-project bucket copy/move commands, starting with leaf buckets
      and then bucket subtrees.
- [ ] Add "promote bucket to a new project" as the new-project destination case of
      `MoveBucketToProject` (reuses the existing subtree primitives; see the
      roadmap doc).
- [ ] Extend wiki-links to resolve cross-project targets while keeping
      single-project exports clean for Obsidian-style wiki-links.
- [ ] Add cohesive multi-project export rules for included linked material.

The detailed design is in
[`kastn-project-board-roadmap.md`](kastn-project-board-roadmap.md).

## Completed Foundation: Temporary Consumable Templates

Consumable templates already seed ordered Replay queues. A temporary consumable
instantiates a disposable project, activates it in a chosen lane, and is deleted
when it leaves that lane.

- [x] Add a `Temporary` template flag and validation.
- [x] Implement Zetl-owned disposal when the Replay queue empties, the lane is
      cleared, or another project replaces it.
- [x] Leave the lane inactive after disposal.
- [x] Add Kastn's Main/Alternate lane choice with optional remembered default.
- [x] Show the two lanes as stable landing cards and active temporary projects
      as progress-bearing overlays above their underlying durable lane project.
- [x] Include currently active temporary projects in compile/source pickers; the
      landing page makes their lane-bound, disposable status visible.
- [x] Decide disposal ordering relative to Replay's empty-queue Standard-mode
      transition.

The detailed lifecycle is in
[`kastn-templates-roadmap.md`](kastn-templates-roadmap.md).

## Priority 5: Project Lifecycle Polish

The durable lifecycle model is implemented, including lane clearing and
switching a quiet project off after the configured idle window.

Remaining:

- [ ] Decide whether `Finish Project` should optionally copy or fire a default
      output in the same action.
- [ ] Add clearer slip-level handoff cues for finished and archived projects.
- [ ] Verify the complete template → capture → finish → Kastn → render path as
      one documented workflow.

## Priority 6: Storage Consolidation (Single File Affirmed)

The single-file `project.json` model is affirmed as the canonical live store. Splitting project storage into multiple type-scoped JSON files has been explicitly rejected to avoid overhead and keep bucket hierarchies easy to rebuild.

Remaining focus:
- [x] Verify baseline JSON performance under load (completed via storage baseline scenario).
- [ ] Implement asset clean-up utility to purge orphaned files from the live
      asset store.
- [ ] Define missing-asset detection and handling behavior during load.
- [ ] Keep copied project folders completely readable and self-contained.

SQLite is not scheduled. Reconsider it only when measurements show that JSON, rather than UI/query design, is the actual bottleneck. If introduced, Zetl remains the sole writer and the IPC protocol stays storage-agnostic.

## Backlog

- [ ] Saved filters and broader faceting
- [ ] Tags/labels designed alongside storage/query work
- [ ] Explicit permanent-delete/empty-trash workflow
- [ ] Template and view file import/export
- [ ] Project-level history and richer recent activity
- [ ] File and URL inspectors
- [ ] Copy as Markdown/HTML and direct Print
- [ ] Publishing controls such as front matter, table of contents, page setup,
      tables, footnotes, figure treatment, and per-view styling
- [ ] Editor word count, find/replace, and raw/rendered preview

## Development Gates

All projects build into `artifacts\bin\<Configuration>\`.

```powershell
dotnet build Zetl.slnx --no-restore -p:UseAppHost=false
dotnet test Zetl.Tests\Zetl.Tests.csproj --no-build
dotnet .\artifacts\bin\Debug\Zetl.dll --self-test
```

Add focused contract, service, IPC, migration, rendering, and UI tests with each
slice. Manual GUI and process-lifecycle checks remain necessary where automated
tests cannot reproduce Windows focus, tray, clipboard, or termination behavior.
