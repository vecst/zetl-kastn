# Kastn saved-projection and picture-navigation races

Investigated October 20, 2026, following intermittent full-suite failures on
`codex/abstraction-cleanup` at `88cb95f`. These were reproducible application
reentrancy problems; readiness assertions confirmed the draft was selected and
dirty before the save started.

## Saved editor text with a stale dialog target

A repeat harness reproduced the focus-save Board edit failure at iteration 8.
An instrumented run caught it again at iteration 413: the store, controller and
editor held `initial draft` at revision 2, while the dialog target still held
`baseline` at revision 1. The editor selection version was unchanged.

`KastnSnapshotCoordinator.ApplyNow` deliberately retains a reentrant delivery
until its current UI projection finishes. The window's synchronous settlement
helper called it and checked only the project ID afterward, so a deferred update
could be mistaken for an applied update. The dialog then resolved its target
from the older window index.

The existing coordinator now exposes `ApplyAsync`. Ordinary synchronous
application returns a completed task; a deferred application waits for the
retained/coalesced projection and the UI update scope to finish. Superseding
deliveries share that wait. Retirement or navigation rejection releases waiters;
a failed deferred projection faults them. The coordinator does not run a native
projection recursively.

`TrySettleSavedEditorSnapshotAsync` awaits that boundary, then rechecks the
project, editor identity, online state, dirty/conflict state and displayed
revision. Board editing, drag/drop, move/restore/delete and add-slip workflows
await the same helper and retain their existing mutation-context checks.

The regression starts a Board edit from a UI property callback inside an
older projection while a newer saved revision is waiting. Before the fix, the
dialog opened before that callback returned. The test now requires it to wait,
resolve the saved target, and stop if typing, reselection, a project change,
disconnect or close occurs while it waits. Owner tests also cover coalescing,
rejected navigation deliveries, retirement, failure and retry.

## Picture completion during a distant selection reveal

The moving-picture harness reproduced a lost target at iteration 63. Traces
showed picture completion restoring an anchor while a section reveal was still
laying out. That restoration requested another reveal, causing nested realization,
retirement and reloads; eventually the selected picture could leave the live set.

Avalonia 11.3.17's [ScrollIntoView implementation](https://github.com/AvaloniaUI/Avalonia/blob/11.3.17/src/Avalonia.Controls/VirtualizingStackPanel.cs#L559-L619)
performs layout passes while revealing an item. The reader now marks that scope
in `ShowViewportSlip`, restores its previous scope in `finally`, and lets the
active reveal own scrolling when a picture completes inside it. Picture
completions outside a reveal retain the existing anchor behavior.

The grouped/ungrouped regression completes an asynchronous picture fetch inside
the bring-into-view callback. It makes the decoded bitmap available beforehand
and pumps the UI queue inside that callback to force the ordering. With the
guard removed, each case produces three nested bring requests. With the guard,
the test requires zero nested requests, the selected picture to remain live,
one decode, and released leases on clear/disposal. Existing moving-picture
coverage still uses a zero decoded-cache budget to exercise actual eviction.

## Validation and scope

The 23-case focused run passed, including the new controlled regressions and
snapshot-owner tests. The final stress run passed **500 focus-save/edit cycles
and 100 moving-picture cycles** (50 grouped / 50 ungrouped).
The repeat harness is saved in ignored
`artifacts/test-results/ui-races/KastnUiRaceReproTests.cs.txt` and removed from
the normal project. Raw TRX files and diagnostic traces remain in that directory;
earlier failures are preserved. These repetitions support the fix without proving
that every UI scheduling combination has been exercised.

Final full Release suite: **1,754 passed / 23 skipped / 0 failed** in
`ui-races-final.trx`, including the 12 new permanent regression cases. The
solution Release build passed. The existing LinuxClipboardTests xUnit1031 warning
remains; no new analyzer warning was introduced.

To run the permanent focused checks and full suite:

```powershell
dotnet test Zetl.Tests/Zetl.Tests.csproj -c Release --filter "FullyQualifiedName~BoardDialogWaitsForSavedProjectionDuringReentrantRefresh|FullyQualifiedName~PictureCompletionDuringSelectionRevealDoesNotReenterViewportNavigation|FullyQualifiedName~KastnSnapshotCoordinatorTests"
dotnet test Zetl.Tests/Zetl.Tests.csproj -c Release
```

This is a correctness fix. No CPU, allocation or source-size reduction is
claimed. Production changes stay in the existing owners and window adapters;
there are 64 added / 21 removed C# lines, net +43. Native focus/compositor smoke
checks and broader real-project image behavior remain separate from these
headless UI and real-IPC checks.
