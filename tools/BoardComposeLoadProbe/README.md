# Board and Compose load probe

Measures real app windows against temporary stores and generated PNG assets.
The production host, keyboard hook, clipboard, IPC and user profile are not
started. Profile generation and persistence are outside the measurement intervals.
The probe has internal access to Zetl.App/Core for typed fixture creation; it
does not add production logging or alter window behavior.

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/board-compose-loads.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/board-compose-loads.json
```

For a quick pilot, use `--counts=100 --image-counts=5 --repetitions=1` with a
separate output path. Counts are bounded to 10,000 slips / 1,000 images and
repetitions to 1–5. Large previews still allocate substantial memory: the original
5,000-slip Compose layout allocated about 784 MiB on the UI thread; selection
virtualization reduced that phase to about 91 MiB in the follow-up. Samples are
saved after each repetition so partial
results remain available if a larger workload fails. Temporary profiles are
removed on normal completion or a handled failure.

Preserve the October 20 baseline by choosing a new output name for follow-ups,
such as `--output=artifacts/measurements/compose-virtualized.json`, and summarize
that file. The current probe reports Compose data/realized rows as well as
checkbox counts; the original baseline only reported checkbox counts for Compose.

The Board viewport follow-up uses the complete workload plus optional scrolling:

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --scroll-images --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/board-viewport-thumbnails-full.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/board-viewport-thumbnails-full.json
```

`--scroll-images` adds rendered middle/start/end jumps after the existing
unrelated-refresh phase for image fixtures. It checks that realized thumbnails
have sources and the cache never exceeds realized image controls plus one
preview. `--board-only` skips Core/Compose samples and Compose warmup for a
focused diagnostic; its changed warmup/interleaving can affect short timings,
so use the full workload for comparisons with the original baseline.

The bounded-preview comparison also measures the explicit full-preview option:

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --scroll-images --expand-preview --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/compose-bounded-preview.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/compose-bounded-preview.json
```

`--expand-preview` adds a `Compose full preview` view for the largest text
fixture, clicking Show full preview before the separately measured Show/layout.
The historical `Full preview layout` phase means layout after Select All and
now measures the default bounded preview; the explicit expanded view measures
the full text. JSON records the character/line budgets, and summaries show the
displayed character count.

`--screenshots` saves first-repetition offscreen Compose frames for text and
long-text fixtures after the measured interval, in a sibling directory named
`<output-name>-screenshots`. Include `--expand-preview` to inspect that view too.
Use a separate run/output for visual checks so PNG encoding does not affect
subsequent timing samples; native mode does not export these offscreen frames.

`--compare-formatters` records paired pre-change/current text assembly and HTML
projection phases, plus HTML subsets of ten slips. Linked subsets in text
fixtures reference the unselected last slip and a missing ID. It warms both
paths on ten slips, alternates measurement order per repetition and asserts
ordinal output equality outside the intervals. The temporary wiki-link text
is restored before window measurements. Its Core warmup supplements the window
warmup listed in the JSON's Warmup description.

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --compare-formatters --scroll-images --expand-preview --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/compose-formatter-allocations.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/compose-formatter-allocations.json
```

`ComposeFormatterBaseline.cs` preserves the prior text assembly and full-project
snapshot strategy, and is linked into the tests for differential coverage. It
shares the current HTML renderer and retains the old post-render string task
conversion. Paired HTML phases now include that conversion difference as well
as projection; the original formatter report preceded the conversion change.
They do not reconstruct every historical renderer implementation. No baseline
implementation is compiled into the production applications.

`--markdown-stages` adds a mixed Markdown fixture at the largest text count
and six Core intervals: parsing, current emission of parsed blocks, frozen
previous emission, parsing plus emission, empty inline-style preparation, and
the existing string escape helper. ASTs and the empty style list are created
outside emission/preparation intervals. Every input's HTML is compared ordinally
outside those intervals. Image fixtures contribute caption text to these stage
checks, while the Compose HTML phases retain their normal image exclusion.

`MarkdownHtmlBaseline.cs` freezes the previous emitter and replacement-based
escaping; it shares the unchanged parser and link policy. It is compiled only
by the probe and tests. The stage resolver treats `target` as present and
`missing` as absent; document rendering uses actual project identities. The
eight-note corpus cycles through plain escaped text, headings, quotes, lists,
tasks, fenced/inline code, emphasis and resolved/missing/blocked links.
Stage intervals overlap in work and must not be added together. In particular,
standalone escaping still measures the unchanged string helper, not the new
append helper. Stage order is fixed, so short timing differences are exploratory.

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --markdown-stages --compare-formatters --scroll-images --expand-preview --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/markdown-rendering-after.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/markdown-rendering-after.json
```

The recorded `markdown-rendering-before.json` was produced before changing the
production emitter; preserve it and use a new output name for subsequent runs.
The paired Compose HTML baseline shares the current renderer, so compare these
separate reports for the full effect of Markdown changes, and use the frozen
Markdown emitter for isolated emission comparisons.

`--html-assembly` adds paired previous/current body-fragment, full-document and
Compose HTML phases and ensures the mixed Markdown fixture is included. The
frozen `HtmlAssemblyBaseline.cs` retains the old parts-list/wrapper/inner-string
strategy, including Compose's selected snapshot projection and printable task
conversion. Grouping, Markdown emission, public style helpers and link policy
stay shared. The original assembly report isolates document assembly; subsequent
preparation/task changes are also included when rerunning these historical pairs.
The baseline is compiled only in the probe/tests.

Both paths receive identical inputs, warm up on ten notes, alternate order each
repetition and compare exact strings outside the intervals. Body/document phases
receive a snapshot created outside their intervals, but still include grouping,
parsing and style preparation. Compose phases include selected snapshot creation
and printable task replacement. The view phases include image placeholders;
embedded image data/markup is covered by differential tests rather than loaded
into this probe's document fixtures. Normal Board image decode/scroll checks
still run independently.

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --html-assembly --markdown-stages --compare-formatters --scroll-images --expand-preview --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/html-assembly-after.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/html-assembly-after.json
```

Preserve `html-assembly-before.json`, recorded before the document-buffer change.
Use the paired `HTML body assembly`, `HTML document assembly` and `Compose HTML
assembly` phases in the after report to isolate this change. Existing formatter
and Markdown pairs measure their own earlier scopes, sharing current assembly
where applicable; their savings must not be added to these pairs.

`--html-preparation` adds six Core intervals: frozen/current first-content-prefix
checks, frozen string/current append style generation, and string/buffer printable
task conversion. It includes the mixed Markdown fixture and warms Core paths on
ten notes. `HtmlAssemblyBaseline` exposes its unchanged frozen scan/style helpers
for these intervals. Prefix results and style output are checked outside the
intervals for every slip; printable results are also compared exactly.

Style buffers and conversion inputs are constructed outside their intervals.
The style append phase reuses a 256-character buffer and omits per-style ToString,
matching its new caller-buffer contract. Conversion phases include producing a
result string; the existing unconverted HTML string and seeded StringBuilder are
outside both intervals. With no task matches, the string path returns that
already-existing string while the buffer path creates its final string, so those
two allocation figures are not an end-to-end comparison. The production renderer
already owns a buffer; compare full Compose phases across the before/final reports
to assess moving conversion before its sole final ToString. Stage order is fixed,
and each slip loop contributes one small interface-enumerator allocation.

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --html-preparation --html-assembly --markdown-stages --compare-formatters --scroll-images --expand-preview --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/html-preparation-final.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/html-preparation-final.json
```

Preserve `html-preparation-before.json`. The final report uses the simplified
prefix check; `html-preparation-after.json` retains an intermediate span-line-loop
measurement. Use current `Formatted HTML`/body/document phases across before and
final reports for this batch. Historical paired baselines retain earlier assembly/
projection/task strategies, so their cumulative differences do not isolate this
preparation change.

`--parser-stages` adds frozen/current block-parser and standalone inline-parser
intervals and ensures the mixed Markdown fixture is present. The baseline freezes
the parser from checkpoint `850b302`; AST types and wiki-token decoding stay
shared. It is compiled only by the probe and tests. Stage order is fixed and both
parsers warm on ten notes. Returned ASTs are fingerprinted outside the intervals,
including every node, property, line, child boundary and length-prefixed text.
Concrete collection storage is outside the read-only AST contract.

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --parser-stages --markdown-stages --compare-formatters --scroll-images --expand-preview --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/markdown-parser-after.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/markdown-parser-after.json
```

Preserve `markdown-parser-before.json`. Frozen/current parser pairs in the after
report isolate parser work; matching current Formatted HTML phases across the
two reports include the full Compose effect. Existing emitter/assembly baselines
share the current parser, so they do not reconstruct historical parser allocation.
Changing read-only AST collection storage can also change emission traversal
allocation; parser and emission phases overlap and must not be added together.

`--classification-stages` adds frozen/current `StyleTargetWithinLine` intervals
and an `indented-markdown` fixture at the largest text count. The fixture prefixes
each mixed-corpus line with three spaces, including code content. It exercises
the existing parser's whitespace handling rather than adding a new syntax mode.
The frozen classification/style-target helpers come from `3ea1569` and compile
only into the probe/tests.

Raw input lines are normalized/split outside the helper intervals. Every resulting
nullable start/length pair is checked outside measurement. The helper includes
fence/divider/heading/quote/list classification and content-range scanning, but
does not build parser nodes or collections. Parser traversal takes different
branches (including its fenced-code state), so these costs are not additive to
whole parsing/rendering. The two helper phases have fixed order; Core warmup
includes ten notes. Parser/formatter comparisons and real window samples still run.

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --classification-stages --parser-stages --markdown-stages --compare-formatters --scroll-images --expand-preview --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/markdown-classification-after.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/markdown-classification-after.json
```

Preserve `markdown-classification-before.json`. Use matching current parser and
Formatted HTML phases across these two reports for this batch's full effect.
The older frozen parser includes preceding line/inline strategies, so its paired
allocation difference also includes earlier optimizations. Frozen/current helper
phases isolate classification's effect on the style-target contract.

With `--parser-stages`, `ParserShapes` records single-root versus multi-root note
counts by fixture/repetition. Counts are collected during the existing structural
checks outside measurement, and warmup entries are cleared. This distinguishes
the common one-block path from cases that still require a growable root list.

The parser ownership follow-up uses the existing stages and indented corpus:

```powershell
dotnet run --project tools/BoardComposeLoadProbe -c Release -- --classification-stages --parser-stages --markdown-stages --compare-formatters --scroll-images --expand-preview --counts=250,1000,5000 --image-counts=25,100,250 --repetitions=3 --output=artifacts/measurements/markdown-ownership-after.json
python tools/BoardComposeLoadProbe/summarize.py artifacts/measurements/markdown-ownership-after.json
```

Preserve `markdown-ownership-before.json`. Matching current parser/HTML phases
across these reports measure the combined ownership changes; classification phases
expose discarded helper content becoming spans. Historical frozen parsers/classifiers
retain older strategies, so their pair differences include earlier passes. A span
returned by a private helper is materialized only when a parser/export caller
needs an owned string; style/fence checks can discard it without copying content.
Ordered-number conversion happens only when starting an ordered list. Direct
allocation guards include long and overflowing numeric prefixes: on the tested
.NET runtime, the previous character-range API allocated for a 10-digit prefix,
so a simple ASCII digit loop preserves the syntax without that allocation.

Default mode uses Avalonia.Headless **with its dummy drawing disabled**, plus
Skia. The probe validates that a rendered frame exists. PNG decoding, fonts,
controls, layout and rendering are real, but the window manager/compositor are
absent. Two render timer ticks and UI queue draining bound each layout phase.
`--native` instead opens windows without activation, uses the app's Windows
software-renderer policy, and waits for two animation frames. Native frames
include scheduling waits and should be reported separately from headless runs.

The generated JSON records:

- Core enumeration and Formatted text/HTML/TSV output costs.
- Window construction separately from Show/layout/render work.
- Board row models versus realized containers, image reads/decodes and their
  elapsed time, cache bitmap count and estimated decoded bytes.
- Compose select-none/all, session filter rebuilds and subsequent layouts.
- Two diagnostic variants at the largest single-bucket size: hide the selection
  panel or empty the preview before showing. They isolate costs and are not
  proposed product behaviors.
- UI-thread managed allocations and process working/private byte snapshots.

The probe warms Board and Compose with ten slips, then collects before each
window sample to reduce previous-window garbage. This does not simulate an
ordinary interactive session's GC behavior. It does not measure cold startup,
persisted-state loading, asset import, renderer-thread allocations, input latency,
clipboard work, or process memory after a long settling interval. Working/private
bytes are snapshots and high-water behavior; they do not prove a leak.

Text fixtures contain a label, 100 repeated characters and a second line. The
long-text fixture uses 250 slips with 4,096 characters each. The many-bucket case
spreads the largest text count across 50 seeded buckets; only the active bucket
is selected initially. Half the text slips have a previous session ID in memory
for the filter scenario. Image fixtures are distinct 1024×576 flat-color PNGs;
the duplicate-image case shares one asset. These compress well and are not a
substitute for a photo/screenshot corpus or a cold-disk benchmark. Asset files
are likely warm from fixture creation.

The generated summary gives medians, ranges and counts rather than asserting
machine-specific timing thresholds. Baseline findings and suggested changes are
in [the measurements report](../../docs/board-compose-load-measurements.md).
