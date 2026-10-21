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

**Status:** Ready; next task. **Depends on:** CR-01 evaluation (complete).

Scope: `UpdateBucket`, `SetBucketHeading`, `DeleteBucket` and `ReorderBucket`.

- [ ] Check whether the proven slip pattern fits a separate typed bucket helper.
- [ ] Preserve reserved-name rules, heading changes, reorder behavior, revision
  rejection and the different delete response.
- [ ] Run relevant service/contract tests and record the net source change.

**Done when:** The four callers are simpler, existing envelopes and events are
unchanged, and the helper does not require a general mutation framework.

### CR-03 — Project metadata target lookup and revision checks

**Status:** Pending. **Depends on:** CR-01 and CR-02 evaluations.

Scope: `RenameProject`, `SetProjectStatus`, `SetJournalMode`, `SetProjectView`,
`SaveProjectView`, `DeleteProjectView` and `DeleteProject`.

- [ ] Evaluate a project-specific lookup/revision helper without forcing the
  bucket/slip return shape onto it.
- [ ] Preserve metadata revision versus project change sequence, view validation,
  final deletion sequence and existing response payloads.
- [ ] Leave creation, activation and read handlers outside the helper.
- [ ] Run relevant service/contract tests and record the net source change.

**Done when:** The shared opening is smaller across all seven callers and
project-specific mutation/deletion behavior remains explicit.

### CR-04 — Validated name prompts

**Status:** Pending; independent of service changes. **Depends on:** Nothing.

Scope: `PromptAsync` and `PromptTemplateProjectAsync` in
[`KastnDialogs`](../Kastn.App/KastnDialogs.cs).

- [ ] Add missing direct dialog coverage for trimming, empty/custom validation,
  focus/selection, Enter/Esc, cancellation and temporary-project results.
- [ ] Share matching validation/input wiring using the existing `Dialog` and
  `Buttons` helpers; keep layout and typed results visible at the callers.
- [ ] Preserve messages, dimensions, default/cancel buttons, and the difference
  between focusing empty input and selecting custom-invalid input.
- [ ] Run direct dialog and affected workflow tests; count both callers plus
  the helper. Check native keyboard/focus behavior if headless tests cannot
  establish it, and record any outstanding check explicitly.

**Done when:** Both prompts retain their behavior with less total code. Leave
the link prompt, three-way unsaved-close decisions and Zetl's XAML prompts
outside this first batch. Evaluate link-prompt reuse separately only if useful.

## Second pass: conditional experiments

### CR-05 — Mutation completion tails

**Status:** Evaluate later. **Depends on:** CR-01 through CR-03 evaluations.

- [ ] Compare snapshot mapping, publication and success responses; group only
  tails with identical payload, event kind, revision and snapshot location.
- [ ] Keep source-conflict versus destination-success behavior for move,
  soft-delete behavior for slips, and payload-free deletion responses distinct.
- [ ] Retain a narrow typed completion helper only with net savings and tests
  proving one event on success, none on failure and correct acknowledgements.

**Exit:** Implement a proven matching subset, or record that existing helpers
already provide the useful common behavior. No callback-driven mutation engine.

### CR-06 — Control-pipe listener lifetime

**Status:** Evaluate later; higher lifecycle risk. **Depends on:** Nothing;
scheduled after the first pass.

Scope: [`ZetlControlServer`](../Zetl.Core/ZetlControlChannel.cs) and
[`KastnControlServer`](../Kastn.App/KastnActivation.cs).

- [ ] Characterize sequential clients, disconnect during accept/read,
  cancellation, listener continuity and fault propagation alongside existing
  shutdown consent/reply-loss tests.
- [ ] Prototype shared listener ownership in Core while retaining separate
  connection handlers, pipe direction, line acceptance and exception policy.
- [ ] Preserve replacement-listener-before-disposal ordering and Kastn's
  decision, flushed reply, confirmation/abandonment sequence.
- [ ] Run lifecycle/application-lifetime tests and real-pipe checks. Verify
  supported Unix listener behavior before claiming cross-platform completion.
- [ ] Compare both servers plus the owner; discard if protocol policy becomes
  harder to follow or total code grows.

**Exit:** Smaller transport ownership with unchanged protocols, or a documented
rejection. Framed project IPC and new framing/size-limit behavior are out of scope.

### CR-07 — Typed theme field bindings

**Status:** Evaluate later. **Depends on:** Nothing; lower priority.

- [ ] Trial a local typed table for the nine palette and six numeric fields in
  [`ZetlSettingsWindow`](../Zetl.App/ZetlSettingsWindow.axaml.cs).
- [ ] Preserve numeric fallbacks, trimming, refresh suppression, swatch borders,
  validation order and preview/save/cancel rollback.
- [ ] Run settings editing/theme tests and count descriptors/accessors as well
  as removed assignments. Avoid reflection and string property names.

**Exit:** A smaller single source of truth, or a recorded rejection if the
binding layer outweighs the repeated assignments. Do not auto-copy all settings.

### CR-08 — Catalog cancellation checks

**Status:** Evaluate later. **Depends on:** Nothing; small opportunity.

- [ ] Compare only template/creation cancellation in
  [`MainWindow.Templates`](../Kastn.App/MainWindow.Templates.cs) and
  [`MainWindow.CreationTypes`](../Kastn.App/MainWindow.CreationTypes.cs).
- [ ] Preserve capture-before-confirmation and the post-await lifetime, session,
  workflow and fingerprint checks. Exercise typing, replacement and closure
  during confirmation through existing catalog UI tests or missing regressions.
- [ ] Count any delegates/predicates needed by a helper; keep it only if smaller
  and clearer. Preserve existing session, presenter and view-migration owners.

**Exit:** A narrow shared cancellation policy or documented rejection; no generic
catalog editor superclass and no partial document copies.

### CR-09 — Exact bucket-settings conversion

**Status:** Evaluate later. **Depends on:** Nothing; small opportunity.

- [ ] Compare the six-field domain-to-contract copies in
  [`ZetlTemplate`](../Zetl.Core/ZetlTemplate.cs) and
  [`ZetlProjectSnapshotMapper`](../Zetl.Core/ZetlProjectSnapshotMapper.cs).
- [ ] Share only an identical typed conversion with actual net savings.
- [ ] Preserve template default-kind/replay-review omissions, reverse-mapping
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

Checkpoint: the commit containing this entry, titled
`Consolidate slip mutation target checks`.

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

Continue with **CR-02**. The end-of-first-pass gate remains open until CR-01
through CR-04 are evaluated; each batch records its own validation.
