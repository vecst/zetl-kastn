# Behavior-Preserving Code Reduction Worklist

Created October 20, 2026, from the
[code reduction pattern audit](code-reduction-pattern-audit.md).
This is the active queue for that audit's cleanup candidates. The audit retains
the supporting observations and behavior differences; product and release work
remain in the [main roadmap](kastn-roadmap.md) and
[RC worklist](rc-code-health-worklist.md).

## Baseline and working rules

- Branch: `codex/abstraction-cleanup`. Audit checkpoint: `21f75df`; production
  starting point: `7ff34f6`.
- Baseline: **248 tracked C# files / 56,672 lines**, excluding `Zetl.Tests/`
  and `tools/`, including comments, blank lines and the Linux spike. Keep this
  convention consistent; record tests/docs separately.
- Last full validation at the production starting point: **1,754 passed /
  23 skipped / 0 failed**, with a passing solution Release build. This is
  historical evidence, not validation of future changes.
- Work in the order below, one reviewable batch at a time. Each implementation
  batch includes characterization where coverage is missing, the smallest
  refactor, relevant checks and a local checkpoint commit.
- Count the helper plus every changed caller. Keep an experiment when it
  reduces total production code and makes the shared behavior easier to see.
  If it needs more machinery than it removes, discard the prototype and record
  the reason. A documented rejection closes the evaluation without claiming
  that a reduction landed.
- Preserve error precedence, response shapes, event order, durable data and UI
  timing. Leave unrelated behavior changes in separate work.
- Avoid allocation regressions from closures, delegates or intermediate
  collections. Measure changed hot paths when that risk is concrete; source
  reduction alone is not evidence of faster execution.

## First pass: strongest candidates

### CR-01 — Slip target lookup and revision checks

**Status:** Implemented; validation recorded below. **Depends on:** Nothing.

Scope: `UpdateSlip`, `SetSlipPicture`, `RemoveSlipPicture`, `MoveSlip`,
`ReorderSlip` and `DeleteSlip` in
[`ZetlProjectService`](../Zetl.Core/ZetlProjectService.cs).

- [x] Review existing service/contract coverage and add missing cases for
  missing target plus malformed payload, stale revision plus malformed payload,
  required revision validation and duplicate command acknowledgements.
- [x] Introduce a private typed lookup/revision helper for these six handlers;
  keep payload conversion, domain validation and mutation explicit.
- [x] Preserve the current conflict snapshot, target identity and revision scope,
  and keep `AddSlip` and read handlers outside the helper.
- [x] Run service and contract tests, inspect event/failure behavior, and record
  helper-plus-caller line counts before committing the result.

**Done when:** All six handlers use the same opening policy with unchanged
failure precedence, outer locking/caching/publication behavior, and a measured
net source reduction. Do not combine mutation completion tails in this batch.

### CR-02 — Bucket target lookup and revision checks

**Status:** Implemented; validation recorded below. **Depends on:** CR-01 evaluation (complete).

Scope: `UpdateBucket`, `SetBucketHeading`, `DeleteBucket` and `ReorderBucket`.

- [x] Check whether the proven slip pattern fits a separate typed bucket helper.
- [x] Preserve reserved-name rules, heading changes, reorder behavior, revision
  rejection and the different delete response.
- [x] Run relevant service/contract tests and record the net source change.

**Done when:** The four callers are simpler, existing envelopes and events are
unchanged, and the helper does not require a general mutation framework.

### CR-03 — Project metadata target lookup and revision checks

**Status:** Implemented; validation recorded below. **Depends on:** CR-01 and CR-02 evaluations (complete).

Scope: `RenameProject`, `SetProjectStatus`, `SetJournalMode`, `SetProjectView`,
`SaveProjectView`, `DeleteProjectView` and `DeleteProject`.

- [x] Evaluate a project-specific lookup/revision helper without forcing the
  bucket/slip return shape onto it.
- [x] Preserve metadata revision versus project change sequence, view validation,
  final deletion sequence and existing response payloads.
- [x] Leave creation, activation and read handlers outside the helper.
- [x] Run relevant service/contract tests and record the net source change.

**Done when:** The shared opening is smaller across all seven callers and
project-specific mutation/deletion behavior remains explicit.

### CR-04 — Validated name prompts

**Status:** Implemented; validation recorded below. **Depends on:** Nothing.

Scope: `PromptAsync` and `PromptTemplateProjectAsync` in
[`KastnDialogs`](../Kastn.App/KastnDialogs.cs).

- [x] Add missing direct dialog coverage for trimming, empty/custom validation,
  focus/selection, Enter/Esc, cancellation and temporary-project results.
- [x] Share matching validation/input wiring using the existing `Dialog` and
  `Buttons` helpers; keep layout and typed results visible at the callers.
- [x] Preserve messages, dimensions, default/cancel buttons, and the difference
  between focusing empty input and selecting custom-invalid input.
- [x] Run direct dialog and affected workflow tests; count both callers plus
  the helper. Check native keyboard/focus behavior if headless tests cannot
  establish it, and record any outstanding check explicitly.

**Done when:** Both prompts retain their behavior with less total code. Leave
the link prompt, three-way unsaved-close decisions and Zetl's XAML prompts
outside this first batch. Evaluate link-prompt reuse separately only if useful.

## Second pass: conditional experiments

### CR-05 — Mutation completion tails

**Status:** Evaluated and rejected; existing tails retained. **Depends on:** CR-01 through CR-03 evaluations (complete).

- [x] Compare snapshot mapping, publication and success responses; group only
  tails with identical payload, event kind, revision and snapshot location.
- [x] Keep source-conflict versus destination-success behavior for move,
  soft-delete behavior for slips, and payload-free deletion responses distinct.
- [x] Evaluate whether typed completion helpers are worth retaining; require
  net savings and tests proving one event on success, none on failure and correct
  acknowledgements for any implementation. Prototypes were rejected; no helper
  was retained.

**Exit:** Implement a proven matching subset, or record that existing helpers
already provide the useful common behavior. No callback-driven mutation engine.

### CR-06 — Control-pipe listener lifetime

**Status:** Implemented; validation recorded below. **Depends on:** Nothing;
scheduled after the first pass.

Scope: [`ZetlControlServer`](../Zetl.Core/ZetlControlChannel.cs) and
[`KastnControlServer`](../Kastn.App/KastnActivation.cs).

- [x] Characterize sequential clients, disconnect during accept/read,
  cancellation, listener continuity and fault propagation alongside existing
  shutdown consent/reply-loss tests.
- [x] Prototype shared listener ownership in Core while retaining separate
  connection handlers, pipe direction, line acceptance and exception policy.
- [x] Preserve replacement-listener-before-disposal ordering and Kastn's
  decision, flushed reply, confirmation/abandonment sequence.
- [x] Run lifecycle/application-lifetime tests and real-pipe checks. Verify
  supported Unix listener behavior before claiming cross-platform completion.
- [x] Compare both servers plus the owner; discard if protocol policy becomes
  harder to follow or total code grows.

**Exit:** Smaller transport ownership with unchanged protocols, or a documented
rejection. Framed project IPC and new framing/size-limit behavior are out of scope.

### CR-07 — Typed theme field bindings

**Status:** Palette bindings implemented; numeric bindings evaluated and rejected.
Validation recorded below. **Depends on:** Nothing; lower priority.

- [x] Trial a local typed table for the nine palette and six numeric fields in
  [`ZetlSettingsWindow`](../Zetl.App/ZetlSettingsWindow.axaml.cs).
- [x] Preserve numeric fallbacks, trimming, refresh suppression, swatch borders,
  validation order and preview/save/cancel rollback.
- [x] Run settings editing/theme tests and count descriptors/accessors as well
  as removed assignments. Avoid reflection and string property names.

**Exit:** A smaller single source of truth, or a recorded rejection if the
binding layer outweighs the repeated assignments. Do not auto-copy all settings.

### CR-08 — Catalog cancellation checks

**Status:** Evaluated and rejected; existing cancellation paths retained.
**Depends on:** Nothing; small opportunity.

- [x] Compare only template/creation cancellation in
  [`MainWindow.Templates`](../Kastn.App/MainWindow.Templates.cs) and
  [`MainWindow.CreationTypes`](../Kastn.App/MainWindow.CreationTypes.cs).
- [x] Preserve capture-before-confirmation and the post-await lifetime, session,
  workflow and fingerprint checks. Exercise typing, replacement and closure
  during confirmation through existing catalog UI tests or missing regressions.
- [x] Count any delegates/predicates needed by a helper; keep it only if smaller
  and clearer. Preserve existing session, presenter and view-migration owners.

**Exit:** A narrow shared cancellation policy or documented rejection; no generic
catalog editor superclass and no partial document copies.

### CR-09 — Exact bucket-settings conversion

**Status:** Implemented; validation recorded below. **Depends on:** Nothing; small opportunity.

- [x] Compare the six-field domain-to-contract copies in
  [`ZetlTemplate`](../Zetl.Core/ZetlTemplate.cs) and
  [`ZetlProjectSnapshotMapper`](../Zetl.Core/ZetlProjectSnapshotMapper.cs).
- [x] Share only an identical typed conversion with actual net savings.
- [x] Preserve template default-kind/replay-review omissions, reverse-mapping
  defaults, unknown stored fields and contract privacy boundaries; run relevant
  template, snapshot and contract tests.

**Exit:** One small conversion or documented rejection; no general mapper layer.

## Deferred: require new evidence before a refactor

- **Markdown paragraph/line storage:** profile remaining allocations with the
  existing load probe, compare exact newline/offset semantics, then propose a
  bounded change. This is performance investigation, not an assumed line saving.
- **Reader/Board images:** investigate a measured decode, retention or viewport
  cost; retain existing caches, lease ownership and reveal guards meanwhile.
- **Async mutation workflows:** consolidate only a demonstrated identical
  invariant within existing owners. Keep distinct session/draft/UI-intent checks.
- **Rendering backends and platform transactions:** retain format/platform
  ownership. Shared ASTs and existing runtime helpers already cover useful reuse.
- **Dead-code removal:** require verified callers, XAML/native/CLI wiring and
  relevant tests before creating a deletion task. The audit established no new
  list of safely removable methods.

## Validation follow-ups

### VF-01 — Intermittent 96-picture Board selection failure

**Status:** Resolved October 20, 2026; reproduction and validation recorded below.

- [x] Investigate `NinetySixPictureBoardReleasesPictureAndDualPeekSourcesOnEviction`
  with `dual: false`: after selecting `note-95` and settling pictures, the card
  was absent at `KastnPictureViewportUITests.cs:108` in the first full run.
- [x] Establish reproducible completion/layout ordering and add a controlled
  regression if a defect is confirmed. The direct snapshot/cache harness does
  not use project service handlers; no Board code changed in CR-02.

Both Board cases passed on the immediate isolated rerun. A later investigation
controlled late picture replies and reproduced selected-card eviction in both
completion orders. The relevant Board/viewport/cache/test sources match the
CR-02 parent. Reserved image geometry and an overlaid loading row now keep
loading from changing card height; the test also waits for its requested card.
See the [investigation record](board-picture-selection-investigation.md) and the
follow-up validation below. Original failure evidence remains under
`artifacts/test-results/cr02/`.

## Per-batch completion record

For each CR item, append an outcome here with its status (`implemented`,
`rejected` or `deferred with evidence`), commit, production lines before/after
including helpers, cumulative change from 56,672, relevant test results and any
remaining platform/performance check. Check off steps only when performed.
Deferred work stays open; a rejected experiment is closed without a savings claim.

At the end of the first pass, run the solution Release build and full Release
suite, reconcile the source counts and update this record. Repeat broad checks
after later production changes when they justify it; documentation-only changes
need reference and whitespace checks rather than an application test run.

### CR-01 — Implemented October 20, 2026

Checkpoint: `9dcc0b4` — `Consolidate slip mutation target checks`.

- `CheckSlipMutationTarget` privately combines the existing slip lookup,
  not-found response and revision check. All six callers retain their payload,
  domain validation, store mutation, publication and success-response code.
  The helper passes a value tuple; it adds no delegates or callback framework.
- Service source: **1,451 -> 1,404 lines**, including the helper; net **-47**.
  Total production source: **56,672 -> 56,625**, still 248 files. Cumulative
  worklist reduction: **47 lines**. Test source grows by 158 lines separately.
- Eighteen new characterization cases passed against the original service
  before extraction. Across the six commands they cover lookup/revision/payload
  precedence, required/invalid revisions, full current conflict snapshots,
  successful destination snapshots, cached retries and publication counts.
- Characterization exposed an incorrect initial test assumption: `DeleteSlip`
  persists the Deleted bucket before moving the slip, advancing the project
  sequence twice while publishing one detailed event. The test now records that
  existing behavior; production deletion semantics were not changed.
- Post-refactor service/contract checks: **77 passed / 0 failed**. Raw results
  live under ignored `artifacts/test-results/cr01/`, including the original
  failed characterization and corrected baseline run.
- Solution Release build passed. Full Release suite: **1,772 passed /
  23 skipped / 0 failed** in `cr01-full-release.trx`. The existing
  `LinuxClipboardTests.cs` xUnit1031 warning appeared during test compilation;
  the refactor introduced no new warning. Documentation links and whitespace
  checks passed.
- No runtime speedup is claimed. No new platform behavior or protocol was
  introduced; native desktop smoke checks were not performed for this private
  service extraction.

### CR-02 — Implemented October 20, 2026

Checkpoint: `f67dee6` — `Consolidate bucket mutation target checks`.

- `CheckBucketMutationTarget` privately combines the existing bucket lookup,
  not-found response and revision check for all four handlers. It returns the
  owning project/bucket as a value tuple without a callback framework. Slip and
  bucket checks remain separate typed helpers within the existing service.
- Service source: **1,404 -> 1,379 lines**, including the new helper; net **-25**.
  Total production source: **56,625 -> 56,600**, still 248 files. Cumulative
  worklist reduction: **72 lines** from 56,672. Test source grows by 165 lines
  separately.
- Eleven new characterization cases passed against the original bucket
  handlers before extraction. They cover missing/stale targets before malformed
  payloads, required/invalid revisions, full bucket conflict snapshots,
  protected-bucket error ordering, cached retries and response/event shapes.
- Deleted-heading protection remains after the revision check and before
  payload conversion. Bucket deletion still returns no payload and publishes
  a Deleted event; update, heading and reorder return bucket snapshots and
  publish Updated events. Scratch/Deleted protections, reserved-name rules,
  parent-cycle validation and reorder validation remain in their callers.
- Post-refactor service/contract checks: **88 passed / 0 failed**. The four
  handlers' validation/mutation/response tails were also compared with the
  preceding commit and are unchanged. Raw test results live under ignored
  `artifacts/test-results/cr02/`.
- Solution Release build passed. The initial full suite had **1,782 passed /
  23 skipped / 1 failed** (`cr02-full-release.trx`); the Board viewport failure
  is tracked as VF-01 above. Both Board cases then passed without code changes
  in `cr02-board-viewport-check.trx`. The existing `LinuxClipboardTests.cs`
  xUnit1031 warning remains; no new analyzer warning was introduced.
- The unchanged full-suite repeat passed: **1,783 passed / 23 skipped /
  0 failed** in `cr02-full-release-repeat.trx`. VF-01 remains open because the
  intermittent selection failure has not been reproduced deterministically or
  fixed. Documentation reference and whitespace checks passed.
- No runtime speedup is claimed. Native desktop behavior was not exercised for
  this private service extraction.

### CR-03 — Implemented October 20, 2026

Checkpoint: `12136cc` — `Consolidate project metadata mutation target checks`.

- `CheckProjectMutationTarget` privately combines project lookup, not-found
  response and metadata revision checking for the seven handlers. It returns
  the project directly through an out parameter; it adds no tuple wrapper,
  callbacks or general mutation framework. Creation, activation and read
  handlers remain outside it.
- Service source: **1,379 -> 1,320 lines**, including the helper; net **-59**.
  Total production source: **56,600 -> 56,541**, still 248 files. Cumulative
  worklist reduction: **131 lines** from 56,672. Test source grows by 182 lines
  separately.
- Nineteen new characterization cases passed against the original handlers
  before extraction. Project metadata revisions and change sequences are
  deliberately different to verify the revision scope. Coverage includes
  missing/stale targets, payload and revision validation precedence, full
  conflict records, view validation, successful responses/events and cached
  retries after the project has been removed.
- Project deletion still reports the captured final sequence with no snapshot
  payload and a Deleted event; it does not advance the removed object's metadata
  revision. View deletion still clears an applicable default pointer. View
  section, reserved-ID, invalid-document and missing-ID/not-found errors retain
  their ordering after the metadata check.
- All seven payload/validation/mutation/response tails were compared with the
  preceding commit and are unchanged. Post-refactor service/contract/view
  checks: **166 passed / 0 failed**. Solution Release build passed. Raw test
  results live under ignored `artifacts/test-results/cr03/`.
- Full Release suite: **1,802 passed / 23 skipped / 0 failed** in
  `cr03-full-release.trx`. Documentation links and whitespace checks passed.
- The existing `LinuxClipboardTests.cs` xUnit1031 warning appeared during test
  compilation; no new warning was introduced. No runtime speedup is claimed,
  and native desktop behavior was not exercised for this private extraction.

### CR-04 — Implemented October 20, 2026

Checkpoint: `4bfb7a9` — `Share validated name prompt input wiring`.

- `ValidatedNameInput` privately owns the text/validation controls, trimmed-name
  validation, error focus/selection and initial focus wiring for the two matching
  prompts. Each caller retains its layout, dimensions, buttons, cancel result
  and typed acceptance result. The temporary checkbox/help and permission check
  remain in the template caller. Other dialog methods and both caller layouts
  were compared with the preceding commit and are unchanged.
- Dialog source: **801 -> 780 lines**, including the helper; net **-21**.
  Total production source: **56,541 -> 56,520**, still 248 files. Cumulative
  worklist reduction: **152 lines** from 56,672. New test source is 200 lines
  in `KastnNamePromptTests.cs`, counted separately.
- Twenty new direct headless dialog cases passed against the original prompts
  before extraction. After extraction the prompt and affected project-creation/
  catalog workflow checks passed: **71 passed / 0 failed**. Raw results live
  under ignored `artifacts/test-results/cr04/`.
- Tests exercise the actual windows and controls, including initial selection,
  whitespace trimming, empty/custom validation, callback inputs, distinct error
  selection behavior, OK/Cancel, window close, physical Enter/Escape routing and
  all eight temporary-permission/initial/edited combinations. They do not
  substitute workflow prompt delegates for the dialogs under test.
- Native OS activation/compositor behavior was not exercised. The headless tests
  establish Avalonia keyboard routing and logical focus; external native-window
  behavior remains part of platform smoke checks. No native activation helper
  changed in this batch.
- This is a source-size improvement, not a measured runtime speedup. The helper
  accepts one result callback per dialog, adding closure/delegate indirection to
  this infrequent UI path. No parsing/rendering hot path changed, and no
  allocation reduction is claimed. No general dialog framework was introduced.
- The test draft was updated to the current headless physical-key API before
  extraction; final compilation retains only the existing `LinuxClipboardTests.cs`
  xUnit1031 warning. No new analyzer/obsolete-API warning remains.
- Solution Release build passed. Full Release suite: **1,822 passed /
  23 skipped / 0 failed** in `cr04-full-release.trx`. Documentation references
  and whitespace checks passed.

### First-pass gate — Complete October 20, 2026

CR-01 through CR-04 are implemented, with the final Release build and full suite
passing as recorded above. Counts were reconciled against `7ff34f6`, the
production baseline used by the audit:

| Source | Before | After | Net |
| --- | ---: | ---: | ---: |
| `ZetlProjectService.cs` | 1,451 | 1,320 | -131 |
| `KastnDialogs.cs` | 801 | 780 | -21 |
| All production C# under the baseline convention | 56,672 | 56,520 | **-152** |

There are still 248 production C# files. Regression coverage adds **68 cases**
and **705 test-source lines**, counted separately from production savings.
Documentation growth is also separate. These are source-size results; no
runtime speed or memory improvement is asserted for these four batches.

### CR-05 — Evaluated and rejected October 20, 2026

Checkpoint: `348cfa9` — `Record mutation completion tail evaluation`.

- Classified all 26 handler outcomes and produced six source-count prototypes.
  Detailed groups, counts, behavior boundaries and the decision are in the
  [completion-tail review](mutation-completion-tail-review.md).
- Three Updated-only typed helpers together would leave the service size
  unchanged. Three Created/Updated variants would save five lines. Keeping just
  the project/slip Created/Updated variants saves eight lines but adds two
  completion methods, without making the already explicit three-line sequence
  clearer enough to retain.
- Existing snapshot/response/publication helpers already own the useful shared
  mechanics. The explicit tails retain map-before-publish-before-response order,
  move/delete snapshot locations, event kinds and deletion acknowledgements.
- No production or test source changed. Production remains **248 files /
  56,520 lines**; cumulative worklist reduction remains **152 lines**.
  Prototypes are ignored `.cs.txt` artifacts and were not compiled or tested.
- Documentation references and whitespace were checked. Application tests/build
  were not rerun; the unchanged CR-04 baseline passed its Release build and
  **1,822 passed / 23 skipped / 0 failed** full suite.

This closes the CR-05 evaluation without claiming a reduction or performance
change.

### CR-06 — Implemented October 20, 2026

Checkpoint: `3bfa98b` — `Share control pipe listener ownership`.

- An internal Core listener now owns start/cancel/accept/replacement/disposal for
  both hosts. Each host retains protocol parsing, request limits and failure
  policy. Kastn's shutdown decision/reply/confirmation/abandonment code is
  unchanged. See the [control-pipe cleanup record](control-pipe-lifetime-cleanup.md)
  for the behavior boundaries, source table and platform evidence.
- Combined production source: **351 -> 311 lines**, including the new 87-line
  owner; net **-40**. Production is **249 files / 56,480 lines**. Cumulative
  worklist reduction: **192 lines**. New permanent test source is 193 lines,
  counted separately.
- Twelve new real-pipe cases passed against the original hosts alongside six
  application-lifetime cases before extraction, after correcting the first
  draft's Windows connect-timing assumption. After extraction the Windows
  pipe/lifecycle/application-lifetime run passed **48 cases / 0 failed**.
- Original and extracted source-linked runners each passed **14 Unix cases**
  under AlmaLinux 10.1 WSL, including the 12 permanent cases and two shutdown
  consent/reply checks. An isolated deliberate listener-gap variant failed the
  queued-request case as expected. The actual sources passed again; no fault
  was injected into the production project.
- The same extracted runner subsequently passed **14 cases directly on AerynOS
  2026.08 x86-64** over SSH. Its isolated temporary directory was removed after
  validation; output is saved in `cr06-aerynos-after.log`. No runtime was
  installed and no graphical desktop smoke pass is claimed.
- Windows TRX and Unix logs are retained under ignored
  `artifacts/test-results/cr06/`; the temporary Unix runner and negative-control
  copy are ignored analysis artifacts. This verifies Linux pipe behavior, not
  the full Linux app or desktop. No runtime/allocation improvement is claimed.
- Solution Release build passed. Full Release suite: **1,834 passed /
  23 skipped / 0 failed** in `cr06-full-release.trx`. The existing
  LinuxClipboardTests xUnit1031 warning remains; no new warning was introduced.
  Documentation reference and whitespace checks passed.

### CR-07 — Implemented palette subset October 20, 2026

Checkpoint: `e2f5aa1` — `Consolidate theme palette field bindings`.

- The settings window now pairs each of the nine palette properties with its
  textbox, swatch and typed read/write accessors. One local table drives event
  registration, field refresh, trimmed writes and swatch updates, replacing two
  parallel control lists and separate property assignments. There is no
  reflection, string property lookup or general settings-copying framework.
- Counted three prototypes with normal loop braces, including all descriptors,
  accessors and changed callers. The palette table is retained because it keeps
  the related controls and property together as well as reducing total source.
  Numeric bindings require more code than the six fields' existing assignments:

  | Prototype | Settings window before | After | Net | Decision |
  | --- | ---: | ---: | ---: | --- |
  | Palette only | 742 | 734 | -8 | Retained and tested |
  | Numeric only | 742 | 751 | +9 | Rejected; not compiled |
  | Palette and numeric | 742 | 743 | +1 | Rejected; not compiled |

- Production is **249 files / 56,472 lines**; cumulative worklist reduction is
  **200 lines** from 56,672. Test source grows by **145 lines**, counted
  separately. Counted prototypes live under ignored
  `artifacts/analysis/cr07-theme-bindings/`.
- Twelve new headless cases passed against the original implementation before
  extraction. They cover every property's initial value, both variants, refresh
  suppression, live preview without persistence, trimmed saves, variant
  switching, rollback to the saved baseline, all nine invalid swatches and
  repairs, null input and validation order. Settings/theme checks passed
  **36 cases / 0 failed** both before and after extraction. Raw results live
  under ignored `artifacts/test-results/cr07/`.
- The existing behavior uses the current theme's **Dark border even for Light
  swatches**; that is preserved and tested. Invalid colors retain transparent
  backgrounds and red borders. The numeric refresh, six fallback values,
  numeric event enumeration and preview/save/reset/import/export methods were
  also compared with the preceding commit and are unchanged.
- Palette descriptors are readonly value records; accessors are static lambdas
  that cannot capture the active palette or window. The table adds delegate
  calls on this infrequent settings path and a constructor-only projection for
  event registration. No runtime speed or allocation improvement is claimed.
- Solution Release build passed. Full Release suite: **1,846 passed /
  23 skipped / 0 failed** in `cr07-full-release.trx`. Test compilation retained
  only the existing LinuxClipboardTests xUnit1031 warning; no new warning was
  introduced. Documentation references and whitespace checks passed.
- Native desktop appearance was not exercised; these headless checks cover the
  actual controls and theme persistence/session behavior. No platform-specific
  code or XAML changed.

### CR-08 — Evaluated and rejected October 20, 2026

Checkpoint: `b8b0fcf` — `Record catalog cancellation evaluation`.

- Both callers already express the same cancellation policy in ten lines:
  capture the current session and controls, fingerprint the captured document,
  confirm only if dirty, then close only if the lifetime is active, the session
  is still the same, capture succeeds and its fingerprint has not changed.
  The template and creation presenters retain their distinct capture behavior.
- Counted three full-source prototypes against `e2f5aa1`, including every helper,
  caller, interface declaration and presenter change, with normal method
  separation. Counts cover the same six files: `MainWindow.Templates.cs`,
  `MainWindow.CreationTypes.cs`, `MainWindow.NativeActions.cs`,
  `KastnCatalogEditorSession.cs`, `KastnTemplateEditorPresenter.cs` and
  `KastnCreationEditorPresenter.cs`.

  | Prototype | Combined before | After | Net | Decision |
  | --- | ---: | ---: | ---: | --- |
  | Window helper with state/capture/close callbacks | 774 | 770 | -4 | Rejected: little savings for three added callbacks |
  | Session-owned discard check | 774 | 777 | +3 | Rejected: larger and adds UI-state callbacks to session policy |
  | Presenter interface and window helper | 774 | 777 | +3 | Rejected: larger and couples presenters for two short callers |

- The first option removes eight lines per caller but adds a twelve-line helper,
  including its separator. It is feasible, but passing session lookup, capture
  and closing through three callbacks makes the existing short policy less
  direct for only four lines saved. No production abstraction was retained.
- Preserve short-circuit order: check lifetime and session identity before
  recapturing. Template capture commits buffered bucket edits before cloning;
  eager capture inside a combined tuple callback can touch a replacement draft
  before discovering that its session changed. Fingerprints stay based on full
  documents, including unknown fields; no partial-copy optimization was tried.
- `CaptureNativeAction` is broader than these cancellation paths: it additionally
  checks navigation, landing choices and other editors. Reusing it would add
  cancellation constraints. View cancellation also retains its own session and
  draft policy. Existing native deletion, view migration, persistence and
  presenter owners remain unchanged.
- Existing Release checks passed **25 cases / 0 failed**: six session cases and
  nineteen UI cases covering declined/clean/confirmed cancellation, buffered edits,
  later typing, bucket/view changes, reopening, switching editors and retirement.
  Confirmation is injected in these headless tests; no native-dialog or desktop
  smoke pass is claimed. Results are in ignored
  `artifacts/test-results/cr08/cr08-catalog-baseline.trx`.
- Full candidate sources, a counting script and `source-counts.json` are retained
  under ignored `artifacts/analysis/cr08-catalog-cancellation/`. These are source
  count experiments, **not compiled or tested implementations**; the 25 checks
  exercised the unchanged production implementation.
- No production or test source changed. Production remains **249 files /
  56,472 lines**, with a cumulative worklist reduction of **200 lines**. The
  unchanged CR-07 baseline passed its Release build and full suite of **1,846
  passed / 23 skipped / 0 failed**. Broad checks were not repeated for this
  documentation-only result. Documentation references and whitespace were
  checked; no runtime or allocation improvement is claimed.

Revisit if more callers need the exact same discard policy or a concrete
correctness requirement calls for one owner.

### CR-09 — Implemented October 20, 2026

Checkpoint: `825a248` — `Share bucket settings contract conversion`.

- `ZetlProjectSnapshotMapper.ToContract` now owns the exact six-field conversion
  used by bucket snapshots and template-to-create commands: `Kind`,
  `DefaultKind`, `DefaultCompileMode`, `DefaultStartingText`,
  `DefaultTsvRowLength` and `ReplayReviewBucketId`. Both callers use this typed
  helper; the existing mapper remains the conversion owner. No new file,
  reflection, delegates or generic mapping layer was introduced.
- The helper preserves raw values, casing, whitespace, line endings and null
  review IDs. It creates a fresh contract settings record per call, as before,
  and leaves source settings and documents untouched. Local pass-through review
  links remain outside the contract; the helper documents that boundary.
- Count includes the helper, its privacy comment and both callers:

  | Production source | Before | After | Net |
  | --- | ---: | ---: | ---: |
  | `ZetlTemplate.cs` | 443 | 435 | -8 |
  | `ZetlProjectSnapshotMapper.cs` | 214 | 217 | +3 |
  | Combined | 657 | 652 | **-5** |

- Production is **249 files / 56,467 lines**; cumulative worklist reduction is
  **205 lines** from 56,672. New test source is **84 lines**, counted separately.
- Seven new characterization cases passed against the original implementation
  before extraction. Both projection paths are checked for exact serialized
  public fields, defaults, distinct kind/default-kind values, unnormalized text,
  historical stored review names, private-link exclusion and independent copies
  across later source edits. A future-version template case checks that unknown
  document/bucket fields and stored links survive projection without appearing
  in the create contract.
- Template/store/catalog/service/contract checks passed **128 cases / 0 failed**
  before and after extraction. Raw results live under ignored
  `artifacts/test-results/cr09/`. Solution Release build passed. Full Release
  suite: **1,853 passed / 23 skipped / 0 failed** in `cr09-full-release.trx`.
  Test compilation retained only the existing LinuxClipboardTests xUnit1031
  warning; no new warning was introduced. Documentation links and whitespace
  checks passed.
- Creating a template from a project still uses `DefaultKind` for its kind and
  omits the replay-review ID. The service's reverse conversion still supplies
  defaults for absent contract settings. These intentionally different paths,
  the domain/storage model and the public contract definitions are unchanged.
- No runtime speed or allocation improvement is claimed. The helper retains one
  contract-record allocation per conversion without additional intermediate
  collections. No native platform behavior or UI code changed in this batch.

### Audit queue gate — Complete October 20, 2026

At `825a248`, all nine candidate evaluations are closed: seven retained production changes,
and CR-05/CR-08 rejected after counting prototypes. CR-07 retained only its
palette subset and rejected numeric bindings.

- Production baseline: **248 C# files / 56,672 lines** at `7ff34f6`.
- Final production: **249 C# files / 56,467 lines**, a net **205-line reduction**
  across eight changed production files, including the new listener owner.
- Regression coverage adds **99 cases / 1,127 test-source lines**, counted
  separately. Test/document growth is excluded from production savings.
- Final validation: passing solution Release build and **1,853 passed /
  23 skipped / 0 failed** full suite. These are source-size and regression
  results, not a claim of measured runtime or memory improvement.

Deferred investigations above remain open. VF-01's subsequent investigation is
recorded below. Further abstraction work should start from a specific repeated
policy or new measurement.

### VF-01 — Board picture layout follow-up October 20, 2026

Checkpoint subject: `Stabilize board picture layout during loading`.

- The [investigation record](board-picture-selection-investigation.md) documents
  controlled reproduction, relevant source identity at the CR-02 parent, the
  image/status height changes and the test helper's separate readiness gap.
- Reserve picture geometry from valid snapshot dimensions and overlay the
  picture-only loading/error message. Existing scrolling, anchor restoration,
  cache/lease ownership and cancellation behavior remain unchanged.
- Ten new regression cases cover ordered replies, both card representations,
  immediate eviction, later navigation and stable height before/after loading
  and cached reconstruction. Broader related checks passed **390 cases /
  19 skipped / 0 failed**; Release build passed. Full Release suite passed
  **1,863 cases / 23 skipped / 0 failed** in `vf01-full-release.trx`.
- This correctness follow-up adds **14 production lines**, putting current
  production at **249 files / 56,481 lines**. Its test-source net change is
  **+99 lines**. The preceding audit's 205-line saving remains a historical
  checkpoint; the current net reduction from its baseline is **191 lines**.
