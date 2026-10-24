# Review and pass-through bucket placement

Recorded during attended Aeryn testing on October 24, 2026. **Notes only; deferred
at the user's request.** No archive routing, bucket hierarchy, or saved JSON was
changed as part of this investigation.

## Intended behavior

Review and pass-through archives should belong to their originating bucket.
For a Journal capture bucket, the intended default structure is:

```text
Journal Week 43 2026
  Sat 10-24
    Capture
      Capture Review
      Passed Through
```

The archive buckets should be children of `Capture`, rather than siblings of the
day buckets at the project root. Apply the same rule to the Shift lane and to
other source buckets; a project-wide pass-through destination loses that local
relationship.

## Observed saved state

The inspected disposable profile is `/tmp/zetl-key-helper-desktop.b7EX4q` on
Aeryn. Its separate project files are:

- `projects/Journal-Week-43-2026-12c880/project.json`
- `projects/Journal-Shift-Week-43-2026-5932d2/project.json`

Both projects show the same hierarchy problem. Full IDs are retained here so a
later investigation can distinguish the source, link, and parent fields.

| Lane | Bucket | ID | Saved parent |
| --- | --- | --- | --- |
| Normal | Capture | `3024ba42e02c4b8caac72eca6fc8eca3` | `d88eab3e757243cb8f878f505f7682a6` (Sat 10-24) |
| Normal | Capture Review | `9d5b3171d3b246369482eb79d1629cb6` | `null` |
| Normal | Passed Through | `194a324757b14312b249d14c1d983f2c` | `null` |
| Shift | Capture | `f64832209191489792040f465ae32256` | `3f0e431e24594895a278cf38f221ebbc` (Sat 10-24) |
| Shift | Capture Review | `0d2d331142f04581a10017e026d9b83c` | `null` |
| Shift | Passed Through | `0a5b80cdf5764844a37fa9b115c382fd` | `null` |

The on-disk settings retain legacy property names:

- `settings.fifoReviewBucketId` is `ReplayReviewBucketId` in the model.
- `settings.popReviewBucketId` is `PassThroughReviewBucketId` in the model.
- Slips are serialized in `notes`, while the current model calls them `Slips`.

Normal Capture links to its Capture Review through `fifoReviewBucketId` and to
Passed Through through `popReviewBucketId`. Normal Capture Review also links to
that same Passed Through bucket. Shift Capture links to its Capture Review;
Shift Capture Review links to the Shift project's root Passed Through bucket.
These are valid same-project links, but they do not establish a parent/child
relationship.

At the structural snapshot, Normal Capture Review held 24 slips (19 `replay`,
5 `auto-copy`), and Normal Passed Through held 2 `passed-through` slips. Shift
Capture Review held 13 slips (10 `replay`, 3 `auto-copy`), and Shift Passed
Through held 1 `passed-through` slip. Counts can change during testing. Mixed
sources are an observation, not a finding of data loss: review buckets were
also selected during interactive testing, so later work should distinguish
automatic archive routing from copies made while a review bucket is active.

The content-free structural snapshot is saved on Aeryn at
`/home/lukas/zetl-test-desk-20261024/review-bucket-structure.json` and in ignored
workspace evidence under `artifacts/analysis/key-helper-kh04/`. Slip bodies were
not included in that snapshot. The original profile remains unchanged.

## Implementation owners and likely cause

`Zetl.Core/ZetlStateStore.Replay.cs` owns both paths:

- `GetOrCreateReplayReviewBucket` derives a name such as `Capture Review` and
  stores its ID on the source bucket.
- `GetOrCreatePassThroughReviewBucket` deliberately uses one `Passed Through`
  name per project. Its comment explicitly describes this shared behavior.
- `GetOrCreateReviewBucket` first resolves an explicit link, then searches the
  entire project by name, then calls `CreateBucket` and appends the result to
  `project.Buckets`. It never sets `ParentBucketId`, and name reuse is not scoped
  to the source parent. It also preserves the location of an existing target.

This explains the root placement in the snapshot. A future change must address
both parenting and project-wide name reuse; setting a parent only when creating
a new bucket would leave reused and existing archives in the old structure.

`Zetl.Core/ZetlModel.cs` defines the persisted aliases above. Bucket hierarchy,
ordering, and normalization also involve `ZetlStateStore.Buckets.cs` and
`ZetlStateStore.Normalization.cs`. `ZetlShortcutCoordinator` supplies successful
Replay/pass-through consumption and undo, rather than choosing the hierarchy.

## Future acceptance and migration decisions

- Automatic review/pass-through destinations are children of their source
  bucket, including sources nested under different Journal days.
- Same-named source buckets under different parents do not share an archive
  merely because its display name matches. Normal and Shift projects remain
  independent, and links are stable across restart, rename, and move.
- Preserve slips, IDs, images, relative order, Replay consumption, pass-through
  eligibility, and undo when migrating existing generated archives.
- Decide how to handle old project-wide Passed Through buckets that already
  combine multiple origins; do not guess an origin when the saved data cannot
  establish one.
- Decide how explicit user-chosen review destinations should interact with the
  new default hierarchy before moving any custom bucket.
- Exercise Board, Kastn, Compose, and persisted JSON so the displayed nesting
  and archive links agree after creation, reuse, and migration.

No implementation or migration is scheduled by these notes.
