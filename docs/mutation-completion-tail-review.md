# Mutation Completion Tail Review

CR-05 evaluation, October 20, 2026, against `4bfb7a9` on
`codex/abstraction-cleanup`. Supporting context is in the
[pattern audit](code-reduction-pattern-audit.md); status and outcomes are tracked
in the [worklist](code-reduction-worklist.md).

**Decision: retain the existing completion tails.** The prototypes offer little
or no net reduction, while adding an extra method call to explain an already
short, explicit sequence. No production or test source changed in this review.

## What matches

All 26 dispatched handlers in
[`ZetlProjectService`](../Zetl.Core/ZetlProjectService.cs) were classified at
their completion boundary:

| Family | Matching snapshot/publication/response tails | Other outcomes |
| --- | --- | --- |
| Project | Six Updated, two Created | Activation returns a summary with no entity revision; deletion captures a final sequence and returns no payload |
| Bucket | Three Updated, one Created | Deletion publishes Deleted and returns no payload |
| Slip | Six Updated, one Created | Move and soft-delete map the destination bucket; conflict snapshots still refer to the source |
| Reads | None | Four read handlers use their existing response paths |

The matching tails are already three lines:

```csharp
var snapshot = ZetlProjectSnapshotMapper.ToSnapshot(project);
Publish(project, ZetlChangeKind.Updated, ZetlEntityKind.Project, project.Id, project.MetadataRevision);
return Success(command, project, snapshot);
```

`Success`, `Publish`, snapshot mapping and event-subscriber error handling already
have shared implementations. The remaining repetition is their composition.

## Source-count experiments

Six source-count prototypes replaced complete matching tails with private typed
helpers. They retained normal multiline signatures and method separation and
counted every changed caller plus the helper. Each was compared independently
with the 1,320-line service at the checkpoint; negative net counts mean savings.

| Prototype | Callers | Helper lines, including separator | Service after | Net lines |
| --- | ---: | ---: | ---: | ---: |
| Project Updated only | 6 | 9 | 1,317 | -3 |
| Bucket Updated only | 3 | 10 | 1,324 | +4 |
| Slip Updated only | 6 | 11 | 1,319 | -1 |
| Project Created and Updated | 8 | 10 | 1,314 | -6 |
| Bucket Created and Updated | 4 | 11 | 1,323 | +3 |
| Slip Created and Updated | 7 | 12 | 1,318 | -2 |

The first three keep Updated as a fixed event kind. The latter three add an
explicit change-kind argument at each call and include the matching creation
tails; none introduces a mutation callback, transaction engine or runtime type
dispatch. Slip calls retain an explicit source/destination/Deleted bucket
argument as applicable.

Keeping all three Updated-only helpers would save **zero lines** overall.
Keeping all three Created/Updated variants would save **five lines**. Selecting
only the two reducing Created/Updated variants would save **eight lines**, with
22 helper lines and two additional completion methods. That small subset is
possible, but does not make the shared behavior clearer enough to justify the
indirection in this review.

Full candidate source texts and counts are saved locally under ignored
`artifacts/analysis/cr05-completion-tails/` as `.cs.txt` files and
`source-counts.json`. These are counting prototypes, **not compiled or tested
implementations**. They were never substituted into the production project.

## Behavior that must remain explicit

- Mapping occurs before publication. `Publish` synchronously invokes subscribers;
  mapping inside the later `Success` call would move it after subscriber work.
- Response construction and payload serialization currently happen after
  publication. Prebuilding the whole response before publishing would change
  that order, including when the mutable project's change sequence is read.
  Reentrant observers make these distinctions observable. This review does not
  change or endorse a new reentrancy contract.
- A successful move or soft-delete returns the slip in its destination bucket.
  Its stale-target conflict is built earlier from the source bucket. Passing the
  original bucket to every completion helper would be incorrect.
- Slip deletion is an Updated event after moving into Deleted. It also retains
  the existing two sequence advances characterized in CR-01. Bucket and project
  deletion publish Deleted and have different acknowledgement shapes.
- Project deletion's final sequence is captured before removing the project;
  ordinary success construction cannot replace that response unchanged.
- Activation publishes no entity revision and returns a lane-aware summary.
  Read responses must not acquire mutation publication as a side effect.
- Validation and durable store operations stay before completion. Their errors
  must not begin publishing events or get swallowed by a broader completion
  exception handler.

These differences rule out collapsing all outcomes into an inferred generic
`Success` operation. They do not make a typed helper impossible; they make it
necessary to preserve the same explicit data and ordering for very small savings.

## Validation and revisit criteria

Existing [`ZetlProjectServiceTests`](../Zetl.Tests/ZetlProjectServiceTests.cs)
cover detailed successful publication, rejected-mutation silence, subscriber
failure handling, full conflict/current records, cached acknowledgements and the
different slip/bucket/project success shapes through the CR-01–CR-03 cases.
Those tests are relevant to any future implementation, but the counting
prototypes were not run against them. A future ordering change would also need
controlled reentrant-subscriber cases; ordinary success tests alone are
insufficient evidence for equivalence.

No application build or tests were rerun for this documentation-only outcome.
The unchanged production baseline has a passing Release build and **1,822 passed /
23 skipped / 0 failed** in the CR-04 full suite. Production remains **248 C# files /
56,520 lines**; the worklist's cumulative reduction remains **152 lines**.
No runtime or allocation improvement is claimed. VF-01 remains open separately.

Revisit if more handlers make the same typed completion substantially more
repetitive, or if a concrete correctness requirement needs one completion owner.
Until then, the existing three-line sequence is the preferred implementation.
