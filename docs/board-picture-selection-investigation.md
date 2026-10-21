# Board Picture Selection Investigation

VF-01 investigation against `825a248`, October 20, 2026, on
`codex/abstraction-cleanup`. Status is tracked in the
[code-reduction worklist](code-reduction-worklist.md).

## Failure and reproduction

The original CR-02 full run failed the single-picture 96-card Board case after
selecting `note-95`: the selected card was no longer realized. The immediate
isolated rerun and later full suites passed, so those results did not establish
the cause or resolve the issue.

Both unchanged cases passed again in isolation. A temporary stress test repeated
the original sequence 60 times per representation, for 120 passing cycles.
Controlled image replies then reproduced a real layout defect without relying
on the intermittent test ordering:

1. Render the 96-picture Board and finish the initial viewport's pictures.
2. Select `note-95` while withholding the distant viewport's picture replies.
3. Complete those replies in ascending or descending note order, allowing each
   load and its layout callbacks to run.
4. Check that the selected card still exists and intersects the final viewport.

Against the original production code, both picture-only completion orders failed.
Four controls passed: dual cards in both orders, a newer selection, and manual
scrolling away. The coordinate trace began with `note-95` at **Y=199**, height
**71**, in a **270-pixel** viewport. Neighboring picture loads moved it to
**Y=306**, then evicted it. The exact six-case negative control is recorded in
`vf01-final-regression-before.trx` (**2 failed / 4 passed**).

The Board presenter, viewport control, picture cache and original picture test
have identical Git blobs at `825a248` and the CR-02 parent `9dcc0b4`. This
establishes that the relevant code predates CR-02. A separate historical checkout
was not built; the controlled failures ran against the unchanged Board sources
in the current solution.

## Cause and retained change

Picture controls originally occupied almost no image space before decoding.
Assigning their source grew the image, while hiding the separate "Loading..."
row shrank another part of the card. Those height changes altered virtualized
row estimates and anchor restoration after the selected card had been revealed.

[`KastnBoardPresenter`](../Kastn.App/KastnBoardPresenter.cs) now reserves each
known image's aspect ratio within its existing width/height limits before the
card enters layout. Picture-only loading/error text overlays the reserved image
area, so hiding it does not collapse a separate row. Thumbnail, expanded dual
picture and picture-only controls retain their existing size caps.

Anchor selection, scrolling, picture leases, cache budgets, cancellation and
retired-control guards are unchanged. No selected-card pinning or extra reveal
callbacks were retained. Nonpositive/missing dimensions retain automatic image
sizing; normal picture ingestion already rejects nonpositive dimensions.

The test helper had a separate readiness weakness: it accepted whichever images
were currently realized, then performed another layout after that check. The
original Board test now waits for the requested card as well as loaded images,
and the helper returns from the checked layout without an extra unchecked pass.
The controlled reproduction establishes the product defect independently of
this helper weakness; the original TRX alone cannot distinguish their individual
contributions to that historical failure.

## Validation and limits

- Ten permanent cases cover both completion orders, picture-only and dual cards,
  normal caching and immediate eviction, newer selection, manual scrolling,
  and unchanged card height across loading and cache-hit reconstruction.
- Broader Board/picture/viewport checks: **390 passed / 19 skipped / 0 failed**
  in `vf01-board-picture-stable.trx`, including the original 96-picture cases.
- Solution Release build passed. Full Release suite: **1,863 passed / 23 skipped /
  0 failed** in `vf01-full-release.trx`. Compilation retained only the existing
  LinuxClipboardTests xUnit1031 warning; no new warning was introduced.
- No native desktop/compositor smoke pass or runtime speedup is claimed.

Raw TRX files are under ignored `artifacts/test-results/vf01/`. Temporary stress
and anchor experiments are under ignored `artifacts/analysis/vf01/`; none is
compiled into the final test project. Preferred-selection/pixel-offset trials
were insufficient under immediate eviction, and geometry reservation without
overlaying the status row still failed the original case in broader runs. Those
failed runs are preserved. One early zero-budget diagnostic run was stopped after
its test host stalled; later diagnostic runs used a hang timeout. The retained
fix is validated by the final stable-layout checks rather than those experiments.
