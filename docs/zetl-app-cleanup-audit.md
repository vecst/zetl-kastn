# Zetl.App File Map and Cleanup Notes

Reviewed October 19, 2026, on `codex/abstraction-cleanup`, based on Hambone
`master` at `e934a23`, with the diagnostics and tray extractions present as
uncommitted changes. The file map and findings describe that initial review;
implementation progress is recorded separately below. Board, Compose and template
lookup work counts and clipboard HTML encoding allocations are recorded below;
desktop latency and native/process memory have not been profiled.

## Scope and baseline

At the initial review, the app contained 45 C# files and 12,033 C# lines, excluding generated
`obj`/`bin` files, XAML, and referenced projects. `ZetlAvaloniaHost.cs` has
fallen from 1,527 lines on the baseline to 1,271 after the two extractions.
That is a change in host ownership and size; it does not establish a reduction
in total code, memory use, or runtime cost.

All 45 source files were inventoried by type, entry points, and callers. Closer
reading covered the host, window/focus helpers, Board refresh and image
lifetimes, Compose selection/output, settings mapping and theme lifecycle,
image resolution, notifications, and startup/preview organization. Native
clipboard and keyboard code was reviewed for responsibility boundaries and
resource ownership, rather than every native branch. Smaller dialogs were
reviewed at their result contracts and shared-helper call sites. XAML layout,
Linux desktop behavior, and native Windows behavior were not exercised in this
review.

The preceding extraction passes built the solution and passed 22 focused
tray, menu warmup, pass-through, and diagnostics tests. Later checks are recorded
with the corresponding cleanup batch; a focused run is not a full-suite run.

## Implementation progress

### Cleanup checkpoint validation — October 20

The accumulated cleanup through HTML preparation passed the full Release test
suite: **1,709 passed / 23 skipped / 0 failed**. Platform-specific and opt-in
probes retain their existing gates. The solution and load probe also build in
Release; the existing LinuxClipboardTests xUnit1031 warning remains. Raw test
results are saved under ignored `artifacts/test-results/cleanup-checkpoint`.
Native desktop smoke checks remain separate from the automated suite.

### First cleanup batch — complete

- [x] Settings now uses `ZetlDialogText.SplitLines` for default bucket names.
  The property returns `IReadOnlyList<string>`; existing host normalization
  still owns duplicate-name handling and the final settings list.
- [x] Notification history registers its close handler only when constructing
  a window. Reopening an already visible history window reuses that registration.
  Late-notification/disposal guards remain separate follow-up work.
- [x] Image URL resolution receives a current-timeout callback from the host's
  active settings store, including a custom data directory. It no longer loads
  another settings store per remote request. Standalone callers use the built-in
  default; the current setting is read once for each remote request. Inline
  images and ordinary text do not read download settings. Existing HTTP/curl
  injection, shared cancellation budget and curl's own process bounds remain.

Validation: solution build succeeded with zero errors and the existing
`LinuxClipboardTests` xUnit1031 warning. All 41 focused resolver, settings/theme,
data-image URI and tray-controller tests passed. New resolver coverage checks
active-profile/in-memory timeout changes, HTTP and curl cancellation, image
normalization, content-type sniffing and declared download-size rejection using
in-process fake responses. No live network or native clipboard check was run.

### Settings and theme ownership — complete

- [x] `ZetlSettingsWindow.ApplyTo` is the single typed mapping for all 44 edited
  settings. The controls remain the draft, and the host supplies the current
  settings object when applying a saved window. Removed the individual result
  getters and matching host-side copy list. Theme choices, tutorial/first-run
  state, last template and remembered Compose headings retain their current
  values. Login registration remains a separate host-owned side effect.
- [x] `ZetlThemeEditorSession` owns the cloned working theme, variant, dirty
  state, committed baseline, preview, save/Save As, reset, import/export and
  rollback. The window owns controls, validation display and native pickers.
  Closing restores an uncommitted preview, including when the main Save button
  saves general settings. A theme-specific Save advances the baseline and
  survives a later main Cancel. The session initializes from the applied variant
  before the theme selectors are bound.

Validation: solution build succeeded; all 43 focused settings-editing,
settings/theme, gesture-router and image-resolver tests passed. The existing
`LinuxClipboardTests` xUnit1031 warning remains. New headless UI/session checks
cover nondefault values across the edited settings, preservation of newer
workflow preferences, invalid colors, general Save versus Cancel, committed
themes surviving later previews, custom Save As, reset identity, and
import/export without changing the committed choice. Native picker interaction
was not exercised.

Source size for this batch: Settings window 837 to 742 lines; host 1,272 to
1,225; new theme session 102 lines. This is 40 fewer production C# lines in
total, excluding tests and documentation. Current app inventory: 46 C# files,
11,999 lines. No runtime speedup is claimed from this ownership refactor.

### Popup lifetime ownership — complete

- [x] `ZetlPopupCoordinator` owns registration, display coordination, lifecycle
  logging, click-away dispatch and the two lane-specific Board lifetimes. A
  repeated Show updates the registration without adding duplicate handlers.
  Closing a popup removes the coordinator's handlers; the last close stops
  watching. The fallback menu's reuse remains in the host.
- [x] Board reuse, the latest foreground target and remembered project IDs moved
  together. Completion and Board foreground restoration still run on `Closing`
  while the window is visible. Capture/Compose completion policies remain in
  their existing windows/runtime adapters.
- [x] Shutdown stops watching before final log flushing and closes Boards before
  runtime/clipboard/diagnostics disposal. Pending transient Closing callbacks
  remain available until normal window close; stopping the watcher does not
  discard a capture result. Late display requests after disposal are ignored.
- [x] A small `IZetlClickAwayWatcher` contract allows headless lifetime tests to
  substitute the native poller. Registration now accepts `ZetlPopupWindow`
  directly; the former single-implementation `IClickAwayDismissable` interface
  became unused and was removed. Native polling and activation algorithms remain
  in their existing helpers. Typed foreground targets remain an optional follow-up.

Validation: solution build succeeded with the existing xUnit1031 warning; all
78 focused popup, Board-draft, capture/hold, Compose-state, shortcut-lifecycle
and settings-editing tests passed. New headless tests cover one registration
per window, completion before invisibility, the dismissal settle delay,
capture-commit versus Compose-cancel, independent Board lanes, current caller
restoration and remembered projects, owned-dialog suppression, Board draft
saving, consumed key-down/key-up completion, and shutdown callbacks. Display,
foreground restoration and the native watcher are substituted in these tests;
real Windows/Linux focus and multi-monitor smoke checks remain release checks.

Source size: host 1,225 to 1,121 lines; new coordinator 144 lines. Total app
production C# grows by 40 lines in this batch, including the explicit lifetime
and native-test boundaries. Current inventory: 47 C# files, 12,039 lines. This
is an ownership improvement; no source-size or runtime speedup is claimed.

### Board refresh and image reuse — complete

- [x] Store notifications coalesce into one pending UI refresh. The queued flag
  is released before processing so a change during a refresh can schedule a
  further pass. Closing retires the window before detaching controls and images;
  already queued callbacks and later direct refresh requests cannot repopulate it.
- [x] `ZetlBoardImageCache` owns decoded bitmaps keyed by project ID, relative
  asset path, content hash and requested width. Duplicate assets share a
  thumbnail; changes to captions/revisions reuse the bitmap; new image content
  invalidates it. Missing or undecodable assets are retried rather than cached
  as permanent failures. Encoded image bytes and idle browsing history are not
  retained. After controls change sources, the cache releases images no longer
  used by current rows or the selected preview.
- [x] Board row records capture display/caption/origin values because the store
  mutates slips in place. Equal row snapshots reuse the existing ItemsSource;
  changed presentation still replaces rows and preserves selection by slip ID.
- [x] Existing text and new-note drafts retain their previous protection.
  Unsaved image captions now also survive background refreshes, including image
  replacement while a caption is being typed. Caption saving still occurs through
  the existing Board draft/store path.

The existing Kastn picture cache was reviewed for ownership and identity rules.
Board's owner remains in Zetl.App: it reads directly from the store and has a
single synchronous current-row/preview lifetime. Kastn's asynchronous IPC,
export generations and decoded leases continue to serve its workbench model.

#### Repeatable work-count measurement

Workload: eight distinct 32x24 PNG image slips in the current bucket; mutate the
name of another project, either 30 times before draining the UI queue or 20
times with a UI drain after each change. The fixture uses disposable real asset
files and Avalonia's headless renderer, with counters at the asset reader,
decoder and ItemsSource changes. Counts exclude fixture creation and initial
window load. The baseline was run before caching/coalescing was implemented.

| Workload | Metric | Before | After |
| --- | --- | ---: | ---: |
| 30-change burst | Board refreshes | 30 | 1 |
| 30-change burst | Asset reads | 270 | 0 |
| 30-change burst | Decode calls | 270 | 0 |
| 30-change burst | Note-list replacements | 30 | 0 |
| 20 separately dispatched changes | Board refreshes | 20 | 20 |
| 20 separately dispatched changes | Asset reads | 180 | 0 |
| 20 separately dispatched changes | Decode calls | 180 | 0 |
| 20 separately dispatched changes | Note-list replacements | 20 | 0 |

Initial loading remains nine asset reads and nine decodes: eight thumbnails and
one selected preview. Repeated browsing keeps eight thumbnail bitmaps plus one
preview for this fixture; leaving the image project or closing releases all cache
entries. This is scoped retention, rather than an absolute decoded-byte budget:
large current buckets still eagerly create thumbnails, and initial decoding
remains synchronous. Native rendering latency, process memory and very large
bucket behavior need separate desktop measurements.

Reproduce the current counts:

```powershell
dotnet test Zetl.Tests/Zetl.Tests.csproj --no-build --filter FullyQualifiedName~ZetlBoardRefreshTests.UnrelatedChangesCoalesceAndReuseImageRowsWithoutReadingOrDecoding --logger "console;verbosity=detailed"
```

Validation: full solution build succeeded with zero errors/warnings in the final
incremental build. The test compilation still reports the existing
`LinuxClipboardTests` xUnit1031 warning. All 19 focused Board refresh/cache,
Board-draft and popup-lifetime tests passed. Coverage includes the measured
counts, row/caption updates, new image content, duplicate-asset sharing/removal,
project navigation, bounded preview retention, text/new-note/image-caption
drafts, missing/corrupt asset retry, and closing with a queued refresh. The
headless bitmap count reaching zero verifies ownership bookkeeping; native
process-memory release was not profiled.

Source size: Board 768 to 760 lines, plus a 61-line image owner. Current app
inventory: 48 C# files, 12,092 lines. This batch adds 53 production C# lines while
eliminating the measured repeated reads/decodes/list replacement work.

### Compose preview batching and result capture — complete

- [x] `CompileWindow.UpdatePreviewInputs` batches initialization, source changes,
  session filtering, group selection and Select All/None. Selection handlers
  retain the existing tri-state rules, and nested control events cannot publish
  intermediate previews. The event guard is restored in `finally`.
- [x] Initialization builds its preview after applying the source bucket's
  defaults, rather than once before and once after. Rich output is still deferred
  until completion. TSV text and HTML now share the same calculated table rows.
  The existing Core output functions remain responsible for formatting.
- [x] Completion captures one `ZetlCompileResult`, including text, HTML,
  destination, flatten/paste/save flags and selected note texts, before closing.
  The host passes that result directly to the runtime instead of assembling it
  from window getters and walking selection controls again. Captured text and
  flags survive control/store edits during closing; destination projects retain
  their existing domain-object reference. Cancel, click-away, window close and
  Finish produce an uncommitted result without collecting selection text.
- [x] Paste Last Item still uses source scope and the session filter independently
  of checkbox selection. Its captured note-text list now contains the pasted
  item; that list is unused by the paste runtime path. Headings remain a separate
  remembered preference, including when Compose is cancelled.

Work-count measurement: open Compose on a Formatted source with row length 5;
switch to another source containing six slips, with TSV mode and row length 2.
Count changes to the preview TextBox's Text property after initial loading.
The baseline was run before the production changes.

| Workload | Metric | Before | After |
| --- | --- | ---: | ---: |
| One source switch, Formatted/5 to TSV/2 | Preview text changes | 3 | 1 |

The former intermediate outputs used the new source with the old mode and row
length. Only the final output is now published. This is a count of observable
text changes, not a general counter for all formatter calls or an elapsed-time
benchmark. Initial preview calls fall from two to one by inspection. Selection
is still walked for each final preview and once at normal completion; this is
batching, not persistent output caching. Large selections still eagerly create
checkboxes and panels; virtualization, allocations and desktop timing remain
separate measurements.

Reproduce the measured source switch:

```powershell
dotnet test Zetl.Tests/Zetl.Tests.csproj --no-build --filter FullyQualifiedName~ZetlComposeWindowTests.SwitchingSourceAppliesItsDefaultsWithOnePreviewChange --logger "console;verbosity=detailed"
```

Validation: all 59 focused Compose-window, Compose-state, runtime-hold and
popup-lifetime tests passed, including 20 new headless Compose cases. Coverage
includes scope/session selection, group tri-state and bulk updates, bucket
defaults/header width, all output modes, headings, copy/paste/plain/last-item
actions, validation, structured/flattened saves into another project, captured
results before Closing callbacks, Ctrl+Enter on key-up, Cancel and Finish.
Tests pass the captured output through the real runtime with a fake clipboard;
native foreground/paste behavior remains a desktop smoke check. Full solution
build succeeded with zero errors/warnings in the final incremental build. Test
compilation reports the existing `LinuxClipboardTests` xUnit1031 warning.

Source size: Compose 469 to 468 lines; host 1,121 to 1,110. This batch removes
12 production C# lines without adding a new production file. Current app
inventory: 48 C# files, 12,080 lines.

### Shared template seed planning — complete (October 20)

- [x] `Zetl.Core/ZetlTemplateSeedPlan.cs` is the common pure planner used by
  Zetl's host and `KastnProjectCreationWorkflow`. It enumerates template buckets
  in document order, emits legacy seeds before rich starter cards, and builds
  `AddSlipCommand` payloads with source `template`. Duplicate text, title-only
  cards and authored whitespace retain their previous behavior; the sole writer
  still performs validation and trimming. Legacy seeds no longer require
  temporary `ZetlTemplateSlipDocument` objects to enter the card loop.
- [x] Each caller explicitly supplies its existing bucket-name comparison:
  ordinal for Zetl, ordinal ignoring case for Kastn. The first matching created
  bucket still wins. Missing targets remain entries with bucket/title context:
  Zetl skips them and Kastn reports one failure for each unplaced seed/card.
  Zetl's existing lack of per-seed response reporting is unchanged.
- [x] The planner yields payloads without executing commands or retaining a
  materialized list. Both callers still create their own envelope IDs. Kastn
  keeps validation, template cloning before prompts, temporary-lane choices,
  interruption checks around commands, response verification, partial outcomes,
  view assignment and navigation. Zetl keeps synchronous local-service calls,
  notifications and remembered-template settings.
- [x] Seeded templates index created buckets once. Empty capture templates do
  not enumerate the created buckets. The index and iterator are scoped to one
  enumeration; this adds no persistent cache.

Repeatable lookup workload: 100 created buckets in order and a template with
one seed in each corresponding bucket. A counting `IReadOnlyList` records visits
to created buckets while the plan is enumerated. The baseline was measured in
the extracted planner using the original per-bucket `FirstOrDefault` lookup,
before replacing that lookup with an index.

| Workload | Metric | Before | After |
| --- | --- | ---: | ---: |
| 100 buckets / 100 seeds | Created-bucket visits | 5,050 | 100 |
| 100 buckets / 100 seeds | AddSlip payloads | 100 | 100 |

This measures enumeration work, not dictionary comparisons, elapsed time or
allocations. The index adds a transient dictionary to seeded creation; typical
small-template latency and allocation totals were not benchmarked. All seed
commands still execute individually through the existing sole-writer path.

Reproduce the current lookup count:

```powershell
dotnet test Zetl.Tests/Zetl.Tests.csproj --no-build --filter FullyQualifiedName~ZetlTemplateSeedPlanTests.LargeTemplateIndexesCreatedBucketsOnce --logger "console;verbosity=detailed"
```

Validation: 75 focused tests passed across planning, template documents/stores,
Kastn's catalog and creation workflow, and the 16 template-creation UI cases in
the partial `ZetlUITests` class. Six new planner cases cover ordering, payload
content, missing targets, input preservation, both case policies, first-match
resolution, real sole-writer execution and lookup counts. Two new workflow cases
cover case-changed creation snapshots/trimmed cards and transport failure on a
later card; existing coverage retains cancellation, partial failure, uncertain
responses, view conflicts, editor saves and stale-session behavior. UI cases use
headless Avalonia with local IPC. The full solution built with zero errors and
warnings in the final incremental build; test compilation still reports the
existing `LinuxClipboardTests` xUnit1031 warning. Native desktop smoke checks
were not run for this shared payload refactor.

Source size: host 1,110 to 1,087 lines; Kastn creation workflow 201 to 196;
new Core planner 46 lines. Total production C# grows by 18 lines for the shared
boundary and indexed lookup. Zetl.App inventory is now 48 C# files and 12,057
lines. This removes duplicate planning logic without reducing total source size.

### Clipboard format codecs — complete (October 20)

- [x] `Zetl.Core/ZetlClipboardHtml.cs` owns Windows CF_HTML fragment extraction
  and encoding. It preserves byte-based UTF-8 offsets, the bounded ASCII header
  search, overflow/range rejection, empty fragments and marker fallback. Windows
  single-format capture, snapshot capture, immediate rich writes and staged
  rich pastes use the same codec. Linux's MIME HTML body/charset handling remains
  in its existing adapter because that input is not a CF_HTML envelope.
- [x] CF_HTML encoding writes the header, wrapper and UTF-8 fragment into one
  final byte array. It no longer builds a full HTML string and then another
  combined header/document string. Fixed-width invariant-culture header fields
  and emitted bytes retain their existing layout. Small header formatting
  allocations remain; decoding still allocates the returned fragment string.
- [x] `Zetl.App/ZetlClipboardBitmap.cs` owns DIB-to-BMP envelopes and PNG-to-DIB
  conversion. Header, palette and bitfield-mask offsets, top-down 32-bit BGRA
  output, temporary Skia bitmap disposal and conversion failures retain their
  existing behavior. This helper stays in App alongside its Skia dependency;
  Core gains no image-decoding or Avalonia dependency. Native self-test callers
  now address the codec directly instead of the clipboard adapter.
- [x] Native format registration, owner-window messages, staged rendering,
  open/close, global handle allocation/transfer, exact backup, format replacement
  and rollback remain in `AvaloniaWindowsClipboard` and its existing transaction
  owner. No native transaction ordering or all-format replacement code changed.

Repeatable allocation workload: encode a fragment containing 1,048,576 ASCII
`x` characters, `<p>` markup, Japanese text and an emoji. Warm the writer three
times, then use `GC.GetAllocatedBytesForCurrentThread` around one encoding call.
The baseline was measured after extraction with the original writer, before
the direct-buffer implementation. Fragment construction, warmup and subsequent
decode/assertions are outside the allocation interval.

| Workload | Metric | Before | After |
| --- | --- | ---: | ---: |
| Large HTML fragment | Managed allocated bytes per encode | 5,244,312 | 1,049,120 |
| Large HTML fragment | Encoded payload bytes | 1,048,763 | 1,048,763 |

This is approximately 80% fewer managed allocated bytes for this encoding
workload. It is not a measurement of native clipboard copies, retained process
memory, elapsed time or the entire copy/paste workflow. The regression test
allows 4 KiB beyond the final payload for small runtime/header allocations,
rather than requiring an exact allocation count across runtimes.

Reproduce the current allocation measurement:

```powershell
dotnet test Zetl.Tests/Zetl.Tests.csproj --no-build --filter FullyQualifiedName~ZetlClipboardHtmlTests.LargeFragmentEncodingAvoidsWholeDocumentStringCopies --logger "console;verbosity=detailed"
```

Validation: all 132 focused codec, native-transaction, runtime capture/hold and
Linux clipboard tests passed, including 44 new codec cases. CF_HTML coverage
includes a golden envelope, exact Unicode byte slices, embedded marker text,
missing/reversed/out-of-range/overflow offsets, empty/unmarked fragments and
bounded header search. Bitmap cases cover 40/52/56/108/124-byte envelope headers,
palette and bitfield offsets, malformed ranges, signed heights, exact opaque
BGRA rows, decoding valid BMPs and rejecting undecodable image inputs. The
extracted bitmap implementation is unchanged: Skia may throw ArgumentException
or the helper may throw InvalidDataException; the adapter already handles both
as staging failures. Existing transaction tests retain target-format failure,
rollback and uncertainty checks. The full solution built with zero errors and
warnings in the final incremental build; test compilation reports the existing
`LinuxClipboardTests` xUnit1031 warning. Live Windows clipboard self-tests were
not run; their updated codec calls compile, while real delayed rendering and
clipboard restoration remain native smoke checks.

Source size: native clipboard adapter 1,570 to 1,371 lines; new App bitmap
codec 89 lines; new Core HTML codec 115 lines. Total production C# grows by
5 lines across the boundary. Zetl.App inventory is now 49 C# files and 11,947
lines. The allocation reduction comes from direct encoding, not from moving
conversion methods into separate files.

### Per-window activation sessions — complete (October 20)

- [x] `ZetlWindowActivationSession` owns one current activation attempt per
  window on the UI thread. `Show` cancels a previous attempt before display;
  starting a replacement stops its timer, detaches its Closing handler and
  removes it from a weak-key table. Settling, timeout, closing, hiding on a poll,
  failed initialization and throwing callbacks follow the same cleanup path.
  Closed/replaced timer callbacks cannot query or reassert focus.
- [x] Windows and X11 activation operations stay in `ZetlWindowActivation`.
  Windows retains captured-target/fallback foreground selection and paired
  `AttachThreadInput` around Avalonia `Activate`. X11 retains its one initial
  Avalonia activation, window-manager requests and keyboard-focus repair only
  when the window becomes active. Missing handles/failed initial X11 requests
  still end without scheduling retries. Topmost remains temporary.
- [x] The retry contract remains a 60 ms interval, six foreground polls and at
  most five follow-up requests after the initial request. Successful activation
  still settles on a timer poll. `EnsureKeyboardFocus` is unchanged: it preserves
  focus already inside the window, prefers a popup's requested control/list row
  and retains normal tab-navigation fallback.
- [x] Popup coordination now cancels activation before its Closing completion
  callback. A nested callback during foreground handoff previously could run
  before the later activation Closing subscriber. The regression test reproduced
  one retry at that point before the explicit cancellation and now observes zero.
  Completion/restoration still runs while the popup is visible.
- [x] Reentrant activation or timer creation cannot install an obsolete timer
  after a replacement/close. The production scheduler uses Avalonia's disposable
  `DispatcherTimer.Run`; tests can supply a deterministic scheduler without
  invoking native focus operations. A separate test uses the real dispatcher
  timer and confirms only the replacement attempt settles.

Repeatable resource workload: start 20 successful attempts for the same visible
headless window before dispatching a timer poll, keeping copies of retired tick
callbacks to exercise them deliberately. Poll the current attempt once while
contested, then once after its fake foreground probe becomes true.

| Metric | Observed after cleanup |
| --- | ---: |
| Timers created | 20 |
| Peak active timers for that window | 1 |
| Active timers after settling | 0 |
| Disposed timers | 20 |
| Settled callbacks | 1, for the current attempt |

The original source installed an independent timer and retained anonymous
Closing handler on each activation; that baseline finding is from inspection,
not a native before/after benchmark. This change bounds overlap and retained
handlers rather than eliminating per-show timer allocation. A weak-reference
test confirms a settled session can be collected while its window stays open.
Native focus success, elapsed time, managed allocation totals and process memory
were not measured in this batch.

Reproduce the resource counts:

```powershell
dotnet test Zetl.Tests/Zetl.Tests.csproj --no-build --filter FullyQualifiedName~ZetlWindowActivationTests.RepeatedStartsKeepOneTimerAndOnlyTheLatestTargetCanRetry --logger "console;verbosity=detailed"
```

Validation: all 60 focused activation, popup, Board-refresh and Compose-window
tests passed, including 24 new activation cases. Coverage includes independent
windows, latest-target retry ownership, stale callbacks, six-poll exhaustion,
cancelled close, hidden/closing windows, failed callbacks, reentrant replacement,
timer-creation callbacks, Closing handoff order, real dispatcher cancellation,
session collection and preferred/list-row/existing-control keyboard focus.
The full solution built with zero errors/warnings in the final incremental
build; test compilation reports the existing `LinuxClipboardTests` xUnit1031
warning. Native foreground requests are substituted in the lifecycle tests.
Windows/X11 desktop focus, fullscreen caller handoff and multi-monitor behavior
remain release smoke checks; no native focus failure was reproduced here.

Source size: activation helper 216 to 174 lines; new session 108 lines; popup
coordinator 144 to 147 lines. This batch adds 69 production C# lines for explicit
lifetime and reentrancy handling. Zetl.App inventory is now 50 C# files and
12,016 lines.

### Preview harness isolation — complete (October 20)

- [x] `ZetlPreviewRunner` owns preview argument lookup, disposable-profile
  creation, data/template/image seeding, theme selection, scenario window
  factories, hold simulation drivers and note/Compose result logging.
  `App.OnFrameworkInitializationCompleted` now selects the runner or production
  host, connects disposal to desktop Exit and assigns the preview MainWindow.
  Production host disposal, `--data-dir`, `--open-board`, window tagging and
  framework initialization ordering remain in App.
- [x] The runner captures its argument list and returns without creating stores
  or windows when the first `--preview=` value is absent/blank. Case-insensitive
  option names, lowercased scenario/theme values, first-match precedence,
  unknown-scenario note fallback and existing empty-preview behavior remain.
  Program's separate presence check for bypassing the single-instance mutex is
  unchanged. No broad command-line parser was introduced for these distinct
  entry-point policies.
- [x] The profile remains under the system temp directory at
  `ZetlAvaloniaPreview/instance-<process-id>`. It contains preview settings,
  themes, templates, project state and image assets; preview mode continues to
  ignore `--data-dir`. The factory derives the owned directory itself and the
  constructor is private. Disposal is idempotent and cannot delete a profile
  recreated after this runner was disposed. Initialization failure now also
  disposes the owned profile immediately. Cleanup still tolerates IO/access
  failures, leaving throwaway data rather than interrupting exit.
- [x] All 19 named scenarios and unknown-name fallback remain, including
  theme-board's owned editor, note-image, both Boards, settings tabs, hold lab,
  tutorial and hold indicator. The toast/hold/tutorial/template/image factory
  bodies were compared with the baseline and preserved, apart from reading
  captured arguments instead of global startup arguments. `--detailed`,
  `--stress`, `--stress-fast`, `--tutorial-step`, theme/popup options and
  `--preview-result` retain their existing paths. Ready-time logging and the
  native reveal helper remain for the same scenarios; theme-board retains its
  separate two-window setup.
- [x] Closed note/Compose previews still write indented JSON containing exactly
  `Saved` and `ClosedByDeactivate`. Other windows do not write note results.
  The result path remains caller-selected and is independent of profile cleanup.

Validation: all 72 focused preview-runner, settings-editing, Compose-window and
popup-lifetime tests passed, including 38 new preview cases. They open all 20
scenario routes with headless Avalonia, check owned windows/default tabs,
deterministic hold-lab samples, image display, seeded data/assets/template,
profile isolation from a requested real-profile path, option precedence,
tutorial steps, completion JSON, normal/failing/repeated cleanup and ownership
of recreated directories. Tests substitute the native compositor reveal and
invoke the runner directly; they do not start the production keyboard host or
the real desktop event loop. Native CLI preview rendering, five-second toast
auto-close and the long hold stress loops were not run in this batch. The full
solution built with zero errors/warnings in the final incremental build; test
compilation reports the existing `LinuxClipboardTests` xUnit1031 warning.

Source size: `App.axaml.cs` 564 to 48 lines; new preview runner 543 lines.
Total production C# grows by 27 lines, including explicit profile ownership,
argument capture and initialization-failure cleanup. Current Zetl.App inventory:
51 C# files, 12,043 lines. This is an ownership/readability improvement; ordinary
startup already skipped preview seeding before this extraction, and no runtime
speedup or allocation reduction is claimed.

The initial cleanup candidates are now implemented. Remaining performance work
should start with measurements of large Board/Compose buckets; native desktop
focus, clipboard and preview smoke checks remain part of release validation.

### Large-load baseline — measured (October 20)

The [Board/Compose measurements](board-compose-load-measurements.md) record a
Release offscreen Skia run with three samples per case, 477 phase samples and
60 measured window openings. The reusable probe uses temporary stores/assets
and real decoding/rendering; it never starts the keyboard host or accesses the
clipboard/user profile. No application algorithms changed in this batch.

- Compose's 5,000-slip initial Show/layout takes a median 6,927 ms and allocates
  783.5 MiB on the UI thread. Hiding its selection panel reduces that stage to
  794 ms; emptying only the text preview leaves 5,881 ms. Its 5,001 eager
  checkboxes dominate the initial load. A 50-bucket/5,000-slip project remains
  expensive even when only the active bucket's 100 slips are initially checked.
- Board's existing text-row virtualization realizes four rows for 5,000 models
  and takes about 27 ms to show/layout after about 3 ms of construction.
  For 250 distinct images, it still prepares 251 decoded bitmaps before showing:
  construction takes 475 ms while only three note rows are realized. Repeated
  assets and unrelated-refresh reuse remain effective; cache entries reach zero
  after close.
- The baseline identified data-backed, virtualized Compose selection as the
  first implementation target (completed below). Viewport-driven Board thumbnail
  loading follows; large preview layout and formatted-HTML allocation remain
  separate targets.

See the report for ranges, fixture definitions, reproduction commands, resource
counts and limits. These are offscreen workload timings/UI-thread allocations,
not native compositor latency or retained process-memory measurements. The
diagnostic project builds in Release; its pilot and full workload completed
with rendered-frame and Board-cache-close assertions. The measured baseline
is preserved in the report before any large-load production optimization.

### Compose selection virtualization — implemented (October 20)

- [x] `ZetlComposeSelection` owns ordered header/slip rows and selection values.
  `CompileWindow` binds a bounded, flat ListBox; no surrounding ScrollViewer
  measures every row. Offscreen slips keep their data selection without owning
  checkbox controls. A single-slip edit updates its bucket count directly,
  while group/bulk edits publish one completed preview update.
- [x] Source/session rebuilds detach the previous selection's callback. Existing
  active-bucket/scoped defaults, tri-state groups, Select All/None, output order,
  last-item paste and result capture remain covered. Space supports both the
  focused checkbox and a keyboard-selected list row; Ctrl+Enter still completes
  on key-up.
- [x] Behavior tests cover 5,003-slip full copy/plain-paste/structured-save
  results, bounded containers, scrolling/recycling, offscreen totals, stale
  source/filter rows and empty filters. Compose/preview/popup integration:
  **71 tests passed**, with no timing assertions. Native desktop focus/navigation
  smoke checks remain separate.
- [x] Repeated the same Release offscreen Skia matrix: three samples per case,
  **477 phase samples / 60 measured window openings**, real rendered frames and
  cache-close assertions. Saved separately as
  `artifacts/measurements/compose-virtualized.json` with a generated summary.
  At 5,000 slips, initial Compose Show/layout drops **6,927 → 960 ms**,
  UI-thread allocation **783.5 → 91.3 MiB**, and realized checkboxes
  **5,001 → 8**. Construction drops **348 → 15 ms**. The 50-bucket case drops
  **5,254 → 42 ms** for Show/layout.
- [x] Diagnostic follow-up isolates the remaining cost: 5,000-slip Compose
  with an empty preview shows/layouts in **37.8 ms**, while hiding selection
  leaves **728.9 ms**. Investigate preview text layout while preserving complete
  copied/saved output. Board thumbnail decoding remains unchanged.

Source size for this step: `CompileWindow.axaml.cs` **468 → 372 lines** plus the
**96-line** selection owner, leaving their combined C# size unchanged. The
ListBox template adds 18 XAML lines. Current Zetl.App top-level inventory:
**52 C# files / 12,043 lines**. This change reduces realized UI work rather than
claiming a total source-size reduction. See the
[measurement report](board-compose-load-measurements.md) for tables, ranges and
offscreen/UI-allocation limitations; these are not native latency or retained-
memory guarantees.

### Board viewport thumbnails — implemented (October 20)

- [x] Row creation now snapshots presentation and asset identity without reading
  image files. `ZetlBoardThumbnailViewport` loads 144-pixel thumbnails for
  realized controls and their virtualization buffer after layout. The selected
  900-pixel preview remains immediate. Reads/decodes stay synchronous on the UI
  thread, with no background results that could populate a retired view.
- [x] Clear retired/recycled Image sources before cache eviction; retain only
  current thumbnail sources plus one preview. Duplicate asset keys still share
  a bitmap. Missing/corrupt thumbnails do not retry on every layout pass; store
  refreshes or returning to the viewport can retry repaired assets.
- [x] Twelve Board behavior cases cover 250-image bounded loading/scrolling,
  released sources, duplicate reuse, on/offscreen asset replacement, caption
  and new-note drafts, project changes, repaired thumbnails and close guards.
  **57 Board/preview/popup integration tests passed**. No timing assertions.
- [x] The original mixed Release/offscreen Skia workload plus image scroll
  phases completes **513 phase samples / 60 measured openings**, saved as
  `artifacts/measurements/board-viewport-thumbnails-full.json` with its summary.
  At 250 distinct images: construction **475.1 → 7.3 ms**, combined construction
  + Show/layout **497.1 → 41.6 ms**, opening reads/decodes **251 → 7**, and
  estimated decoded bitmap storage **12.86 → 1.87 MiB**. The settled cache holds
  three visible thumbnails plus one preview. Layout initially traverses two
  viewports, explaining six thumbnail decodes plus the selected preview.
- [x] Middle/start/end jumps decode three thumbnails each and keep four cache
  entries; repeated assets need zero new reads/decodes. Unrelated refreshes
  retain zero image reads/decodes, and every close clears all cache entries.
  Returning to an evicted distinct thumbnail decodes it again. Native memory
  reclamation is not established by cache-entry counts.
- [x] Investigated higher text timings in a focused Board-only diagnostic
  (144 phases / 27 openings). The original mixed warmup/interleaving yields
  5,000-text-slip Show/layout **30.1 ms**, range **20.1–33.2 ms**, overlapping
  the baseline range. No text or repeated-asset speedup is claimed.

Source size for this step: Board code-behind **760 → 758 lines** plus the
**59-line** viewport owner; total C# grows by **57 lines** to make viewport
ownership/retry behavior explicit. Current Zetl.App inventory is **53 C# files /
12,100 lines**. See the [measurement report](board-compose-load-measurements.md)
for full tables and limits. A representative photo/screenshot corpus and native
focus/scroll checks remain separate. Large Compose preview layout is the next
measured target.

### Compose text-preview budget — implemented (October 20)

- [x] `ZetlComposePreview` bounds default TextBox content to 16,384 UTF-16 units
  or 200 lines, preserving CR/LF/CRLF and surrogate-pair boundaries. Small
  output uses its original string. The pure 27-line helper contains only the
  prefix policy; formatting remains in the existing Core helpers.
- [x] Large previews state the displayed/total size and preserve full text via
  Show full preview / Limit preview. Changes to selection, source, session,
  format, headings or TSV width restore the bounded view. Small output collapses
  the status row. Full formatting is still computed/cached per input update;
  the budget bounds layout rather than changing output generation.
- [x] Copy, paste and structured/flattened save independently capture complete
  output. Coverage includes Formatted/Plain/TSV data beyond the displayed
  prefix, rich HTML tails, 5,003 selected slips, expansion/reset, empty output,
  source/filter changes and key-up completion. **89 related tests passed**;
  additional format/session reset assertions passed separately. No timing tests.
- [x] Re-ran the mixed Release/offscreen Skia workload, with a separate expanded
  preview variant: **522 phases / 63 measured openings**, saved as
  `artifacts/measurements/compose-bounded-preview.json` and its summary. Compared
  with the immediately preceding Board run, 5,000-slip initial Compose layout
  drops **854.6 → 57.3 ms**, with UI allocations **91.17 → 5.94 MiB**. Paired
  combined opening medians drop **884.2 → 85.3 ms**. The 250-long-slip layout
  drops **752.3 → 57.9 ms**.
- [x] The explicit full view still shows all 740,022 characters and costs
  **942.7 ms / 91.35 MiB** for layout. This is an intentional default-preview
  tradeoff, with full inspection available, not text virtualization or deferred
  work omitted from the measurements. Small-case timings remain noisy; the
  250-slip case did not improve in this run.
- [x] Exported and inspected separate real-Skia frames for small, bounded,
  expanded and long-text previews. The notice/button fit and small output has
  no status row. Visual-run artifacts are under
  `artifacts/measurements/compose-preview-visual-check-screenshots`; native
  focus, renderer and real-data checks remain separate.

Source size: Compose code-behind **372 → 394 lines**, plus the **27-line**
prefix helper and **9 additional XAML lines**. Total C# grows by **49 lines**;
current Zetl.App inventory is **54 C# files / 12,149 lines**. This step reduces
rendering work and adds an explicit display choice, not a source-size reduction.
Remaining measured allocations include 17.57 MiB during 5,000-slip construction,
8.93 MiB for Select All and 28.12 MiB for standalone Formatted HTML output.
Formatter/snapshot ownership is the next candidate. See the
[measurement report](board-compose-load-measurements.md) for tables and limits.

### Formatter assembly and HTML snapshot scope — implemented (October 20)

- [x] `ZetlTreeText.Formatted` now owns the common document assembly used by
  Compose and Formatted views. One builder appends line spans; shared indentation
  avoids split arrays/per-line strings. Trimming builder chunks before ToString
  avoids a second full document string. Unicode separators, whitespace, blank
  lines, group order and nested depths match the prior output.
- [x] HTML Compose snapshots selected non-image slips once and retains bucket
  metadata for headings and styling. Unselected DTO/style copies are removed.
  A lazy whole-project ID set preserves links to unselected, excluded and image
  slips; the set is built only if wiki links require it. The shared HTML body
  renderer accepts a resolver and reuses it across slips. Serialized contracts,
  rich task boxes, typography, markup, TSV and complete output are unchanged.
- [x] The previous assembly/snapshot strategy lives only in
  `tools/BoardComposeLoadProbe/ComposeFormatterBaseline.cs`, linked into tests.
  **161 targeted tests passed**, including differential Unicode/chunk-boundary
  cases, nested/empty/reordered groups, subset link scope, styles/tasks, full
  output, view export and runtime clipboard paths. Adding 1,000 inline styles
  to an unselected slip leaves subset allocations unchanged. No timing tests.
- [x] Paired Release measurement with alternating order and exact output checks:
  **648 phases / 63 measured openings / 90 matching formatter pairs**, recorded
  separately in `artifacts/measurements/compose-formatter-allocations.json`.
  At 5,000 slips, Formatted text allocation drops **8.758 → 2.966 MiB** (~66%).
  Ten-slip HTML subsets drop **1.814 → 0.056 MiB** (~97%); with wiki links,
  **1.818 → 0.368 MiB** (~80%). Full HTML drops **27.814 → 25.995 MiB** (~7%)
  in the paired projection comparison, which shares the current HTML renderer.
- [x] Compose construction allocation falls **17.57 → 11.78 MiB** and Select
  All **8.93 → 3.14 MiB** relative to the preceding run. Long-text construction
  falls **14.67 → 8.66 MiB**. Short timing samples remain noisy: long-text
  formatting was slower in the paired median despite allocating less. The
  report retains ranges and does not claim every workload became faster.

Production source change spans three existing Core files: **74 additions /
42 removals, net +32 lines**. No new production class or package was needed;
the existing tree-text abstraction now owns the shared assembly. Zetl.App's
inventory remains **54 C# files / 12,149 lines**. See the
[measurement report](board-compose-load-measurements.md) for full tables and
method limits. Full HTML still allocates ~26 MiB; its Markdown block/inline
stages are the next candidates to profile. Native focus/render checks remain separate.

### Markdown rendering allocations — implemented (October 20)

- [x] Block lines, list items and nested inlines now append into one caller-owned
  Markdown emission buffer. The shared HTML helper appends escaped spans/entities
  directly, avoiding intermediate replacement strings for text/code/link values.
  Null/empty inline styles bypass normalization and return the original text.
- [x] Parsing, nonempty style handling, task markup, safe-link policy and wiki
  resolver order retain their behavior. The previous emitter/escaping lives in
  the probe/tests only; it shares the unchanged parser and link policy.
- [x] **185 targeted tests passed**, including exact differential outputs,
  nested/empty ASTs, 500 deterministic malformed cases, escaping, resolver order,
  zero-allocation empty styles, shared views/exports, Compose and runtime paths.
  The solution and Release probe build succeeded.
- [x] Separate before/after rendered runs each completed **891 phases / 69
  measured openings**, with **51,375 stage output comparisons / 99 formatter
  pairs**, plus frame/cache checks. At 5,000 ordinary slips, full HTML allocation
  drops **25.995 → 17.297 MiB (~33%)**; mixed Markdown drops **34.032 → 24.744
  MiB (~27%)**. Parsed emission falls **10.910 → 5.341 MiB (~51%)** for ordinary
  slips and **11.714 → 5.913 MiB (~50%)** for mixed Markdown. Empty-style
  preparation falls **3.128 MiB → 0**. Parser allocation is unchanged.

Production source change spans two existing Core files: **75 additions /
25 removals, net +50 lines**. This batch reduces allocations rather than source
size; Zetl.App remains **54 C# files / 12,149 lines**. No new production class or
package was needed. The [measurement report](board-compose-load-measurements.md)
records timing ranges, stage boundaries and separate report paths. Remaining
individual slip/wrapper strings and the joined HTML body are the next candidate
to measure. Native compositor/focus checks remain separate.

### HTML document assembly — implemented (October 20)

- [x] Body fragments and complete HTML documents use `AppendHtmlBody` to write
  headings, wrappers, list boundaries, picture markup and separators into one
  render-owned buffer. `ZetlMarkdown.AppendBlocksHtml` extends the same buffer
  through each slip's Markdown, removing intermediate inner/wrapper strings and
  the parts list/join. Existing string-returning Markdown callers keep their API.
- [x] Exact output retains platform newlines, empty fragments, title fallbacks,
  inherited/ignored list kinds, styles, task boxes, captions and embedded pictures.
  Compose's selected projection and printable task replacement stay in place.
- [x] **220 targeted tests passed**, including 32 differential view/body option
  combinations, empty and large outputs, embedded image data, buffer chunks,
  resolver order and existing Compose/view/runtime workflows. Solution and Release
  probe builds succeeded; no timing thresholds were added.
- [x] Separate before/after rendered runs each completed **1,071 phases / 69
  measured openings**, including **90 matching assembly pairs**, **99 formatter
  pairs** and **51,375 Markdown stage comparisons**, with frame/cache checks.
  Paired Compose HTML allocation drops **17.297 → 12.336 MiB (~29%)** for 5,000
  ordinary notes, **24.744 → 19.282 MiB (~22%)** for mixed Markdown, and
  **14.187 → 8.248 MiB (~42%)** for 250 long notes. Ordinary body allocation
  drops **16.154 → 11.193 MiB (~31%)**. Short timings vary; ordinary full-document
  median time increases despite lower allocation.

The baseline lives only in `tools/BoardComposeLoadProbe/HtmlAssemblyBaseline.cs`
and tests. It freezes document assembly while sharing current Markdown/grouping
and unchanged public style/link helpers. No new production class or package was
needed. This batch adds **22 net production lines** across two existing Core
files; Zetl.App's inventory remains **54 C# files / 12,149 lines**. See the
[measurement report](board-compose-load-measurements.md) for paired tables and
method limits. Next candidates are redundant first-line scans, style preparation
and printable task conversion. Native compositor/focus checks remain separate.

### HTML preparation and printable task conversion — implemented (October 20)

- [x] Existing-marker detection now checks the first content prefix through a
  trimmed span, without normalization, split arrays or a line-end scan. HTML
  skips this decision when no outer list exists. Blank lines, whitespace, all
  supported line endings, Unicode digits and empty marker bodies keep their output.
- [x] Slip style rules append into the document buffer with the same order,
  normalization, escaping and culture behavior. Default styles allocate nothing.
  Compose requests printable tasks from the body renderer, which replaces exact
  task-input tokens in its buffer before materializing the final string. Full
  output replacement scope is preserved; regular HTML retains input controls.
- [x] **236 targeted tests passed**, including 500 mixed-prefix cases, 2,520
  style combinations, culture formatting, zero-allocation direct calls and
  cross-chunk/idempotent task replacement, plus existing HTML/Compose/view/runtime
  coverage. The solution and Release probe builds succeeded.
- [x] Before/final rendered runs each completed **1,251 phases / 69 measured
  openings**, with 51,375 prefix results, 51,375 style outputs, 30 conversion
  outputs, 90 assembly pairs, 99 formatter pairs and 51,375 Markdown stage outputs
  checked exactly. At 5,000 ordinary notes, Compose HTML allocation falls
  **12.336 → 10.429 MiB (~15%)**; mixed Markdown **19.227 → 14.161 MiB (~26%)**;
  250 long notes **8.248 → 6.247 MiB (~24%)**. Timing gains vary; long-note
  Compose's median increased despite reduced allocation.

This batch adds **7 net production lines** across three existing Core files.
No new production class/package is needed; Zetl.App remains **54 C# files /
12,149 lines**. The [measurement report](board-compose-load-measurements.md)
records before/final comparisons, conversion-stage ownership and historical
baseline scope. Markdown parsing is unchanged at 4.005/6.883 MiB for ordinary/
mixed 5,000-note workloads, making parser line/inline allocation the next target.
Native focus/compositor checks remain separate.

### Markdown parser line and inline allocations — implemented (October 20)

The accumulated cleanup through HTML preparation was committed as **`850b302`**,
after 1,709 Release tests passed with 23 skips and the working tree was clean.
This parser follow-up is a separate change.

- [x] Block parsing reads original line slices without a normalized note copy or
  split array. Empty/trailing lines and CRLF boundaries retain their behavior.
  CR/LF/NEL/FF/LS/PS normalize as before; vertical tabs remain literal, including
  inside code fences. Inline parsing uses compact read-only results for empty/
  plain spans; syntax-bearing spans retain the existing parser.
- [x] A frozen parser from `850b302` lives only in the probe/tests. Fingerprints
  compare all nodes, properties, line/child boundaries and length-prefixed values,
  independent of concrete collection storage. Existing AST types and wiki-token
  decoding remain shared. Full Release suite: **1,720 passed / 23 skipped /
  0 failed**, including 2,000 malformed/nested cases and line-ending/VT boundaries.
- [x] Before/after rendered runs each completed **1,011 phases / 69 measured
  openings**, with **51,375 block trees / 51,375 inline trees / 51,375 Markdown
  emitter outputs / 99 formatter pairs** matching, plus frame/cache assertions.
  Paired block-parser allocation falls **4.005 → 3.204 MiB (~20%)** for 5,000
  ordinary notes and **6.883 → 5.838 MiB (~15%)** for mixed Markdown. Standalone
  ordinary inline parsing falls **0.534 → 0.229 MiB (~57%)**.
- [x] Complete Compose HTML allocation falls **10.429 → 9.551 MiB (~8%)** for
  ordinary notes and **14.161 → 12.906 MiB (~9%)** for mixed Markdown. Long-note
  allocation changes by less than 1%; no general timing speedup is claimed.

Production changes are **14 additions / 2 removals, net +12 lines** in the existing
Markdown file. No new production class or package is needed; Zetl.App remains
**54 C# files / 12,149 lines**. Solution and Release probe builds passed. See the
[measurement report](board-compose-load-measurements.md) for stage boundaries,
before/after paths and timing limits. Remaining parser classification, collection
and required string ownership are candidates to profile. Native platform checks
remain separate.

### Markdown classifier temporary allocations — implemented (October 20)

- [x] Fence/divider/heading/quote/list checks now use trimmed spans and materialize
  matched content only when their existing contract needs a string. Divider
  detection removes a captured predicate; ordered-list prefixes use ASCII span
  checks and span TryParse without a digit substring/enumerator. Existing syntax,
  whitespace, style offsets, task priority, culture and overflow behavior remain.
- [x] Frozen classification/style-target helpers from `3ea1569` live only in the
  probe/tests. A new indented Markdown fixture measures repeated whitespace costs.
  Full Release suite: **1,729 passed / 23 skipped / 0 failed**, including 2,000
  classification cases, indented/Unicode whitespace, code fences, exact syntax
  trees, heading softening, ordered starts and direct allocation checks.
- [x] Before/after rendered runs each completed **1,170 phases / 75 measured
  openings**, with **66,375 block trees / 66,375 inline trees / 66,375 Markdown
  emitter outputs / 108 formatter pairs** matching, plus per-line style ranges
  and frame/cache checks. Indented style-target classification falls
  **4.497 → 0.434 MiB (~90%)**; ordinary classification falls **0.229 MiB → 0**.
- [x] Block-parser allocation falls **3.204 → 2.975 MiB (~7%)** for 5,000 ordinary
  notes, **5.838 → 4.951 MiB (~15%)** for mixed Markdown and **8.914 → 5.056 MiB
  (~43%)** for indented Markdown. Complete Compose HTML falls **9.551 → 9.322 MiB
  (~2%)**, **12.906 → 12.019 MiB (~7%)**, and **16.011 → 12.154 MiB (~24%)**
  respectively. Long-note output changes by less than 1%. Several timing medians
  rise despite reduced allocation; no general CPU speedup is claimed.

Production source changes are **16 additions / 20 removals, net -4 lines** in the
existing Markdown file. No new production class/package is needed; Zetl.App
remains **54 C# files / 12,149 lines**. Solution and Release probe builds passed.
The [measurement report](board-compose-load-measurements.md) records stage
ownership, new-corpus scope, timing ranges and before/after report paths.
Remaining root/paragraph collections and discarded helper content values need
separate profiling. Native platform checks remain separate.

### Markdown root ownership and discarded helper output — implemented (October 20)

- [x] `ParseBlocks` returns a compact owned one-root collection and allocates a
  growable list only on the second root. Order and independent tree lifetimes
  remain intact; paragraph/quote/list children keep their existing storage.
- [x] Private classifiers return spans; nodes materialize strings where needed,
  while style/fence checks discard content without copying it. Ordered-number
  parsing happens only at a new ordered run. An ASCII digit loop removes a
  measured range-check allocation on a long numeric prefix in this runtime.
- [x] Probe root counts, collected outside measurement, show all ordinary/long
  notes have one root. Mixed/indented fixtures each contain **625 one-root /
  4,375 multi-root notes** per 5,000-note repetition. Before/after shapes match.
- [x] Both rendered runs completed **1,170 phases / 75 window openings**, with
  **66,375 block trees / 66,375 inline trees / 66,375 Markdown emitter outputs /
  108 formatter pairs** matching, plus style-range and frame/cache assertions.
  For 5,000 ordinary notes, block parsing falls **2.975 → 2.670 MiB (10.3%)**
  and Compose HTML falls **9.322 → 8.979 MiB (3.7%)**. Mixed/indented parser and
  complete HTML reductions are under 1%; their helper-only classification falls
  **0.434 MiB → 0**. Timing results vary; no general CPU speedup is claimed.
- [x] Final full Release suite: **1,742 passed / 23 skipped / 0 failed**, including
  13 new ownership/allocation tests. The 200-case focused Markdown/Compose run,
  solution build and Release probe build passed. Raw test results are under
  ignored `artifacts/test-results/markdown-ownership`.

Earlier full runs exposed intermittent UI failures: the focus-save Board edit
case failed twice but passed its focused rerun; a control with committed Markdown
code failed an ungrouped moving-picture viewport case. The final optimized run
passed both. No UI behavior/test was altered to obtain that result. This warrants
a separate event-ordering/fixture-readiness investigation, not an assumption that
the failures are solved or a diagnosis of their cause.

Production source changes are **46 additions / 36 removals, net +10 lines** in
the existing Markdown file. No new production class/package is needed; Zetl.App
remains **54 C# files / 12,149 lines**. The
[measurement report](board-compose-load-measurements.md) records current-phase
comparisons, root distribution, timing limits and reproduction commands. Remaining
paragraph/line ownership should be profiled only if its cost justifies more code.
Native platform checks remain separate.

### Intermittent Kastn UI failures — reproduced and corrected (October 20)

The previous checkpoint's focus-save and moving-picture failures were application
reentrancy races. A saved draft could reach the editor/controller before the
window finished its deferred snapshot projection; the Board dialog then read an
older target. Workflows now await the existing snapshot coordinator and recheck
their editor/project state. Picture completion could also restore a scroll anchor
inside an unfinished selection reveal; the reader now lets that reveal own the
offset until it returns.

Twelve permanent regression cases cover those controlled orderings, newer
writing/selection/project/disconnect/close interruptions, coalescing, retirement,
navigation rejection and failed projection recovery. The 23-case focused run
passed; the full Release suite passed **1,754 tests / 23 skipped / 0 failed**,
and the solution Release build passed. A separate repeat harness passed
**500 save/edit cycles / 100 picture moves** and was removed from the normal
test project afterward. This is a
correctness change with **net +43 production C# lines** in existing Kastn owners
and adapters. Zetl.App's source inventory is unchanged. The
[UI race follow-up](kastn-ui-race-follow-up.md) records the evidence, negative
controls, full-suite checkpoint and reproduction commands.

## How the application works

```mermaid
flowchart TD
    Program[Program: command modes and single instance] --> App[App: Avalonia startup]
    App --> Host[ZetlAvaloniaHost: compose services and workflows]
    App --> Preview[Preview runner: scenarios and temporary profile]
    Host --> Keyboard[Platform keyboard backend]
    Keyboard --> Chordl[Chordl: recognize press, tap, hold]
    Chordl --> Router[Gesture router and shortcut coordinator]
    Router --> Store[State store and project service]
    Router --> Windows[Board, capture, Compose, template picker]
    Windows --> Helpers[Placement, activation, dismissal, restoration]
    Host --> Tray[Tray controller and shared menu commands]
    Host --> IPC[Zetl IPC and Kastn control]
    Host --> Diagnostics[Diagnostic log]
    Host --> Notifications[Notifications and activity notes]
```

`Zetl.Core` owns domain state, persistence, output rules, and shared contracts
with `Zetl.Contracts`. `Zetl.Runtime` owns shortcut workflows; `Chordl` owns
gesture recognition. `Zetl.App` adapts those services to Avalonia windows and
native desktop behavior. `Zetl.UI` already supplies shared visual/platform
helpers, including glyph generation, themes, foreground handoff and X11
activation. New abstractions should follow these existing boundaries.

## File responsibilities

Names below link to current source. A candidate is an area to investigate; it
is not a requirement to split that file.

### Application shell and services

| File | What it does and how it connects | Cleanup direction |
| --- | --- | --- |
| [Program.cs](../Zetl.App/Program.cs) | Dispatches version/probe/self-test modes; owns the single-instance mutex; starts Avalonia with platform options. | A parsed startup-options value could replace repeated argument scans if shared with App and host. |
| [App.axaml.cs](../Zetl.App/App.axaml.cs) | Loads resources and window tags; constructs/disposes the host; also builds substantial disposable preview data and windows. | Move preview setup into a named preview runner; keep ordinary initialization short. |
| [ZetlAvaloniaHost.cs](../Zetl.App/ZetlAvaloniaHost.cs) | Constructs runtime/storage/services; connects hook callbacks, popups, settings, tutorial, templates and Kastn. | Extract owners with their state and lifetimes; leave application composition here. |
| [ZetlTrayController.cs](../Zetl.App/ZetlTrayController.cs) | Owns native tray presentation, state selection, icon cache, clicks, warmup and subscriptions. | Already extracted. Consider coalescing refresh posts only if event bursts warrant it. |
| [ZetlPopupCoordinator.cs](../Zetl.App/ZetlPopupCoordinator.cs) | Owns popup registration/display, watcher lifetime, Closing/Closed adapters and per-lane Board caching. | Added during popup cleanup; completion policies and native algorithms retain their existing owners. |
| [ZetlPlatformServices.cs](../Zetl.App/ZetlPlatformServices.cs) | Selects Windows/Linux keyboard and clipboard implementations; includes unsupported fallbacks. | Existing factory boundary is useful. Remove unused imports separately after analyzer verification. |
| [AvaloniaNotificationService.cs](../Zetl.App/AvaloniaNotificationService.cs) | Marshals notifications to UI, maintains bounded history, reuses toast/history windows, writes activity and diagnostics. | Attach a history window's close handler once per window; examine late callbacks after disposal. |
| [ZetlKastnLauncher.cs](../Zetl.App/ZetlKastnLauncher.cs) | Resolves Kastn executable/AppImage/DLL and starts it with project/pipe arguments. | Keep process construction here; optional host-level activation/launch orchestration owner. |
| [ZetlImageUrlResolver.cs](../Zetl.App/ZetlImageUrlResolver.cs) | Parses data/HTTP URLs, bounds downloads, falls back to curl on selected responses, validates and converts images to PNG. | Supply current timeout from the host; preserve the existing injectable HTTP/curl seams. |

The diagnostic writer extracted from the host lives in
[ZetlDiagnosticLog.cs](../Zetl.Core/ZetlDiagnosticLog.cs), alongside other
shared diagnostic support. The host queues through it and starts/disposes it
at the original points in application lifetime.

### Desktop and window helpers

| File | What it does and how it connects | Cleanup direction |
| --- | --- | --- |
| [ZetlPopupWindow.cs](../Zetl.App/ZetlPopupWindow.cs) | Base for capture, Compose, Board and template/menu popups; owns delayed dismissal arming and subclass completion guards. | Keep this existing abstraction; preserve each popup's distinct dismissal outcome. |
| [ZetlClickAwayWatcher.cs](../Zetl.App/ZetlClickAwayWatcher.cs) | Polls foreground/click transitions only while registered popups exist; protects mouse-captured drags. | Registration and watcher lifetime now belong to the popup coordinator. |
| [ZetlWindowActivation.cs](../Zetl.App/ZetlWindowActivation.cs) | Shows/activates windows, retries contested foreground activation, restores internal keyboard focus on X11. | Give each window one activation-attempt owner; investigate repeated timer/Closing-handler registration. |
| [ZetlForegroundService.cs](../Zetl.App/ZetlForegroundService.cs) | Captures opaque Windows/X11 targets; validates Windows process identity before restoring. | A typed foreground-target contract could replace `object?` across host and Board, if it simplifies callers. |
| [ZetlWindowPlacement.cs](../Zetl.App/ZetlWindowPlacement.cs) | Captures pointer/work-window context, fits/anchors windows, applies popup opacity, resists unwanted window-manager moves. | Retain weak per-window state and existing placement math; avoid combining this with focus logic. |
| [ZetlWindowReveal.cs](../Zetl.App/ZetlWindowReveal.cs) | Windows compositor cloaking until initial frames render, with a bounded reveal deadline. | Keep its distinct rendering concern; include its callback lifetime in native smoke checks. |
| [ZetlWindowShortcuts.cs](../Zetl.App/ZetlWindowShortcuts.cs) | Shared Ctrl+Enter/Escape handling; consumes key-down and completes on key-up to prevent leakage into the caller. | Already a valuable functional helper; reuse rather than replace with per-window handlers. |
| [ZetlTopmost.cs](../Zetl.App/ZetlTopmost.cs) | Reasserts topmost status for reused overlays without taking keyboard focus. | Keep separate from foreground activation. |
| [ZetlOverlayWindows.cs](../Zetl.App/ZetlOverlayWindows.cs) | X11 non-focusable overlay behavior and COSMIC-specific unmanaged placement. | Preserve desktop-specific behavior; do not flatten into a generic Show helper. |
| [Win32Interop.cs](../Zetl.App/Win32Interop.cs) | Shared native entry points and structures for hook, focus and placement code. | Centralize truly shared imports; native imports used by one owner can remain local. |
| [ZetlShellFileView.cs](../Zetl.App/ZetlShellFileView.cs) | Detects Windows shell file-list focus so shortcut routing respects file paste. | Keep native-only, cheap hook-thread detection. |
| [WindowsCaptureOriginProvider.cs](../Zetl.App/WindowsCaptureOriginProvider.cs) | Captures a cheap origin target and resolves app/title details lazily under the selected privacy setting. | Keep this separate from foreground restoration; they have different purposes and lifetimes. |
| [ZetlDialogText.cs](../Zetl.App/ZetlDialogText.cs) | Normalizes multiline input into trimmed, nonempty lines for setup/bucket dialogs. | Reuse in Settings, which currently repeats the same algorithm. |

### Main windows and workflows

| File | What it does and how it connects | Cleanup direction |
| --- | --- | --- |
| [BoardWindow.axaml.cs](../Zetl.App/BoardWindow.axaml.cs) | Browses projects/buckets/slips, edits drafts, coalesces refreshes, performs CRUD and child dialogs, starts templates and exports. | Refresh/image reuse completed with measurements; large-bucket initial loading remains a separate performance target. |
| [ZetlBoardImageCache.cs](../Zetl.App/ZetlBoardImageCache.cs) | Owns decoded current-row/preview images, keyed by project/asset/width and retired after controls switch sources. | Added during Board optimization; retains no idle history or encoded bytes. |
| [NoteCaptureWindow.axaml.cs](../Zetl.App/NoteCaptureWindow.axaml.cs) | Edits captured text/image captions and destination/activation choices; creates inline buckets; exposes completion properties to runtime. | An immutable capture-result method could replace host-side property gathering; keep inline bucket mutations explicit. |
| [CompileWindow.axaml.cs](../Zetl.App/CompileWindow.axaml.cs) | Builds grouped slip checkboxes, previews Plain/Formatted/TSV output, gathers copy/paste/save results, finishes projects. | Batch preview updates and capture one output/result snapshot; keep formatting in existing Core helpers. |
| [ZetlSettingsWindow.axaml.cs](../Zetl.App/ZetlSettingsWindow.axaml.cs) | General/Kastn/Chordl/gesture controls, one ApplyTo mapping, and theme controls/pickers backed by a session. | Mapping and session extraction completed; retain explicit UI validation and presentation here. |
| [ZetlThemeEditorSession.cs](../Zetl.App/ZetlThemeEditorSession.cs) | Owns editable theme state, preview, persistence and the latest committed rollback baseline. | Added during the settings cleanup; covered through direct session and headless window workflows. |
| [ZetlTutorialWindow.cs](../Zetl.App/ZetlTutorialWindow.cs) | Presents the tour, reacts to workflow signals, hosts measurement UI through `ZetlTutorialHost` callbacks. | Existing host callback contract is useful; extract session state only if it clarifies transitions. |
| [ZetlHoldLabWindow.cs](../Zetl.App/ZetlHoldLabWindow.cs) | Thin window around the shared measuring panel; applies the chosen threshold. | Keep thin and focused. |
| [ZetlHoldMeasurePanel.cs](../Zetl.App/ZetlHoldMeasurePanel.cs) | Collects tap/hold samples, displays calibration and reports the selected delay through callbacks. | Reused by tutorial/lab already; retain shared calibration logic. |
| [ZetlHoldIndicator.cs](../Zetl.App/ZetlHoldIndicator.cs) | Owns a reused overlay, hold/release/fade phases and render timer; host posts timing events. | Review explicit shutdown ownership and measure before changing frame/update cadence. |
| [TemplatePickerWindow.cs](../Zetl.App/TemplatePickerWindow.cs) | Filters capture/consumable templates, presents summaries, returns a selected template; also declares a one-call-site Grid extension. | Keep selection UI; consider inlining the Grid extension rather than growing a helper framework. |
| [ZetlMenuWindow.cs](../Zetl.App/ZetlMenuWindow.cs) | Fallback menu window using shared `ZetlMenuCommand` entries; closes before executing an action. | The command record is shared with tray; move to its own file only for discoverability. |

### Small dialogs and notifications

| File | What it does and how it connects | Cleanup direction |
| --- | --- | --- |
| [ProjectSetupWindow.axaml.cs](../Zetl.App/ProjectSetupWindow.axaml.cs) | Validates a project name, template choice and bucket setup; host performs creation. | Retain small result contract and shared text helper. |
| [BucketSettingsWindow.axaml.cs](../Zetl.App/BucketSettingsWindow.axaml.cs) | Edits bucket defaults/row length and writes through the store. | Keep domain writes routed through the store. |
| [ProjectExportWindow.axaml.cs](../Zetl.App/ProjectExportWindow.axaml.cs) | Chooses destination and clean/archive mode, then writes a package with supplied assets. | Capture export options/context before awaiting the picker; consider a focused operation if async ownership grows. |
| [ConfirmWindow.axaml.cs](../Zetl.App/ConfirmWindow.axaml.cs) | Small Boolean confirmation dialog. | No extraction justified by current scope. |
| [TextPromptWindow.axaml.cs](../Zetl.App/TextPromptWindow.axaml.cs) | Validates text input and exposes a trimmed value. | No new abstraction needed. |
| [ZetlMessageWindow.cs](../Zetl.App/ZetlMessageWindow.cs) | Important message with optional browser link, used when a transient toast is insufficient. | Keep focused. |
| [ToastWindow.axaml.cs](../Zetl.App/ToastWindow.axaml.cs) | Reuses a transient overlay and hide timer; placement/topmost handled by shared helpers. | Keep non-focusable overlay policy. |
| [NotificationHistoryWindow.axaml.cs](../Zetl.App/NotificationHistoryWindow.axaml.cs) | Displays refreshed notification history; service owns its lifetime. | Fix ownership at the service, rather than adding another window manager. |

### Native clipboard, keyboard and diagnostic modes

| File | What it does and how it connects | Cleanup direction |
| --- | --- | --- |
| [AvaloniaWindowsClipboard.cs](../Zetl.App/AvaloniaWindowsClipboard.cs) | Native clipboard access, owner window/delayed paste rendering, coherent captures, backup/restore, allocation and transactional replacement; includes format codecs and self-test hooks. | Extract pure CF_HTML/DIB conversion helpers first; preserve one owner for native write/rollback sequencing. |
| [ZetlClipboardImages.cs](../Zetl.App/ZetlClipboardImages.cs) | Checks PNG container structure and retains bytes; decodes/re-encodes other clipboard images with Avalonia. | Keep fast PNG retention distinct from full image decoding; compare semantics before sharing with URL normalization. |
| [AvaloniaWindowsKeyboardBackend.cs](../Zetl.App/AvaloniaWindowsKeyboardBackend.cs) | Dedicated STA hook/message-pump thread, callback safety, injection filtering; also declares serialized synthetic-input support. | Existing backend/input split is functional; physical file split alone would not reduce work. |
| [ZetlWindowsSelfTests.cs](../Zetl.App/ZetlWindowsSelfTests.cs) | Live Windows clipboard smoke tests and stress modes, including backup/restore. | Preserve separate native validation; it is not ordinary application workflow code. |
| [ZetlLinuxClipboardProbe.cs](../Zetl.App/ZetlLinuxClipboardProbe.cs) | Command-line live desktop clipboard probe using platform and external clients. | Keep diagnostic mode isolated from normal UI startup. |
| [ZetlIpcSmokeServer.cs](../Zetl.App/ZetlIpcSmokeServer.cs) | Disposable IPC server mode for integration tests. | Keep production command-line entry stable if diagnostic code moves. |

## Concrete opportunities and evidence

### 1. Reuse the multiline-input helper

**Status:** implemented in the first cleanup batch. Evidence below records the original duplication.

**Observed:** `ZetlSettingsWindow.DefaultProjectBuckets` repeats the newline
split, trim, empty-filter and list conversion already implemented by
`ZetlDialogText.SplitLines`. Setup and bucket settings already use that helper.

**Proposal:** route the Settings property through the existing helper, retaining
its current result type if callers require a `List<string>`. This is a small,
direct source reduction with matching semantics. Do not change duplicate-name
handling: later bucket-default resolution has its own policy.

### 2. Supply the image-download timeout from the current settings owner

**Status:** implemented in the first cleanup batch.

**Observed:** `ZetlImageUrlResolver.DownloadTimeout` constructs a new
`ZetlAppSettingsStore` whenever a remote URL resolution reads the timeout. The
host already owns the active settings store, including a possible `--data-dir`.

**Proposal:** pass a current-timeout/settings callback when constructing the
resolver. Keep a suitable default for standalone use and retain HTTP/curl test
injection. This removes repeat store loading on remote-image requests and
makes the active profile's settings explicit. This also changes which profile
supplies the timeout under `--data-dir`, so cover that behavior deliberately.

**Verify:** current settings changes affect later requests; disposable profiles
use their own timeout; cancellation, size/pixel caps and curl fallback retain
their existing behavior. Request latency improvement is not yet measured.

### 3. Attach notification-window lifetime handlers once

**Status:** implemented in the first cleanup batch; disposal-guard review remains open.

**Observed:** `AvaloniaNotificationService.ShowHistory` uses `??=` to reuse the
window, then adds a fresh `Closed` lambda on every call, even when the same
window is already open. The source confirms repeated handler registration;
its practical memory/latency impact has not been measured.

**Proposal:** put construction and close-handler registration in one creation
branch. Review `Show` posts that can arrive after service disposal at the same
time, but treat a disposal guard as a separate behavior/lifetime decision.

### 4. Use a settings draft/result and a theme-editing session

**Status:** implemented as one `ApplyTo` mapping from the controls' draft values
and a separate `ZetlThemeEditorSession`. Evidence below records the original
cross-file copying and theme ownership.

**Observed:** the window initializes many controls from settings, exposes
individual getters, and `ZetlAvaloniaHost.ShowSettingsAsync` manually maps them
back. The same window also owns theme baselines, live preview, file operations
and rollback. Adding a setting currently touches several places.

**Proposal:** define a typed settings draft/result, with one explicit UI mapping
and a separate theme-editor owner. Keep runtime application in a focused host
adapter or settings controller. Preserve unrelated fields and the existing
theme-specific save paths; avoid reflection-based property copying or a new
generic binding framework.

**Benefit:** less cross-file mapping and clearer save/cancel ownership. Moving
individual assignments into another file alone is only an ownership change;
actual source reduction requires removing redundant getter/copy plumbing.

### 5. Give popup sessions one owner

**Status:** coordinator and lifecycle characterization implemented. A typed
foreground-target contract remains an optional follow-up; the original evidence
and preservation rules below describe the extraction boundary.

**Observed:** the host owns click-away registration, per-lane Board dictionaries,
foreground targets, lifecycle logging and repeated completion callbacks.
`ConfigureAndShowPopup`, `RegisterClickAwayPopup`, `ShowBoard`, and
`PositionAndActivate` connect several already-specialized helpers.

**Proposal:** a `ZetlPopupCoordinator` or popup-session class should own
registration and display lifetime while calling the existing placement,
activation and foreground services. A typed foreground-target value is a
possible follow-up, rather than another arbitrary `object?` flowing between
the host, Board and native helpers.

**Preserve:** completion/foreground restoration runs on `Closing` before the
window vanishes; click-away does not steal focus back; capture commits on
click-away while Compose cancels; Board saves its draft; child dialogs suppress
dismissal; target process identity remains checked. Do not make one generic
completion callback erase these differences.

### 6. Reduce Board refresh and bitmap work

**Status:** coalescing, retired-window guards, row reuse and bitmap ownership
implemented and measured above. Initial large-bucket rendering and native memory
profiling remain follow-up measurements. Evidence below describes the original
per-notification rebuilding.

**Observed:** every store `Changed` posts `RefreshFromStore`. That rebuilds
project/bucket/note lists; `RefreshSelectedBucket` disposes every thumbnail,
reads assets and calls `Bitmap.DecodeToWidth` for image slips. The selected
preview is also disposed/read/decoded when rebuilt. Unrelated changes can
therefore repeat image work on the UI thread.

**Proposal:** first coalesce queued refreshes and stop them after window close.
Then retain unchanged rows/thumbnails by stable project/asset identity, with
bounded ownership and disposal. Consult Kastn's existing picture-cache design
before creating another cache, but account for Board's direct-store model.
Keep `ZetlBoardNoteDraft` protection and in-memory new-note drafts intact.

**Measure:** refresh count, asset reads, decode count, UI-thread time and native
bitmap memory for an unchanged image bucket during activity-log updates, plus
editing, project switching and close/reopen. This is a stronger runtime
candidate than the small one-time Settings list allocations.

### 7. Batch Compose preview work and capture results once

**Status:** batching and captured results implemented and measured above.
Large-project layout, allocations and native timing remain follow-up work.
Evidence below describes the original event/getter flow.

**Observed:** source changes rebuild selections and then apply compile defaults.
Selection rebuilding calls `RefreshPreview`; changing mode/row length can
trigger more preview calls. `SelectedNotes` walks controls and creates a list;
the host later obtains `SelectedNoteTexts` through another walk. Every slip is
represented by an eagerly created CheckBox/StackPanel tree.

**Proposal:** compute one selection/output snapshot for completion and batch
preview regeneration while applying a group of changes. Retain current event
semantics and the shared `ZetlComposeOutput`/`ZetlTsv` functions. If large
projects still incur excessive initial layout, measure and consider an
items-control/virtualized presentation as a distinct, larger UI change.

**Verify:** source scope, session filters, tri-state group selection, Plain/TSV/
Formatted output, headings, last-item paste, save-to-bucket and Finish remain
equivalent. Capture counts and allocations before claiming an improvement.

### 8. Share only the common part of template creation

**Status:** shared payload planning and bucket indexing implemented and measured
above. Each application's existing comparison and outcome policies are retained.
Evidence below describes the original duplicated loops.

**Observed:** host `CreateProjectFromTemplate` and Kastn's
`KastnProjectCreationWorkflow` both create a project, resolve buckets, expand
legacy seeds/cards, and emit AddSlip commands. Kastn additionally owns prompts,
async interruption checks, response verification, partial failures and view
assignment. The host currently does not inspect each seed-command response.

**Proposal:** share a pure seed-expansion/command-planning helper in an
appropriate shared project. Keep orchestration and transport-specific outcome
handling separate. Using a bucket-name index could avoid repeat searches if
large templates warrant it. Any change to seed failure reporting deserves an
explicit behavior change and regression coverage, not a silent cleanup.

### 9. Isolate clipboard codecs without dispersing the transaction

**Status:** HTML/bitmap extraction and direct-buffer HTML encoding implemented
and measured above. Native ownership and transaction ordering remain unchanged.
Evidence below describes the original mixed conversion/ownership file.

**Observed:** the largest file, `AvaloniaWindowsClipboard.cs`, contains both
native ownership and CF_HTML/DIB conversion routines, including
`TryExtractHtmlFragment`, `BuildHtmlClipboardBytes`, `AddBitmapFileHeader`, and
`CreateDib`. `ReplaceFormats` centralizes staged target/rollback replacement.

**Proposal:** extract focused HTML and bitmap format helpers where native
clipboard ownership is unnecessary. Keep open/close, allocation transfer,
owner-window rendering and replacement/rollback order under one clear owner.
Sharing constant/codec behavior across readers/writers can reduce duplication;
splitting native methods into partial files alone cannot do that.

**Verify:** UTF-8 byte offsets, malformed formats, DIB variants, exact backup,
all-format replacement, delayed rendering and failure restoration. Portable
codec tests supplement the existing Windows live clipboard self-tests.

### 10. Make repeated activation attempts a per-window session

**Status:** per-window ownership, bounded cleanup and early popup cancellation
implemented and verified above. Native platform requests and focus repair remain
explicit; desktop smoke checks still apply. Evidence below describes the
original independent timers and retained Closing handlers.

**Observed:** both platform activation paths allocate a timer and append a
`Closing` handler on activation; Board and other windows can be activated
again. This makes overlapping attempts and accumulated stopped-timer handlers
worth investigating. A visible focus failure was not reproduced in this pass.

**Proposal:** retain one current activation attempt per window, cancel/replace
it on another Show, and detach its handlers when settled. A small bounded-retry
implementation can be shared across platform paths only if Windows and X11
foreground/focus actions remain explicit. The 60 ms retry cadence and six-try
limit are existing behavior, not redundant code to delete casually.

### 11. Separate preview scenarios from ordinary startup

**Status:** runner extraction and profile ownership implemented and verified
above. Native preview/stress smoke checks remain separate. Evidence below
describes the original combined startup/harness file.

**Observed:** `App.axaml.cs` combines framework startup with extensive disposable
preview seeding, window factories, timers and result logging. The existing
preview profile is intentionally isolated from user data.

**Proposal:** move those functions and state into `ZetlPreviewRunner`. A small
typed startup-options parser can serve Program/App/host if enough duplicate
argument handling is removed. Preserve all existing switches and disposable
profile cleanup. Expect navigability benefits first; this move alone does not
reduce normal runtime work or total source size.

## Suggested order

1. Completed: reuse SplitLines, register history closure once, and supply the
   resolver's current timeout explicitly. See the first cleanup batch above.
2. Completed: consolidate settings result mapping and isolate its theme session.
3. Completed: extract popup-session ownership with characterization coverage for
   key-up, completion, click-away and child-dialog behavior. Native focus smoke
   checks remain part of release validation.
4. Completed: Board refresh/image reuse and Compose preview/result batching,
   with work-count measurements. Profile large Board/Compose buckets separately.
5. Completed: shared template planning and clipboard codecs as independent
   changes, with lookup/allocation measurements above.
6. Completed: per-window activation ownership and preview isolation. Production
   startup now only composes the chosen path. Measure large-bucket rendering
   before choosing additional performance changes; retain native release checks.

Each candidate needs its own concrete before/after check. Record total source
change separately from host line reduction. For runtime changes, record a
repeatable workload, timings/allocations or decode counts, and retained native
resources. Work-count reductions above do not establish an elapsed-time speedup
or a general list of dead code to remove.

## Existing helpers to preserve and decisions to avoid

- Reuse `ZetlPopupWindow`, `ZetlWindowShortcuts`, `ZetlDialogText`,
  `ZetlBoardNoteDraft`, `ZetlComposeOutput`, `ZetlClipboardImages`, the platform
  factories and the extracted tray/diagnostic owners before inventing replacements.
- Keep Core domain mutation/persistence and Runtime keyboard/clipboard workflow
  ordering centralized. UI abstraction must not turn one transaction into
  loosely ordered callbacks in several services.
- Keep explicit native workarounds backed by their current comments and native
  checks: key-up completion, focus handoff before close, process identity checks,
  mouse-capture protection, X11 keyboard focus and non-focusable overlays.
- Clipboard PNG structural inspection and URL full decode/re-encode have
  different costs and guarantees. Similar method names do not establish that
  one can replace the other.
- Avoid an all-purpose Helpers/Utils class, generic window/service frameworks,
  property-copy reflection, and interfaces with only one caller and no useful
  ownership or test boundary. Some existing small helpers should stay small;
  a one-use convenience extension can be inlined if that improves readability.
- The review has not established a list of unreachable private methods. Remove
  code only after checking native/XAML wiring, command-line modes and tests.

Related records: [RC code health](rc-code-health-worklist.md),
[Kastn ownership audit](kastn-mainwindow-audit.md),
[popup memory](zetl-popup-memory.md),
[Windows parity checks](windows-parity-checklist.md).
