# Code Reduction Pattern Audit

Reviewed October 20, 2026, on `codex/abstraction-cleanup` at `7ff34f6`.
This is a source review and a list of candidates for small experiments. It does
not authorize a broad rewrite or establish a promised line-count reduction.
No production code changed during this review.

Implementation tracking now lives in the
[code reduction worklist](code-reduction-worklist.md), starting with the six
slip command handlers. This audit remains the supporting review record.

## Scope and counting

All 248 tracked C# files outside `Zetl.Tests/` and `tools/` were inventoried by
path, line count and declaration hints. Focused reading followed command
handling, dialog validation, catalog editing, UI mutation acceptance, pipe
lifetimes, settings mapping, Markdown consumers and resource ownership.
Platform/runtime code was reviewed for responsibility boundaries, rather than
every native branch. This is not a line-by-line correctness audit of every file.

| Directory | C# files | Lines |
| --- | ---: | ---: |
| Chordl | 4 | 739 |
| Kastn.App | 89 | 19,810 |
| Zetl.App | 54 | 12,149 |
| Zetl.Contracts | 6 | 961 |
| Zetl.Core | 63 | 14,788 |
| Zetl.Linux | 11 | 3,465 |
| Zetl.Linux.Spike | 3 | 1,065 |
| Zetl.Runtime | 11 | 2,939 |
| Zetl.UI | 7 | 756 |
| **Total** | **248** | **56,672** |

These are physical source lines, including comments and blank lines, counted
from tracked file contents. The convention matches the preceding cleanup
comparison: 56,154 lines at `e934a23`, now 56,672, a net increase of 518.
It includes the standalone Linux spike and embedded preview/self-test code;
it is not a count of code shipped on every platform. Moving those files to
another directory would change a category, without deleting implementation.

The local inventory is saved under ignored
`artifacts/analysis/code-reduction-inventory.json`. Declaration hints and a
limited exact-block search are navigation aids, not a semantic clone detector
or proof that apparently unreferenced code is dead. XAML, native callbacks,
command-line entry points and tests must be checked before deleting code.

## Main finding and priority

The strongest remaining patterns are repeated **sequences of decisions**:
resolve an entity, reject a stale revision, mutate, publish, return; or capture
state, ask the user, recheck, complete. The first sequence has useful narrow
seams. The second often encodes different definitions of “still current.”

| Candidate | Proposed first experiment | Assessment |
| --- | --- | --- |
| Service target/revision checks | One typed helper for the six slip handlers | Best first candidate; repeated policy inside one owner |
| Dialog validation | Share validation/focus wiring for the two name prompts | Good second candidate; verify actual dialog behavior |
| Mutation completion | Compare typed snapshot/event/response tails | Conditional; deletion and movement differ |
| Control-pipe accept loops | Share listener ownership, retain protocol handlers | Real duplication; greater lifecycle risk |
| Theme field mapping | Prototype a small typed field table | Conditional; a descriptor layer may be larger |
| Catalog cancel checks | Compare template/creation cancellation only | Small opportunity; existing session already shared |
| Bucket settings mapping | Share an exact domain-to-contract conversion | Small opportunity; other mappings deliberately differ |
| Async UI guards, caches, renderers | Preserve owners; profile a specific cost first | Similar shape alone is insufficient |

No savings estimate is assigned until a prototype counts the helper **and all
changed callers**. Extraction into additional files is not itself a reduction.

## 1. Command handlers: separate target checks from mutation behavior

[`ZetlProjectService`](../Zetl.Core/ZetlProjectService.cs) has 26 dispatched
handlers. Seventeen repeat target lookup followed by a revision check:

| Target family | Handlers |
| --- | --- |
| Project metadata, 7 | `RenameProject`, `SetProjectStatus`, `SetJournalMode`, `SetProjectView`, `SaveProjectView`, `DeleteProjectView`, `DeleteProject` |
| Bucket, 4 | `UpdateBucket`, `SetBucketHeading`, `DeleteBucket`, `ReorderBucket` |
| Slip, 6 | `UpdateSlip`, `SetSlipPicture`, `RemoveSlipPicture`, `MoveSlip`, `ReorderSlip`, `DeleteSlip` |

The common opening is: find the target; return the appropriate not-found
envelope; deconstruct its owning records; compare the expected revision with
the correct revision scope; return a conflict carrying the current snapshot.
Payload conversion and command-specific validation follow that opening.

The service already has `FindProject`, `FindBucket`, `FindNote`, `CheckRevision`,
`Payload<T>`, response factories and publication helpers. A useful addition
would combine the repeated lookup/revision policy within a target family,
returning either the typed records or the existing failure envelope. Start
with slips, then assess buckets and projects separately. Keep it private to
this service unless another real consumer appears.

Behavior boundaries:

- Preserve target lookup before revision rejection before payload conversion.
  A malformed non-null payload combined with a missing/stale target can expose
  that ordering. Contract validation still runs before handler dispatch.
- Expected revisions are required for these mutations; a missing revision is
  not an instruction to skip the check. Metadata revision and project change
  sequence serve different purposes.
- `AddSlip` reads its payload to locate the destination bucket and has no
  equivalent target revision check. Read handlers and creation/activation
  handlers also do not fit this helper.
- Keep the outer mutation lock, command-ID response cache, exception envelope
  and `serviceMutationDepth` suppression in their current owner. Cached command
  responses are considered before validation; changing that is observable.

Do not turn this into a callback-driven `ExecuteMutation` framework. Such a
framework would need policies for too many differences and could add closures
to frequently executed paths.

Existing evidence: [`ZetlProjectServiceTests`](../Zetl.Tests/ZetlProjectServiceTests.cs)
covers revision checks, detailed successful events, no event on failure,
subscriber failures, direct captures and read-only picture access.
[`KastnContractTests`](../Zetl.Tests/KastnContractTests.cs) covers mutation scope,
protocol validation, distinct revision scopes and conflict records. Before
implementing the helper, add focused cases for combined failures/error ordering
and verify duplicate command IDs still return the same acknowledgement.

### Related pattern: completion tails

Many handlers map an updated record, publish a change, and return a response.
This is a second experiment, after the opening checks are understood:

- `MoveSlip` conflicts against the source record but returns a snapshot in the
  destination bucket.
- `DeleteSlip` moves into the Deleted bucket and publishes an update; it is
  not a hard deletion. CR-01 characterization subsequently confirmed that
  persisting the Deleted bucket and then moving the slip advances the project
  sequence twice, while still publishing one detailed event.
- `DeleteProject` retains its final change sequence before deletion and returns
  success without the same snapshot payload as an update.
- `DeleteBucket` also has a different response shape. Created records publish
  creation events rather than update events.
- Persistence notifications are suppressed during service-owned mutations to
  prevent duplicate publication.

Only combine tails whose snapshot location, revision, event kind and response
payload truly match. Keep store mutation and validation explicit at the caller.

## 2. Dialogs: validated text entry is a stronger seam than “all dialogs”

[`KastnDialogs`](../Kastn.App/KastnDialogs.cs) already centralizes window defaults
and button-row layout through `Dialog` and `Buttons`. `PromptAsync` and
`PromptTemplateProjectAsync` additionally repeat text trimming, empty/custom
validation, error display, focus behavior, default/cancel buttons and initial
focus/selection. That is a concrete local consolidation candidate.

Try sharing the validated input construction/wiring first. Keep each caller's
layout and typed result visible. Only expand into a shared prompt builder if
the two complete callers plus helper actually become smaller and clearer.

Behavior boundaries:

- Empty input displays “Enter a value first.” and focuses the input. A custom
  validation error also selects all text. Those are distinct behaviors.
- The template prompt includes optional temporary-project controls, different
  dimensions and a typed result constrained by `allowTemporary`.
- `EditWebLinkAsync` has different empty/invalid messages and link normalization.
  Its Remove result is different from cancelling. Consider it only after the
  two matching name prompts have been reduced.
- Unsaved-close decisions have three outcomes and recovery-dependent defaults;
  they do not belong in a generic boolean confirmation helper.
- [`TextPromptWindow`](../Zetl.App/TextPromptWindow.axaml.cs) uses XAML,
  placement/shortcut helpers and a different result contract. Similar purpose
  does not establish a cross-application replacement.

Many workflow tests inject prompt delegates and therefore do not prove the
actual dialog's button, focus or keyboard wiring. A refactor needs direct
dialog checks for trimmed values, both invalid paths, cancellation, Enter/Esc,
initial selection and the temporary-project result.

## 3. Catalog editing: common cancellation, different document semantics

[`MainWindow.Templates`](../Kastn.App/MainWindow.Templates.cs) and
[`MainWindow.CreationTypes`](../Kastn.App/MainWindow.CreationTypes.cs) repeat a
small cancellation sequence: capture session and workflow state; fingerprint
the draft; ask before discarding if dirty; recheck lifetime, session identity,
capture validity and fingerprint; close only if those still match.

A narrow helper for those two cancellation paths may reduce repetition. Measure
it before keeping it: passing several delegates and identity predicates may
cost more lines than the duplicated sequence.

Important reuse already exists:

- [`KastnCatalogEditorSession<T>`](../Kastn.App/KastnCatalogEditorSession.cs)
  owns the cloned baseline, ID/save validation and persistence error handling.
- `DeleteNativeCatalogAsync<T>` in
  [`MainWindow.NativeActions`](../Kastn.App/MainWindow.NativeActions.cs)
  shares guarded catalog deletion.
- [`ZetlDocumentStore<T>`](../Zetl.Core/ZetlDocumentStore.cs) already owns
  common built-in loading, validation, quarantine and file persistence.

The presenters are deliberately different. The
[`template presenter`](../Kastn.App/KastnTemplateEditorPresenter.cs) preserves
legacy seeds, multiline cards and unchanged fields, and commits buffered text
before switching buckets. The
[`creation presenter`](../Kastn.App/KastnCreationEditorPresenter.cs) preserves
missing references and additional view IDs during metadata editing.
[`KastnViewPersistence`](../Kastn.App/KastnViewPersistence.cs) handles scope
migration, writes the target before removing the old document, and validates
the acknowledged identity/revision/content. A generic editor superclass would
obscure these differences.

Keep full document cloning and unknown JSON fields intact. Replacing them with
a convenient partial copy can silently delete future/legacy data. Existing
[`catalog UI tests`](../Zetl.Tests/KastnCatalogEditorUITests.cs) cover legacy
fields, buffered edits, missing references and interrupted cancellation.

## 4. Async UI workflows: the repeated recheck is often the behavior

[`MainWindow.SlipMutations`](../Kastn.App/MainWindow.SlipMutations.cs) repeatedly
captures intent, saves, verifies currency, waits for the saved projection,
verifies again, resolves the target again and begins a guarded write.
This is tempting to compress, but there are several validity policies:

| Policy | What must remain valid |
| --- | --- |
| Editor/session | Project, editor identity, connection and write ownership |
| Exact draft | Text, styles, pending styles, conflicts and applicable offsets |
| UI intent | Window lifetime, selection/target set, catalog session or fingerprint |

These policies are not interchangeable. Capturing targets after an await can
apply an old action to a new selection. Checking only project identity can
accept an unfinished projection or newly edited draft.

Existing owners include `KastnMutationCoordinator`, `KastnSlipMutationBatch`,
`KastnEditorMutationAcceptance`, `KastnEditorWorkflowContext` and the saved
projection helper. Prefer extending those owners when one invariant is truly
shared. Avoid an execution helper controlled by flags and callbacks for every
move/delete/restore variation: their selection, history and editor effects
remain different.

The recent [UI race fixes](kastn-ui-race-follow-up.md) are a concrete warning:
waiting must mean projection application has settled, and a picture completion
must not start another reader reveal inside an active reveal. Preserve those
guards and their controlled scheduling tests. No guard is classified as dead
by this review.

## 5. Control pipes: share ownership only if protocol differences stay clear

[`ZetlControlServer`](../Zetl.Core/ZetlControlChannel.cs) and
[`KastnControlServer`](../Kastn.App/KastnActivation.cs) share start/cancel/await
disposal, accept/recover loops and listener replacement. A replacement listener
must exist before disposing the previous connection: Unix named-pipe sockets
can reset clients if the last server instance disappears in between.

A possible shared Core owner could manage listener lifetime and invoke a typed
connection handler. Keep these differences outside that owner:

| Zetl control | Kastn control |
| --- | --- |
| Incoming raw command line, at most 256 characters accepted | JSON request, at most 4,096 characters accepted |
| Input-only pipe and trimmed command callback | Duplex pipe, pending activation request and callbacks |
| Outer I/O/access failure can be logged before stopping | Shutdown decision, reply flush, then confirmed callback |
| No shutdown acknowledgement exchange | Approved reply failure invokes abandonment handling |

These length checks occur after reading a line; they are not bounded-memory
framing. Preserve current behavior rather than claiming an extraction fixes it.
Keep exception policy explicit. Do not merge the versioned/framed project IPC
server with these newline control protocols.

Existing [`lifecycle`](../Zetl.Tests/KastnLifecycleTests.cs) and
[`application lifetime`](../Zetl.Tests/KastnApplicationLifetimeTests.cs) tests
cover shutdown consent/cancellation and interrupted work. A transport extraction
also needs sequential clients, disconnect during accept/read, cancellation,
listener continuity and fault propagation checks. This is a higher-risk size
experiment than private service helpers or prompt validation.

## 6. Settings and mappings: use typed data only for exact repetition

[`ZetlSettingsWindow`](../Zetl.App/ZetlSettingsWindow.axaml.cs) repeats nine
palette fields across refresh/read/swatch setup and six numeric fields across
read/write/enumeration. A small typed binding table could become one source of
truth. Prototype it locally; descriptor declarations, accessors and captured
delegates can exceed the original straight-line assignments.

Preserve numeric fallbacks, trimming, prior refresh-suppression state, validation
order, swatch border behavior and preview/save/cancel rollback. Avoid reflection
or string property names. General settings also have distinct normalizations
and intentional omissions; automatically copying every property would change
the editing contract. Use
[`ZetlSettingsEditingTests`](../Zetl.Tests/ZetlSettingsEditingTests.cs) and
[`ZetlSettingsAndThemeTests`](../Zetl.Tests/ZetlSettingsAndThemeTests.cs).

There is a smaller exact mapping candidate between
[`ZetlTemplate`](../Zetl.Core/ZetlTemplate.cs) and
[`ZetlProjectSnapshotMapper`](../Zetl.Core/ZetlProjectSnapshotMapper.cs): copying
the same six bucket settings from domain to contract. A narrow conversion could
serve both. Other similarly named mappings are not equivalent:

- The service converts contract settings into a domain bucket definition and
  supplies defaults for absent settings.
- Creating a template from a project intentionally uses the default bucket kind
  and omits the replay-review bucket ID.
- A contract snapshot is not a lossless stored-document clone; storage details
  and extension data have different boundaries.

Do not introduce a general mapper framework for this small opportunity.

## 7. Text, rendering and images: preserve the useful shared layers

[`ZetlMarkdown`](../Zetl.Core/ZetlMarkdown.cs) already shares parsing and AST
semantics across HTML, PDF and UI consumers. Output responsibilities differ:
HTML encoding/buffers, PDF geometry/annotations and Avalonia controls/events.
Share a proven low-level operation; merging renderers is not a size target.

Likewise, “split into lines” hides different contracts. Markdown handles several
Unicode line boundaries while preserving parser ownership; dialog bucket names
trim/drop empty entries; template cards have delimiters and legacy preservation;
style offsets must continue to refer to original text. A single allocating
`SplitLines` routine could both change behavior and undo parser allocation gains.
An allocation-free enumerator is only worthwhile with matching semantics,
measured savings and smaller total code. Remaining paragraph/line storage costs
are profiling candidates, not established redundant code.

Image callers already share [`KastnPictureCache`](../Kastn.App/KastnPictureCache.cs).
Reader and Board still have distinct viewport widths, realization sets, anchors,
dual-picture peeks and editor/busy-column retention. Zetl's
[`Board image cache`](../Zetl.App/ZetlBoardImageCache.cs) has synchronous storage
and thumbnail policies; Kastn has asynchronous IPC leases and decoded-cache
ownership. Similar cancellation/disposal statements do not imply that their
whole lifetimes should be unified. Use the existing load measurements and
viewport/cache regression tests before changing these boundaries.

## 8. Platform and runtime sequences: retain explicit resource ownership

The persistence coordinator, native clipboard transaction, replay clipboard
session and replay lane lifecycle all contain capture/commit/rollback-looking
code. They own different resources and restore at different phases. Windows
clipboard handles and Linux selection/MIME generations are also different
ownership models. No common transaction framework is justified by this review.

Keep native workarounds and test seams until platform evidence shows they are
unnecessary. An interface with one deployed implementation can still provide a
meaningful test boundary. Shared activation/UI mechanics already live in
`Zetl.UI`; Core should not acquire Avalonia dependencies to save a few call-site
lines. The existing template seed plan is a good model: share the payload plan,
while callers retain different reporting and missing-target behavior.

## Recommended implementation sequence and acceptance gates

1. Characterize service failure ordering, then prototype lookup/revision
   consolidation for the six slip handlers. Compare helper plus callers, and
   retain only a net reduction with clearer command bodies.
2. Apply the proven shape to bucket handlers, then evaluate project handlers
   independently. Do not combine completion tails in the same initial patch.
3. Consolidate the two matching validated name prompts with direct dialog
   behavior coverage. Reassess the link prompt after measuring the result.
4. Compare mutation completion tails and the control-pipe lifetime owner as
   separate experiments. Reject a generalization that needs many policy flags.
5. Trial typed theme fields and the small catalog/mapping opportunities only
   when the resulting patch is smaller overall. Continue Markdown/image work
   based on measured costs, independently of a source-line target.

For every implementation batch, record before/after production lines including
new helpers, behavior-sensitive differences, relevant tests and any allocation
tradeoff. Count test/document growth separately. Do not compress formatting or
remove explanatory comments to manufacture a reduction. New abstractions must
have real callers and a responsibility that can be stated without a list of
exceptions.

## Validation and related records

This pass changes notes only. Source/test execution was not repeated for the
documentation. The validated starting point at `7ff34f6` has a passing solution
Release build and **1,754 passed / 23 skipped / 0 failed** in the full Release
suite, documented in the [UI race follow-up](kastn-ui-race-follow-up.md).
Native desktop checks remain separate from those automated results.

- [Zetl.App ownership and cleanup progress](zetl-app-cleanup-audit.md)
- [Kastn MainWindow ownership audit](kastn-mainwindow-audit.md)
- [Mutation and revision contracts](kastn-contracts.md)
- [IPC contracts and lifecycle](kastn-ipc.md)
- [Board, Compose and Markdown load measurements](board-compose-load-measurements.md)

The linked worklist tracks evaluation of these candidates. Their inclusion does
not imply that every extraction will be retained or that release-roadmap work
is complete.
