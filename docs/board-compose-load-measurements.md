# Large Board and Compose loads

Measured October 20, 2026 on the current `codex/abstraction-cleanup` working
tree. The baseline exposed Compose's eager checkbox tree and Board's eager
thumbnail decoding. The follow-ups below record Compose selection virtualization
and Board thumbnails on viewport demand against that preserved baseline. A
subsequent bounded-preview follow-up addresses the remaining large text layout.

## Method

[BoardComposeLoadProbe](../tools/BoardComposeLoadProbe/README.md) runs the actual
windows against disposable stores and real PNG assets, with no production host,
keyboard hook, clipboard, IPC or user-profile access. It uses Avalonia.Headless
with dummy drawing disabled and Skia enabled, and validates rendered frames.
Construction is measured separately from Show/layout/two forced render ticks.

Environment: Release, .NET 10.0.8, Windows build 26200, AMD Ryzen 7 8845HS.
Three samples per case followed a ten-slip Board/Compose warmup. There were
477 recorded phase samples, including 60 measured window openings. Tables show
medians; ranges are available in the generated full summary. Before each window
sample the probe collects prior garbage. This helps isolate window costs but
does not simulate ordinary interactive GC scheduling.

Text fixtures contain a slip label, 100 repeated characters and a second line.
The long-text case uses 250 slips with 4,096 characters each. The many-bucket
case spreads 5,000 slips over 50 seeded buckets, plus protected infrastructure;
only the active bucket's 100 slips are checked initially. Half the text slips
have a previous session ID in memory for filter measurements. Image fixtures
are distinct 1024×576 flat-color PNGs, with a separate repeated-asset case.

Timing and allocation intervals exclude fixture generation, persistence during
seeding, persisted-store loading, metadata inspection and diagnostic GC. Managed
allocation counts cover the UI thread, not renderer/native allocations. Image
files are likely warm from seeding and compress well; this is not a cold-disk or
photographic corpus benchmark. Offscreen results are not native compositor
latency, input latency, memory retained after settling, or cross-machine targets.

## Compose: control realization dominates large loads

| Slips in one bucket | Board construction ms | Board Show/layout ms | Compose construction ms | Compose Show/layout ms | Compose layout UI allocations MiB |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 250 | 2.5 | 37.1 | 8.8 | 520.9 | 40.8 |
| 1,000 | 2.3 | 24.6 | 31.0 | 1,450.4 | 155.3 |
| 5,000 | 3.2 | 27.2 | 348.1 | 6,927.2 | 783.5 |

The 5,000-slip Compose layout ranged from 5,935 to 7,053 ms. Its selection panel
contained 5,001 checkboxes: one for the bucket and one per slip. Construction
alone allocated another 73.9 MiB on the UI thread. Board instead realized four
note containers for the same 5,000 row models; its existing list virtualization
keeps text-row layout bounded by the viewport.

Two diagnostic variants isolate the initial Compose layout. They modify only
the probe's window after construction and are not proposed product behavior:

| 5,000-slip Compose variant | Show/layout ms | Layout UI allocations MiB |
| --- | ---: | ---: |
| Normal | 6,927.2 | 783.5 |
| Selection panel hidden | 794.4 | 98.9 |
| Preview text emptied | 5,881.0 | 692.8 |

Hiding selection retains its allocated checkbox models/controls and leaves the
large preview intact, but bypasses that panel's layout/template realization.
Clearing the preview leaves most of the cost. The 50-bucket case is consistent
with that result: Compose takes 5,254.0 ms / 675.0 MiB to show, realizes 5,050
checkboxes, and initially previews only 100 selected slips.

Core work is much smaller in the 5,000-slip single-bucket case:

| Core operation | Median ms |
| --- | ---: |
| Enumerate compilable slips | 3.0 |
| Formatted plain-text output | 6.3 |
| Formatted HTML output | 45.9 |
| TSV text output | 4.3 |

HTML output allocated 27.4 MiB on the UI thread in that case, which is a later
opportunity, but it is not built for the initial text preview. The dominant
initial cost lies in the UI rather than these formatters.

Large interactions are also affected. With 5,000 slips, Select None takes
798.0 ms / 169.4 MiB, Select All takes 398.7 ms / 36.2 MiB followed by 976.9 ms
of preview layout, and session filtering takes 1,270.1 ms / 226.9 MiB followed
by 2,870.5 ms / 383.0 MiB of layout. These phases include control state changes
or control-tree rebuilding; earlier preview batching does not remove that work.

The long-text case shows a second cost to revisit after virtualizing selection:
250 long slips take 875.6 ms / 63.5 MiB for initial Compose Show/layout. The
normal 5,000-slip window with selection hidden still needs about 794 ms to lay
out and render its large text preview.

## Compose follow-up: selection data and virtualized rows

`ZetlComposeSelection` now owns ordered slip selection and bucket totals. A
flat, bounded ListBox realizes bucket headers and slip checkboxes on demand.
Group and bulk changes publish one final preview; individual slip changes
update the bucket's checked count directly. Source/session changes detach the
previous model. Copy, paste and structured save read every selected data row,
including slips that have never been realized.

The same Release workload completed again: three samples per case, 477 phase
samples and 60 window openings, with real offscreen Skia rendering. The original
JSON remains `board-compose-loads.json`; follow-up JSON and generated summary
are `compose-virtualized.json` and `compose-virtualized.summary.md` under
`artifacts/measurements`. The probe now records Compose data-row and realized-row
counts in addition to checkbox counts; the baseline had only checkbox counts
for Compose. No intervals, fixtures or render ticks changed.

| Slips | Construction ms before → after | Show/layout ms before → after | Layout UI MiB before → after | Realized checkboxes before → after |
| --- | ---: | ---: | ---: | ---: |
| 250, one bucket | 8.8 → 4.4 | 520.9 → 331.7 | 40.8 → 7.3 | 251 → 8 |
| 1,000, one bucket | 31.0 → 5.3 | 1,450.4 → 296.1 | 155.3 → 18.4 | 1,001 → 8 |
| 5,000, one bucket | 348.1 → 15.2 | 6,927.2 → 960.1 | 783.5 → 91.3 | 5,001 → 8 |
| 5,000, 50 buckets | 258.2 → 22.1 | 5,254.0 → 42.1 | 675.0 → 5.9 | 5,050 → 8 |
| 250 long slips | 16.5 → 6.8 | 875.6 → 660.6 | 63.5 → 30.8 | 251 → 8 |

The 5,000-slip Show/layout now ranges from 893.6 to 971.3 ms: an 86% reduction
in its median time and an 88% reduction in UI-thread allocations for that
phase. Construction allocations fall from 73.9 to 17.5 MiB. Smaller-case
timings are not monotonic; warmup, scheduling and GC noise still matter.
These are comparisons of this workload on this machine, not general speed
guarantees or native input/compositor measurements.

| 5,000-slip interaction | Median ms before → after | UI allocated MiB before → after |
| --- | ---: | ---: |
| Select None | 798.0 → 10.4 | 169.4 → 0.05 |
| Select All | 398.7 → 37.3 | 36.2 → 8.9 |
| Full preview layout after Select All | 976.9 → 800.1 | 101.5 → 85.8 |
| Session filter rebuild | 1,270.1 → 40.7 | 226.9 → 8.7 |
| Filtered layout | 2,870.5 → 426.7 | 383.0 → 41.9 |
| Close after filtering | 345.3 → 5.2 | 39.6 → 0.2 |

The remaining bottleneck is now easier to isolate. With 5,000 slips, emptying
the preview before Show reduces layout to **37.8 ms / 4.6 MiB**; hiding only
selection leaves **728.9 ms / 89.1 MiB**. The long-text case also remains costly.
Preview text layout deserves the next Compose investigation. Any preview
budgeting must preserve full output when copying, pasting or saving.

Behavior coverage includes 5,003-slip copy/plain-paste/structured-save results
in store order, bounded realization, scrolling and recycled checkboxes,
offscreen bucket totals, single-preview bulk changes, source/session resets,
empty filters, keyboard selection/Space and Ctrl+Enter key-up completion.
Tests assert output and work counts, without timing thresholds. Native desktop
focus/navigation smoke checks remain separate.

## Board baseline: eager image preparation defeats viewport savings

| Image slips | Construction ms | Show/layout ms | Initial reads / decodes | Realized rows | Estimated decoded bitmap MiB |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 25 distinct | 59.9 | 20.9 | 26 / 26 | 3 | 2.8 |
| 100 distinct | 197.1 | 21.9 | 101 / 101 | 3 | 6.2 |
| 250 distinct | 475.1 | 21.2 | 251 / 251 | 3 | 12.9 |
| 250 copies of one asset | 9.5 | 19.2 | 2 / 2 | 3 | 1.8 |

The extra decode is the selected 900-pixel preview; thumbnails are requested at
144 pixels. For 250 distinct images, decoder calls alone account for a median
416.3 ms, while asset-reader calls account for 49.9 ms. Board constructs every
thumbnail before the ListBox can benefit from realizing only three visible
rows. The decoded-byte estimate is pixel width × height × four and excludes
Skia object/cache overhead and temporary decoder memory.

The existing cache is doing its intended job: repeated assets share thumbnails;
unrelated refreshes perform zero reads and zero decodes in every measured image
case. The 250-image unrelated refresh takes 4.9 ms, and the probe confirms zero
cache entries after every Board close. That bookkeeping check does not by
itself prove native process memory reclamation. Process snapshots reached a
private-byte high-water mark near 1,185 MiB during this whole stress run; they
combine temporary UI garbage, caches and renderer state and are not evidence
of a leak or the retained size of one window.

## Board follow-up: thumbnails follow realized rows

`ZetlBoardThumbnailViewport` now requests 144-pixel thumbnails after layout
discovers the realized rows, including Avalonia's small virtualization buffer.
Row construction captures captions, origin and asset identity without reading
image files. The selected 900-pixel preview still loads immediately. Each
viewport update clears sources on retired/recycled controls before releasing
unused cache entries; only current thumbnail sources and one selected preview
remain cached. Duplicate asset keys still share their bitmap.

Loading stays synchronous on the UI thread. This removes bucket-wide thumbnail
work without introducing worker results, cancellation races or delayed writes
into another project's rows. Failed thumbnails are remembered only for the
current controls and asset keys; a store refresh or leaving/re-entering the
viewport can retry them. They do not read/decode again on every layout pass.

The comparison uses the original mixed workload and warmup, with three samples
per case and the same opening intervals. Added middle/start/end scroll phases
follow the existing unrelated-refresh measurement in each image case. The run
completed **513 phase samples / 60 window openings**, with non-null thumbnail,
bounded-cache, rendered-frame and cache-close assertions. Data is saved as
`artifacts/measurements/board-viewport-thumbnails-full.json` and its generated
`.summary.md`; earlier baseline and Compose data remain separate.

| Image slips | Construction ms before → after | Show/layout ms before → after | Combined opening ms before → after | Opening reads / decodes before → after | Settled bitmap MiB before → after |
| --- | ---: | ---: | ---: | ---: | ---: |
| 25 distinct | 59.9 → 9.9 | 20.9 → 46.3 | 79.5 → 58.4 | 26 / 26 → 7 / 7 | 2.85 → 1.87 |
| 100 distinct | 197.1 → 6.9 | 21.9 → 35.7 | 221.6 → 42.1 | 101 / 101 → 7 / 7 | 6.19 → 1.87 |
| 250 distinct | 475.1 → 7.3 | 21.2 → 34.0 | 497.1 → 41.6 | 251 / 251 → 7 / 7 | 12.86 → 1.87 |
| 250 copies of one asset | 9.5 → 7.5 | 19.2 → 22.7 | 28.2 → 30.2 | 2 / 2 → 2 / 2 | 1.78 → 1.78 |

Combined opening is the median of each repetition's construction + Show/layout,
not the sum of independently rounded medians. Thumbnail work moves into the
layout phase, so construction alone overstates the opening improvement. For
250 distinct images, combined opening falls about **92%**, initial decodes
about **97%**, and the decoded bitmap estimate about **85%**. Duplicate assets
already needed only two decodes and show no measured speedup.

Seven initial decodes means one selected preview plus six thumbnail requests
across layout's initial viewport and automatic scrolling to the selected last
row. The settled viewport realizes three thumbnails and keeps four bitmaps,
rather than all 251. Subsequent jumps to middle/start/end load three thumbnails
each and keep the same four-entry cache. At 250 distinct images these scroll
phases take medians of **10.4 / 12.9 / 14.0 ms**, including layout/rendering.
The repeated-asset case performs zero new reads/decodes on those jumps.
Returning to an evicted distinct thumbnail decodes it again; the cache does not
retain a history of every visited row. These are offscreen jumps, not native
wheel/input latency measurements or a guarantee for high-resolution photos.

Unrelated refreshes still read/decode zero images in every measured image case;
the 250-image case takes 5.1 ms. Every close leaves zero cache entries. These
checks establish ownership bookkeeping, not native memory reclamation.

An initial Board-only diagnostic run (`board-viewport-thumbnails.json`, 144
phases / 27 openings) showed higher text-layout timings. The complete mixed run
retains the original warmup and interleaving: its 5,000-text-slip Show/layout
median is 30.1 ms, range 20.1–33.2 ms, versus the baseline's 27.2 ms and
23.9–27.9 ms. No text speedup is claimed. Workload ordering/warmup and scheduling
make short timings sensitive, so the main table uses the complete mixed run.

Twelve Board behavior cases cover large-bucket reads, scrolling/recycling,
bounded caches and detached sources, duplicate reuse, on/offscreen replacement,
caption/new-note drafts, source changes, repaired thumbnails and closed-window
refresh guards. Board/preview/popup integration passes **57 tests**. The fixture
remains flat-color generated PNGs with likely warm files; a representative
photo/screenshot corpus and native focus/scroll smoke checks remain separate.

## Compose follow-up: bounded text preview with full output

The default preview now shows at most **16,384 UTF-16 code units or 200 lines**.
`ZetlComposePreview` takes an exact prefix, preserves line endings, and avoids
cutting a surrogate or CRLF pair. Small output reuses its complete string.
When limited, the window states the displayed/total character counts and that
copy, paste and save include all selected slips. **Show full preview** expands
the complete text; **Limit preview** returns to the bounded view. Selection,
source, session, format, headings or TSV-width changes restore the default
bounded view. The status row collapses entirely for small output.

This is a visible preview tradeoff, not text virtualization: large output is
partially displayed by default, and expanding it can still incur the old layout
cost. The full formatted text remains computed and cached per input change;
the budget limits TextBox shaping/layout rather than full-output formatting.
Completion independently formats all selected slips and captures the result.
It never uses the displayed prefix, including for flattened saves and rich HTML.

The comparison below uses the immediately preceding Board follow-up's mixed
run (`board-viewport-thumbnails-full.json`) and the new
`compose-bounded-preview.json`. The new run adds a separate expanded-preview
variant for the largest text case: **522 phase samples / 63 measured openings**,
three samples per case, otherwise the same fixtures and rendering intervals.
The summary now includes displayed preview character counts. Earlier reports
remain preserved under their separate filenames.

| Compose case | Initial Show/layout ms before → after | Layout UI MiB before → after | Displayed characters before → after |
| --- | ---: | ---: | ---: |
| 250 slips, one bucket | 121.2 → 136.8 | 7.33 → 6.05 | 37,022 → 14,642 |
| 1,000 slips, one bucket | 272.9 → 128.4 | 18.42 → 6.04 | 148,022 → 14,642 |
| 5,000 slips, one bucket | 854.6 → 57.3 | 91.17 → 5.94 | 740,022 → 14,642 |
| 5,000 slips, 50 buckets | 46.8 → 44.0 | 5.89 → 5.92 | 14,822 → 14,642 |
| 250 long slips | 752.3 → 57.9 | 30.81 → 6.27 | 1,036,022 → 16,384 |

At 5,000 slips, initial layout falls about **93%** in both median time and
UI-thread allocation. Its new layout range is **48.4–87.0 ms**, versus
**833.7–891.1 ms** immediately before this step. Combined construction + initial
layout, using paired medians, falls **884.2 → 85.3 ms**. The long-text combined
opening falls **760.7 → 64.5 ms**. Short cases are sensitive to warmup, scheduling
and run ordering: the 250-slip layout did not improve, and no universal timing
guarantee is implied. These remain offscreen measurements, not native input or
compositor latency.

| 5,000-slip interaction | Median ms before → after | UI allocated MiB before → after |
| --- | ---: | ---: |
| Select None | 11.2 → 1.1 | 0.05 → 0.05 |
| Select All | 45.5 → 23.9 | 8.91 → 8.93 |
| Preview layout after Select All | 922.5 → 21.4 | 85.76 → 0.90 |
| Session filter rebuild | 43.2 → 12.4 | 8.72 → 8.72 |
| Filtered layout | 495.0 → 31.9 | 41.92 → 2.29 |

The existing phase name `Full preview layout` means layout after Select All;
it now displays the bounded preview. The separate `Compose full preview` view
explicitly expands the full 740,022 characters before Show. That opt-in costs
**942.7 ms / 91.35 MiB** for layout in this run. Thus the full text remains
available, and its expense has not been hidden in an unmeasured deferred task.

Full-output formatting remains a meaningful next target. The 5,000-slip window
still allocates **17.57 MiB** during construction, and Select All allocates
**8.93 MiB** despite the smaller text view. The standalone Core formatter in
this run allocates **8.76 MiB** for Formatted text and **28.12 MiB** for Formatted
HTML; rich HTML is still built only at completion. These figures motivate
investigating formatter/snapshot ownership, rather than another UI layout change.

Validation: **89 Compose/preview/popup integration and boundary tests passed**,
including character/line limits, CR/LF/CRLF, surrogate boundaries, complete
Formatted/Plain/TSV clipboard and save results beyond the preview, structured
and flattened saves, 5,003 selected slips, expansion/reset behavior and key-up
completion. Added format/session reset assertions passed separately. Tests use
output and work counts, with no timing thresholds. Optional screenshot export
also checked small, bounded, expanded and long-text views using real Skia;
the notice and button fit, and small output has no status row. The visual run
is separate from reported timings (`compose-preview-visual-check.json`, with
PNG files in its sibling `-screenshots` directory). Native checks remain separate.

## Formatter follow-up: shared text assembly and selected HTML snapshots

Compose and the Formatted document view now share `ZetlTreeText.Formatted`.
One StringBuilder appends normalized, indented line spans without split arrays,
per-line interpolated strings or a complete indented string per slip. Trailing
whitespace is removed through builder chunk spans before the final string is
materialized, avoiding another document-sized string. The public IndentedText
helper uses the same append path. Group order, depth, whitespace, empty lines
and Unicode line-ending normalization retain their previous behavior.

HTML Compose now snapshots selected non-image slips once, with project/bucket
metadata for ancestor headings and list styling. It no longer maps every
unselected slip into a DTO or clones their inline-style ranges. Text strings
were already shared references in those DTOs; this change removes snapshot
objects/style copies, not duplicated unselected text bytes. A lazy whole-project
ID set resolves links to unselected, excluded and image slips without reading
their content. It is built once when a wiki link is actually resolved. HTML
rendering also reuses one resolver delegate across slips. Task boxes, markup,
typography, headings and the clipboard body fragment remain unchanged.

`--compare-formatters` adds paired Core phases using the pre-change assembly/
snapshot strategy in `ComposeFormatterBaseline.cs`. That file is compiled only
by the probe and tests. Both HTML variants use the current shared renderer, so
the paired HTML comparison isolates Compose projection rather than claiming to
freeze the whole historic renderer. Both formatter paths are warmed on ten
slips; before/after order alternates across repetitions. Returned strings are
compared ordinally outside each timing/allocation interval.

The mixed Release/offscreen run completed **648 phase samples / 63 measured
openings**, three repetitions, including **90 exact-output pair comparisons**.
Results are `compose-formatter-allocations.json` and its generated summary.
The subset cases select ten slips out of the seeded project; the linked subset
adds references to an unselected last slip and a missing ID, then restores the
fixture before opening windows. Seeding, equality checks and temporary text
changes remain outside measurement intervals.

| Paired Core workload | UI allocated MiB before → after | Median ms before → after |
| --- | ---: | ---: |
| Formatted text, 5,000 slips / one bucket | 8.758 → 2.966 | 27.19 → 3.44 |
| Formatted text, 5,000 slips / 50 buckets | 8.761 → 2.963 | 14.18 → 3.81 |
| Formatted text, 250 long slips | 9.977 → 3.975 | 3.05 → 5.31 |
| HTML, all 5,000 slips | 27.814 → 25.995 | 66.71 → 58.10 |
| HTML, 10 of 5,000 slips | 1.814 → 0.056 | 4.13 → 0.20 |
| HTML, 10 of 5,000 slips with wiki links | 1.818 → 0.368 | 3.66 → 1.68 |

The single-bucket Formatted text allocation falls about **66%**. Unlinked
subset HTML allocation falls about **97%**, to roughly **57 KiB**. Linked subset
HTML falls about **80%**; its whole-project ID set remains necessary. Full HTML
improves about **7%** in the paired projection comparison, because rendering
all 5,000 selected slips still dominates. This is not a 97% improvement for
every HTML compose.

Allocation reductions are clearer than short timings in these three samples.
For example, the new 5,000-slip text time ranges from 3.02 to 25.28 ms, and the
long-text median is slower despite allocating about 60% less. No universal
speedup or timing threshold is implied. The earlier bounded-preview display
and full-output choices are unchanged; UI layout medians also remain noisy.

Compared with the immediately preceding bounded-preview run, 5,000-slip Compose
construction allocations fall **17.57 → 11.78 MiB**, and Select All allocations
fall **8.93 → 3.14 MiB**. Long-text construction falls **14.67 → 8.66 MiB**.
The whole rendered workload still checks thumbnail sources/bounds, rendered
frames and empty image caches after close.

Validation: **161 targeted tests passed**, covering shared views/exports,
runtime clipboard workflows, full Compose output, nested/empty/reordered groups,
Unicode separators and whitespace, rich inline/block styles, printable tasks,
image exclusion and links to unselected/excluded/image/missing slips. New tests
also exercise deterministic differential text cases across chunk boundaries
and confirm that adding 1,000 inline styles to an unselected slip adds no subset
render allocations. That assertion checks work, not elapsed time. Serialized
snapshot contracts and TSV formatting are unchanged.

Full-selection HTML still allocates about **26 MiB** in this workload. Its
Markdown block/inline rendering pipeline is the next area to profile;
the avoided full-project snapshot was only part of its cost.

## Markdown follow-up: shared emission buffer and empty-style fast path

The stage baseline exposed two avoidable costs. Paragraph/quote lines and list
items each produced a StringBuilder and string before joining or appending to
another builder. Empty inline-style lists still went through normalization's
collections and sorting pipeline. These costs were present even in ordinary
two-line notes without Markdown styling.

`ZetlMarkdown` now appends block lines and nested inlines into its caller's
buffer. `ZetlHtml.AppendEscaped` writes unchanged spans and escaped entities
directly into that buffer, avoiding replacement strings for text, code and
link attributes. Existing string-returning escape helpers retain their contract.
Null/empty inline-style lists return the original text immediately. Parsing,
nonempty style normalization, safe-link policy, task markup and wiki resolver
order are unchanged. The parser's allocation cost is therefore unchanged too.

Both Release/offscreen reports contain **891 phase samples / 69 measured window
openings**, three repetitions, with the same ten scenarios. They add 5,000 mixed
Markdown notes covering headings, quotes, lists/tasks, code, emphasis, escaped
characters and links. Each run checks **51,375 stage outputs** against the frozen
previous emitter and **99 formatter pairs**. Results and generated summaries
are saved separately as `markdown-rendering-before` and `markdown-rendering-after`
under `artifacts/measurements`.

| Core workload | UI allocated MiB before → after | Median ms before → after |
| --- | ---: | ---: |
| Full HTML, 5,000 ordinary slips | 25.995 → 17.297 | 40.44 → 36.78 |
| Full HTML, 5,000 mixed Markdown slips | 34.032 → 24.744 | 20.92 → 18.01 |
| Full HTML, 250 long slips | 18.414 → 14.187 | 5.92 → 4.99 |
| Emit parsed ordinary slips | 10.910 → 5.341 | 9.94 → 6.67 |
| Emit parsed mixed Markdown slips | 11.714 → 5.913 | 11.44 → 5.04 |
| Emit parsed long slips | 10.054 → 5.983 | 1.85 → 0.83 |
| Parse + emit ordinary slips | 14.915 → 9.346 | 23.08 → 19.72 |
| Parse + emit mixed Markdown slips | 18.597 → 12.795 | 12.40 → 9.81 |
| Empty-style preparation, 5,000 slips | 3.128 → 0 | 3.23 → 0.21 |

Full HTML allocation falls **33%** for ordinary slips, **27%** for mixed
Markdown and **23%** for long slips. Isolated emission falls about **51% / 50% /
40%** respectively. Parsing remains **4.005 / 6.883 / 2.106 MiB**. These phases
overlap in work and are not additive. Preparsed ASTs and the empty style list
are constructed outside the corresponding intervals; the standalone string
escape phase still measures the unchanged helper. Stages use a fixed resolver
for `target`/`missing`, while full HTML resolves actual project identities.

The frozen `MarkdownHtmlBaseline.cs` preserves emission and old replacement
escaping only; it deliberately shares the unchanged parser/link policy. The
existing `ComposeFormatterBaseline` also shares the current HTML renderer, so
its paired HTML phases cannot reconstruct the Markdown before state. Full HTML
figures above compare the two separately recorded runs. Fixed stage order and
three repetitions limit timing conclusions: mixed full-HTML ranges overlap
(15.45–22.85 ms before, 13.47–23.15 ms after). Allocations are the stronger result;
there is no universal timing claim or portable timing threshold.

Validation: **185 targeted tests passed**, including 27 differential Markdown
inputs, manually constructed nested/empty ASTs, 500 deterministic malformed
syntax cases, buffer/escaping boundaries, resolver call order, zero-allocation
empty styles, shared views/exports, Compose and runtime clipboard paths. All
rendered-frame, thumbnail source/cache bounds and cache-close checks passed in
the workload. The solution and Release probe builds succeeded. Native focus/
compositor behavior and renderer-thread allocations remain outside this probe.

The remaining full HTML allocation includes parser objects, final strings and
document assembly. `HtmlBodyParts` still builds individual slip strings and a
parts list before joining the body; that is the next candidate to measure before
extending the append abstraction across the document boundary. No parser rewrite
or document-wide buffer change is included in this batch.

## HTML assembly follow-up: one buffer through wrappers and Markdown

The previous pass still returned an inner HTML string per slip, interpolated a
second string around it, accumulated those strings in `HtmlBodyParts`, and joined
the parts into a body or full document. `AppendHtmlBody` now writes wrappers,
headings, image markup and separators directly into a document buffer. Markdown's
new `AppendBlocksHtml` entry point writes into that same buffer; its existing
string-returning API wraps the append path for other callers. Full documents and
body fragments use the same assembly path. No shared mutable buffer or pool is
introduced, and each render still returns its own complete string.

Platform newline separators, empty fragments, title fallback, list-run boundaries,
whole-slip blocks, typography, task boxes, captions and embedded-image markup keep
their previous output. Compose retains its selected snapshot projection and the
existing printable task replacement after rendering. Parser/style preparation and
image data-URI construction have not been redesigned in this batch.

`--html-assembly` records three pairs using `HtmlAssemblyBaseline.cs`, a frozen
copy of the prior list/string assembly and Compose projection. It shares current
grouping, Markdown emission, public style helpers and link policy, so it isolates
this pass rather than reconstructing earlier implementations. Both paths warm on
ten notes, alternate measurement order by repetition and compare strings ordinally
outside each interval. Body/document phases receive prebuilt snapshots but include
grouping, parsing and style preparation; Compose includes its projection and task
replacement. The phases overlap and cannot be added together.

Before and after Release/offscreen runs each completed **1,071 phase samples /
69 measured openings**, three repetitions. Each includes **90 matching assembly
pairs**, the existing **99 formatter pairs**, and **51,375 Markdown stage output
checks**. The separate reports and summaries are `html-assembly-before` and
`html-assembly-after` under `artifacts/measurements`. The paired figures below
come from the after run, with the previous assembly measured alongside the new
one on the same fixture.

| Paired workload | UI allocated MiB before → after | Median ms before → after |
| --- | ---: | ---: |
| Compose HTML, 5,000 ordinary slips | 17.297 → 12.336 | 32.75 → 31.07 |
| Compose HTML, 5,000 mixed Markdown slips | 24.744 → 19.282 | 17.21 → 10.63 |
| Compose HTML, 5,000 slips / 50 buckets | 17.265 → 12.054 | 10.32 → 7.79 |
| Compose HTML, 250 long slips | 14.187 → 8.248 | 3.54 → 3.15 |
| Body fragment, 5,000 ordinary slips | 16.154 → 11.193 | 42.51 → 27.41 |
| Full document, 5,000 ordinary slips | 16.270 → 11.195 | 24.68 → 27.93 |
| Body fragment, 5,000 mixed Markdown slips | 19.402 → 13.884 | 11.57 → 8.21 |
| Full document, 5,000 mixed Markdown slips | 19.519 → 13.886 | 26.72 → 7.77 |
| Body fragment, 250 long slips | 14.128 → 8.189 | 4.08 → 4.33 |

Compose allocation falls another **29%** for ordinary notes, **22%** for mixed
Markdown and **42%** for long notes. Body/document assembly falls about **31%**
for ordinary notes and **28–29%** for mixed Markdown. This does not mean every
timing improved: the ordinary full-document median increases, with overlapping
ranges of 24.23–37.52 ms before and 21.64–30.31 ms after; long-note body timing
also rises slightly. Allocation savings are clearer than these short samples.

Validation: **220 targeted tests passed**, including 32 differential combinations
of title/headings, bucket versus slip lists, custom sections and picture content.
Additional cases exercise empty fragments/documents, title fallbacks, nested and
mixed list runs, inherited/ignored kinds, styles, resolver call order, printable
tasks, large text and embedded-image data crossing buffer chunks. Existing
Markdown, view export, Compose and runtime clipboard tests also pass. The full
solution and Release probe builds succeeded. Rendered frames, thumbnail sources,
cache bounds and close checks passed throughout the workload. Image document
phases use placeholders; embedded image markup/data is checked in differential
tests. Native compositor/focus behavior remains outside these measurements.

Remaining candidates include `FirstContentLineStartsWithMarkdownListMarker`,
which still normalizes/splits text even when no outer list needs that decision,
and per-slip style preparation. Mixed Compose also still converts task inputs
with whole-output string replacements. Measure these separately before changing
their ownership or policies; the parser itself remains unchanged.

## HTML preparation follow-up: prefix scans, style append and printable tasks

Profiling separated three remaining costs. The old first-content-line check
normalized/split the complete note and allocated **1.755 MiB** for 5,000 ordinary
notes or **1.993 MiB** for 250 long notes. It ran even when no outer list needed
the answer. Default style emission built a rules list for every note, adding
**0.153 MiB** over 5,000 notes. Mixed Markdown's standalone printable task string
conversion allocated **3.885 MiB** after the rendered string already existed.

HTML now checks for an outer list before looking for an existing Markdown
marker. The marker helper trims leading whitespace through a span, skipping
blank lines, and inspects only the marker prefix; the marker syntax cannot cross
a line break. This avoids both whole-note splitting and finding the end of a
long first line. Alignment/font/size/color rules append directly into the caller's
buffer in the previous order, using the same normalization and font escaping.
Default styles append nothing and allocate nothing.

Compose requests printable task boxes from the body renderer. The renderer
replaces checked/unchecked input markup in its StringBuilder before creating the
final string. Replacement still covers the entire output, in the previous order,
and uses the same exact tokens. Regular HTML bodies/documents retain their input
markup by default. Typed task lists, inherited/whole-slip tasks and escaped literal
input text retain their prior output. Parser and stored inline-style semantics
are unchanged; no cache, new production class or package was introduced.

`--html-preparation` adds six diagnostic phases plus exact scan/style/conversion
checks. The before and final Release/offscreen reports each contain **1,251 phase
samples / 69 measured openings**, three repetitions. Each verifies **51,375 prefix
results**, **51,375 style outputs**, **30 conversion outputs**, **90 assembly pairs**,
**99 formatter pairs** and **51,375 Markdown stage outputs**, excluding warmup.
The intermediate `html-preparation-after` report is preserved; the final simplified
prefix implementation is recorded in `html-preparation-final` and its summary.

| Production workload, before → final | UI allocated MiB | Median ms |
| --- | ---: | ---: |
| Compose HTML, 5,000 ordinary notes | 12.336 → 10.429 | 25.54 → 12.45 |
| Compose HTML, 5,000 mixed Markdown notes | 19.227 → 14.161 | 14.08 → 11.30 |
| Compose HTML, 5,000 notes / 50 buckets | 12.054 → 10.392 | 10.62 → 8.11 |
| Compose HTML, 250 long notes | 8.248 → 6.247 | 3.79 → 4.45 |
| Body fragment, 5,000 ordinary notes | 11.193 → 9.286 | 19.87 → 8.04 |
| Full document, 5,000 ordinary notes | 11.195 → 9.287 | 20.55 → 8.41 |
| Body fragment, 5,000 mixed Markdown notes | 13.884 → 12.777 | 8.88 → 8.46 |
| Full document, 5,000 mixed Markdown notes | 13.886 → 12.779 | 8.83 → 7.43 |

Compose allocation falls another **15% / 26% / 24%** for ordinary, mixed Markdown
and long-note output respectively. Direct prefix/default-style calls allocate
zero bytes in warmed tests. The diagnostic stage loops record **40 bytes** per
batch from their interface enumeration, versus 1.755/0.153 MiB before for 5,000
ordinary notes. Actual rendering also skips unnecessary marker calls entirely.
The stage corpus includes every raw slip/caption, while HTML takes only applicable
branches, so stage figures cannot be summed to reconstruct a full render.

Full production figures compare the matching current `Formatted HTML`, body and
document phases across the before/final reports. Historical paired baselines
retain older projection/assembly/task strategies, so their current differences
include more than this pass. Stage inputs, style buffers and conversion buffers
are created outside their intervals. Style append omits per-style ToString, matching
its caller-buffer contract. Both conversion phases produce a result string; the
initial unconverted HTML string is outside the interval. With no task matches,
the string path returns that existing string whereas the buffer path materializes
one, so conversion-stage allocation alone is not an end-to-end comparison. The
full-render figures above include the final string ownership correctly.

These are three-sample allocation results, not universal timing gains. Ordinary
Compose timing ranges overlap (20.08–30.16 ms before, 8.92–23.03 ms final), and
long-note Compose's median rises despite allocating less. The 50-bucket body
median also rises, with one 26.35 ms final sample. No timing threshold was added.

Validation: **236 targeted tests passed**. New checks cover all eight line endings,
blank/whitespace-only prefixes, empty marker bodies, Unicode digits, 500 deterministic
mixed-prefix cases, 2,520 style/normalization combinations, culture formatting,
zero-allocation direct calls, repeated replacement across buffer chunks and default
versus printable HTML. Existing full-document, embedded-picture, list, link,
Compose, view export and runtime clipboard tests pass. Solution and Release probe
builds succeeded. Rendered frames, thumbnail sources/cache bounds and cache-close
assertions passed across the full workload. Native focus/compositor behavior and
renderer-thread allocations remain separate.

Markdown parsing still allocates **4.005 MiB** for 5,000 ordinary notes and
**6.883 MiB** for mixed Markdown. `ParseBlocks` still normalizes/splits complete
note strings before constructing its block/inline objects. This is the next
candidate to profile, with syntax and malformed-input behavior held fixed.

## Markdown parser follow-up: line slices and compact plain-inline results

After cleanup checkpoint `850b302`, the parser still allocated a normalized note
string when line endings changed, a split-line array, and a growable inline list
even for a single plain text run. `ParseBlocks` now reads original string slices
one line at a time. Empty and trailing lines are retained, CRLF is one boundary,
and CR/LF/NEL/FF/LS/PS follow the former ReplaceLineEndings behavior. Vertical tabs
remain literal content, including in fenced code. There is no new line-enumerator
object or production class.

The inline parser returns an empty read-only result for empty text and a compact
single-run result when a span has none of its syntax characters (backtick, bracket,
asterisk or tilde). The existing parser handles syntax-bearing spans unchanged,
including recursively parsed children. Whole-span plain strings retain their
original reference. AST node types, values, ordering and line/child boundaries
remain identical; concrete collection storage is not part of the read-only AST
contract. Production changes total **14 additions / 2 removals, net +12 lines**
in the existing Markdown file.

`--parser-stages` records current/frozen block and standalone inline parsers using
`MarkdownParserBaseline.cs`, captured from `850b302`. AST definitions and wiki-token
decoding remain shared. Outside intervals, fingerprints retain every node/property,
line and child boundary with length-prefixed text, checking structure that identical
HTML alone could hide. Both parsers warm on ten notes. Stage order is fixed, so
timing differences are exploratory.

Before/after Release/offscreen reports each contain **1,011 phase samples / 69
measured openings**, three repetitions. Each verifies **51,375 block trees**,
**51,375 inline trees**, **51,375 Markdown emitter outputs** and **99 formatter
pairs**, excluding warmup, with rendered-frame/thumbnail/cache-close assertions.
Reports and generated summaries are `markdown-parser-before` and
`markdown-parser-after` under `artifacts/measurements`.

| Paired parser workload in after report | UI allocated MiB before → after | Median ms before → after |
| --- | ---: | ---: |
| Block parser, 5,000 ordinary notes | 4.005 → 3.204 | 13.24 → 6.78 |
| Block parser, 5,000 mixed Markdown notes | 6.883 → 5.838 | 4.44 → 4.59 |
| Block parser, 250 long notes | 2.106 → 2.066 | 1.20 → 0.63 |
| Standalone inline parser, 5,000 ordinary notes | 0.534 → 0.229 | 8.64 → 0.61 |
| Standalone inline parser, 5,000 mixed Markdown notes | 2.251 → 1.945 | 1.58 → 1.43 |

Block-parser allocation falls **20%** for ordinary notes and **15%** for mixed
Markdown. Standalone ordinary inline parsing falls **57%**. Long block parsing
improves only **2%**, because its text/node strings still dominate. Standalone
inline stages parse each whole raw note; the block parser invokes inline parsing
on lines/children, so these phases are not additive.

Matching current Compose HTML phases across the two reports show:

| Complete Compose workload | UI allocated MiB before → after | Median ms before → after |
| --- | ---: | ---: |
| 5,000 ordinary notes | 10.429 → 9.551 | 28.72 → 17.34 |
| 5,000 mixed Markdown notes | 14.161 → 12.906 | 13.33 → 12.75 |
| 250 long notes | 6.247 → 6.203 | 3.27 → 3.13 |

Full Compose HTML therefore allocates another **8–9%** less for ordinary/mixed
notes, with less than 1% change for long notes. Historical emitter/assembly
baselines share the current parser and cannot reconstruct prior parser costs.
Compact read-only collections can also change emission traversal allocations,
even without emitter source changes. No phase savings should be added together.
Timing remains noisy: mixed block parsing's paired median increases despite lower
allocation, and full ordinary HTML ranges overlap (9.33–30.36 ms before,
16.69–27.23 ms after). No universal speedup or timing threshold is implied.

Validation: full Release suite **1,720 passed / 23 skipped / 0 failed**. New cases
cover the seven normalized line-break sequences plus literal vertical tabs,
mixed separators, empty/trailing lines, fences, 2,000 deterministic malformed/
nested inputs, large text and smaller plain-inline allocation with original
string reuse. The full solution and Release probe build succeeded. Test logs
are under ignored `artifacts/test-results/markdown-parser`. Native compositor/
focus and platform-gated probes remain separate.

The remaining parser costs include required line/node strings, collection storage
and repeated block classification. Profile those responsibilities before another
parser change; do not broaden syntax or replace the parser on the strength of
this corpus alone.

## Markdown classification follow-up: spans instead of trimmed temporary strings

The classification helpers used string Trim/TrimStart before checking fences,
dividers, headings, quotes and lists. Indented ordinary lines therefore created
temporary strings even when every check failed. Divider detection also captured
a marker in an All predicate, allocating on plain lines. Ordered-list recognition
materialized a digit substring and enumerated it before parsing the number.

These helpers now inspect trimmed spans. Only a successful match materializes the
content/language string needed by the existing parser contract. Divider checks use
IndexOfAnyExcept; ordered prefixes use an ASCII digit span check and span TryParse.
Whitespace rules, quote's single optional space, heading limits, task priority,
ASCII-only ordered prefixes, overflow fallback, culture behavior and style-target
offsets retain their prior values. Parser node/collection ownership and inline
syntax are unchanged. Production source is **16 additions / 20 removals, net -4
lines** in the existing Markdown file, with no new production class/package.

`--classification-stages` measures frozen/current StyleTargetWithinLine against
prebuilt diagnostic lines. The baseline helpers come from `3ea1569`. The method
combines classification with content-range scanning, without building AST nodes;
actual parsing takes different branches, especially within fences. Input
normalization/splitting and range comparisons remain outside helper intervals.
Stage order is fixed, so the short timings are exploratory. The helper costs
must not be added to full parsing/rendering costs.

The workload now includes **5,000 indented Markdown notes**, adding three spaces
to each line of the existing mixed corpus, including literal code. Both before/
after Release/offscreen reports contain **1,170 phase samples / 75 measured
openings**, three repetitions, with **66,375 block trees / 66,375 inline trees /
66,375 Markdown emitter outputs / 108 formatter pairs** matching. Style-target
ranges are also compared for every diagnostic line. Rendered frames, thumbnails,
cache bounds and cache-close assertions pass. Reports and summaries are
`markdown-classification-before` and `markdown-classification-after` under
`artifacts/measurements`.

| Paired style-target classification in after report | UI allocated MiB before → after | Median ms before → after |
| --- | ---: | ---: |
| 5,000 ordinary notes | 0.229 → 0 | 2.73 → 3.05 |
| 5,000 mixed Markdown notes | 1.335 → 0.434 | 1.07 → 0.45 |
| 5,000 indented Markdown notes | 4.497 → 0.434 | 3.90 → 0.66 |
| 250 long notes | 0.011 → 0 | 0.07 → 0.12 |

The indented helper allocation falls about **90%**; the mixed corpus falls **67%**.
Plain/default/divider calls allocate zero bytes in warmed direct tests. Structured
lines still create content strings under the current helper contracts; this is
not a zero-allocation Markdown parser.

Matching current phases across the separate before/after reports show:

| Complete workload | UI allocated MiB before → after | Median ms before → after |
| --- | ---: | ---: |
| Block parsing, 5,000 ordinary notes | 3.204 → 2.975 | 5.73 → 7.65 |
| Block parsing, 5,000 mixed Markdown notes | 5.838 → 4.951 | 3.37 → 3.65 |
| Block parsing, 5,000 indented Markdown notes | 8.914 → 5.056 | 5.57 → 3.44 |
| Compose HTML, 5,000 ordinary notes | 9.551 → 9.322 | 16.97 → 18.26 |
| Compose HTML, 5,000 mixed Markdown notes | 12.906 → 12.019 | 13.08 → 13.35 |
| Compose HTML, 5,000 indented Markdown notes | 16.011 → 12.154 | 15.04 → 12.89 |
| Compose HTML, 250 long notes | 6.203 → 6.192 | 2.26 → 3.93 |

Block-parser allocation falls **7% / 15% / 43%** for ordinary/mixed/indented notes.
Complete Compose HTML falls about **2% / 7% / 24%** respectively. Long-note HTML
changes by less than 1%. These numbers isolate this batch through matching current
phases; the older frozen parser's allocation pairs include preceding optimizations.

This is an allocation improvement, with a clear indented-corpus timing gain in
these samples. Ordinary, mixed and long output medians rose despite allocating
less. Ordinary Compose ranges overlap (14.59–18.37 ms before, 15.59–21.07 ms after),
and long Compose ranges also overlap (1.91–3.02 ms before, 2.19–5.49 ms after).
Three samples and fixed helper order do not establish a universal CPU speedup.
No portable timing threshold was added.

Validation: full Release suite **1,729 passed / 23 skipped / 0 failed**. New tests
cover indentation and Unicode whitespace, exact style offsets, empty/malformed
markers, 2,000 deterministic classification cases, fence-aware heading softening,
ASCII versus Unicode ordered prefixes, culture/overflow behavior, complete syntax
trees and direct zero-allocation plain/divider calls. Solution and Release probe
builds passed; raw test results are under ignored
`artifacts/test-results/markdown-classification`. Native focus/compositor behavior
and platform-gated probes remain separate.

Remaining candidates are root/paragraph collection ownership and content strings
materialized by helpers whose callers discard them. Measure required AST storage
separately from those temporary values before adding another abstraction.

## Markdown root ownership and discarded helper output follow-up

`ParseBlocks` now keeps its first root directly and creates a growable list only
when a second root arrives. The returned one-root collection owns its node;
multi-root promotion preserves order and the existing list capacity behavior.
Paragraph/quote/list children retain their existing storage. No pooled or shared
mutable syntax tree was introduced.

The existing parser checks now record `ParserShapes` outside timing intervals.
All ordinary, many-bucket and long-text notes in these fixtures produce one
root. Mixed and indented Markdown each produce **625 one-root / 4,375 multi-root
notes** per 5,000-note repetition. The root-storage benefit therefore depends on
note structure, rather than just character count.

Private fence/heading/quote/list helpers return content spans. Parser nodes still
materialize owned strings; style-target/fence callers discard the spans without
copying content. Ordered numbers are converted only when starting an ordered
run, retaining ASCII-digit syntax, current-culture parsing and overflow fallback.
A direct allocation guard exposed 96 bytes per call from the previous
character-range API for a 10-digit prefix on this .NET 10.0.8 runtime. A simple
ASCII digit loop removes that measured cost; this is a local observation, not a
claim about every runtime or input length.

The preserved `markdown-ownership-before.json` and
`markdown-ownership-after.json` each contain **1,170 phases / 75 measured window
openings / 11 scenarios / 3 repetitions**. Both runs verified **66,375 block
trees, 66,375 inline trees, 66,375 Markdown emitter outputs and 108 formatter
pairs**, plus per-line style ranges and rendered-frame/cache-close assertions.
Their `ParserShapes` arrays match exactly. Generated summaries are saved beside
the reports under ignored `artifacts/measurements`.

Matching current phases across those reports isolate this batch; historical
frozen parser/classifier pairs include preceding passes:

| Workload | UI allocated MiB before → after | Median ms before → after |
| --- | ---: | ---: |
| Block parsing, 5,000 ordinary notes | 2.975 → 2.670 | 5.69 → 6.02 |
| Block parsing, 5,000 mixed Markdown notes | 4.951 → 4.913 | 2.99 → 3.46 |
| Block parsing, 5,000 indented Markdown notes | 5.056 → 5.018 | 3.46 → 3.62 |
| Block parsing, 250 long notes | 2.054 → 2.039 | 1.14 → 1.10 |
| Compose HTML, 5,000 ordinary notes | 9.322 → 8.979 | 19.09 → 17.29 |
| Compose HTML, 5,000 mixed Markdown notes | 12.019 → 11.976 | 13.06 → 13.43 |
| Compose HTML, 5,000 indented Markdown notes | 12.154 → 12.111 | 10.53 → 12.10 |
| Compose HTML, 250 long notes | 6.192 → 6.174 | 3.70 → 4.43 |

Ordinary block-parser allocation falls **10.3%** and complete Compose HTML falls
**3.7%**. Mixed/indented parser reductions are under 1%, consistent with their
12.5% single-root share; their complete HTML reductions are also under 1%.
Helper-only style-target allocation for mixed and indented Markdown falls
**0.434 MiB → 0**, while ordinary/long calls remain at zero. Helper medians fall
**0.446 → 0.304 ms** and **0.635 → 0.449 ms** respectively.

This is an allocation improvement, not a universal CPU speedup. Several parser
and HTML medians rise; ordinary Compose ranges are **15.55–19.41 ms before /
6.11–29.00 ms after**. Only three samples were taken, stage order remains fixed,
and these intervals cannot be added to estimate complete window costs. Native
renderer/compositor behavior and retained-memory/leak measurements remain
separate. Production source grows **46 additions / 36 removals, net +10 lines**
in the existing Markdown file; no new production class or package was added.

Validation: the final restored-source Release run passed **1,742 tests / 23
skipped / 0 failed**, including 13 new ownership/allocation cases. These cover
single-root independence, promotion/order, 4,000-root notes, overflowing ordered
starts, retained text, fence-aware heading output, and zero-allocation structured
style/fence checks. The earlier 200-test focused Markdown/Compose run also passed.
Raw results are preserved under ignored `artifacts/test-results/markdown-ownership`.

The full suite also exposed intermittent UI failures: the focus-save Board edit
case failed in two runs, while its 15-case focused rerun passed. A control run
with committed `3266f5d` Markdown code instead failed the ungrouped moving-picture
viewport case. The final optimized run passed both. These observations establish
suite instability, not a diagnosis or proof that either failure cannot involve
timing changes. No UI test or production workflow was changed to obtain a pass;
draft-saving and viewport test determinism need a separate investigation.

## Implementation order exposed by the measurements

1. **Completed: Compose selection state and virtualized rows.** The follow-up
   above preserves selection/output rules and reruns normal/hidden-panel/empty-
   preview measurements against the original workload.
2. **Completed: Board thumbnails on viewport demand.** Realized rows and their
   virtualization buffer bound thumbnail work and cached images. The follow-up
   above covers distinct/duplicate assets and scrolling. Native/representative-
   corpus measurements remain separate; any future worker decoding would need
   cancellation and stale-result checks.
3. **Completed: bounded Compose preview with full-output actions and expansion.**
   The follow-up above measures both default and full views and verifies complete
   copied/pasted/saved output. Small output remains fully displayed.
4. **Completed: shared text assembly and selected HTML projection.** The paired
   follow-up verifies exact output and measures full versus partial selections.
   HTML links still resolve against all project identities when needed.
5. **Completed: Markdown block/inline emission and empty-style preparation.**
   Stage profiling, frozen-emitter parity checks and the complete rendered
   workload verify the shared-buffer change above.
6. **Completed: HTML document assembly through one buffer.** Paired body,
   document and Compose comparisons verify the shared append path above.
7. **Completed: HTML prefix/style preparation and printable task conversion.**
   Prefix scans and default styles allocate nothing directly; Compose converts
   tasks in its buffer before the final string. Full workload checks are above.
8. **Completed: Markdown parser line and plain-inline allocation.** Frozen syntax
   trees and complete rendered workloads verify original line slices and compact
   read-only results. Normalized separators and literal VT behavior are preserved.
9. **Completed: span-based Markdown classification.** Helper profiling, an
   indented corpus, structural/style parity and complete workloads verify the
   reduction above. CPU timings remain workload-dependent.
10. **Completed: lazy parser root storage and discarded helper spans.**
    Root-shape counts, tree/output parity and complete workloads verify the
    allocation change above; paragraph/quote/list children retain their storage.
11. **Completed: investigate intermittent UI failures.** Repeated runs and
    controlled callbacks reproduced deferred saved-projection and reentrant
    picture-reveal races. Awaiting snapshot application and guarding reveal
    ownership address those orderings; see the
    [UI race follow-up](kastn-ui-race-follow-up.md) for evidence and checks.
12. **Profile remaining paragraph/line ownership only if material.** Separate
    required AST storage from temporary values before adding another abstraction.

No timing thresholds have been added to portable tests. Native renderer/focus
smoke checks and broader hardware/real-data measurements remain separate from
this initial baseline.

## Reproduce

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/board-compose-loads.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/board-compose-loads.json
```

Choose a new output name to preserve the original baseline. The Compose follow-up
used `compose-virtualized.json`; the current Board comparison uses:

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --scroll-images --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/board-viewport-thumbnails-full.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/board-viewport-thumbnails-full.json
```

The current preview comparison adds the expanded variant:

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --scroll-images --expand-preview --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/compose-bounded-preview.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/compose-bounded-preview.json
```

The paired formatter comparison adds the previous assembly/projection paths:

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --compare-formatters --scroll-images --expand-preview --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/compose-formatter-allocations.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/compose-formatter-allocations.json
```

The Markdown follow-up adds stage intervals and the mixed-syntax corpus:

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --markdown-stages --compare-formatters --scroll-images --expand-preview --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/markdown-rendering-after.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/markdown-rendering-after.json
```

The document assembly follow-up adds paired body/full-document/Compose phases:

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --html-assembly --markdown-stages --compare-formatters --scroll-images --expand-preview --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/html-assembly-after.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/html-assembly-after.json
```

The preparation follow-up adds prefix, style and printable conversion stages:

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --html-preparation --html-assembly --markdown-stages --compare-formatters --scroll-images --expand-preview --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/html-preparation-final.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/html-preparation-final.json
```

The parser follow-up adds frozen/current block and inline phases:

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --parser-stages --markdown-stages --compare-formatters --scroll-images --expand-preview --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/markdown-parser-after.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/markdown-parser-after.json
```

The classification follow-up adds helper stages and indented Markdown:

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --classification-stages --parser-stages --markdown-stages --compare-formatters --scroll-images --expand-preview --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/markdown-classification-after.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/markdown-classification-after.json
```

The ownership follow-up uses the same stages and records root-shape counts:

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --classification-stages --parser-stages --markdown-stages --compare-formatters --scroll-images --expand-preview --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/markdown-ownership-after.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/markdown-ownership-after.json
```

The JSON and generated `.summary.md` live under ignored `artifacts/measurements`.
The [probe guide](../tools/BoardComposeLoadProbe/README.md) describes the pilot
and optional native mode. All full workloads completed with rendered-frame/
cache-close assertions, successful summary generation and a Release build of
the probe and referenced applications. The follow-up changes production Compose
selection ownership/realization, bounded text display and Board thumbnail ownership; output and
interaction tests cover those behaviors separately from measurements.
