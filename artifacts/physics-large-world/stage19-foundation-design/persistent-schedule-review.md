# Persistent schedule candidate

Prepared from `6b4b219`; production `BatchedConstraintSolver.Jobs.cs` SHA256 is `d12995db636c5babf54e56bbd7af715a27eb1581973da3413a804bd4e8210d41`.

This is a reviewed proposal only. No production source was changed and no build or test was run. `persistent-schedule-proposed.patch` passed `git apply --check` against that source. It changes only Jobs.cs and includes the internal diagnostic type and partial probe hooks there, so it adds no compiled source file. The separate diagnostics `.proposed.cs` artifact is a readable fragment already included by the patch; do not add it as a second source file.

## Finding

`ScheduleMatches` currently rejects a cached plan when any canonical contact key changes (Jobs.cs:124), before checking the ordered schedule descriptors. Every rejection clears the cached JobGraph and rebuilds the greedy coloring (Jobs.cs:131). Graph construction later creates its callbacks anew when Solve sees a null graph (Jobs.cs:217).

The graph does not capture contact geometry, contact keys, rows, impulses, or an individual numerical store. Each callback executes color ranges in `_scheduleOrder`, obtains the currently selected `_scheduledStore`, and dispatches `SolveContactGroup` / `SolveBallBlock` / `SolveHingeBlock` from the stored kind and index. Those methods read the newly prepared numerical rows. Contact feature changes therefore need not invalidate ownership or callback layout.

## Safe exact change

Keep every existing prerequisite: a valid plan, same body/group/contact counts, all body IDs and dynamic/static flags, and equality of every ordered `ScheduledConstraint` field other than Color (`Kind`, `Index`, dynamic `A`/`B`, `RowStart`, `RowCount`, `JointId`). Reuse when these hold, even if contact keys have changed. Continue to rebuild for every changed descriptor. Continue the existing endpoint proof on every Prepare.

The stable greedy coloring is determined only by ordered dynamic endpoint pairs. Equal descriptors imply equal pairs; both the retained coloring and a fresh rebuild therefore have identical colors, widths, starts, and canonical within-color order. Consequently graph callbacks and their canonical failure scan remain identical. The existing Solve check still rebuilds the graph when its iteration count changes, and the existing legacy single-range fusion switch still clears it when changed.

Key observations are copied forward after a successful reuse with changed keys. This makes the diagnostics compare against the immediately preceding Prepare instead of reporting the same change repeatedly until the next rebuild. The key array is derived state, not warm state; no warm lookup, geometry, numerical preparation, or Snapshot bytes change.

## Diagnostics and comparison

An internal `SetLegacyFeatureScheduleForProbe` applies to both world solver instances. Legacy mode rejects any changed key as before. `BatchedSchedulePreparationDiagnostics` records only the last Prepare: colored/reused/rebuilt, count of changed keys, feature-only change, and preservation of an existing graph at Prepare. The changed-key count is an exact full-key comparison only after all schedule signature prerequisites match; it remains zero when count/body/layout matching fails early and does not assert that those rejected preparations had unchanged keys. Feature-only requires every changed key to retain BodyA/BodyB/ChildA/ChildB, so changed pairs or children are not mislabeled as clip feature changes.

The world exposes the last accepted Prepare separately from the candidate's last attempted Prepare. These do not count all substeps, rejected speculative work, or total Tick executions. Graph-preserved-at-Prepare does not promise Solve will retain the graph after a later iteration-count change.

`LastStatistics.ScheduleReused` legitimately changes for successful Ticks. Baseline/candidate verification should compare full Save and all remaining statistics, then separately assert the expected ScheduleReused/diagnostic difference. Colors, widths, scheduled node count, ownership-proof count, numerical results, and worker failure selection should remain identical.

## Focused evidence to obtain after application

1. A real same-pair feature change with a stable complete schedule signature: legacy rebuild vs candidate reuse, identical colors/nodes/full numerical Save. Ensure the changed-key count is nonzero rather than relying on Tick count or fixture naming.
2. Real count/group/order/dynamic-endpoint changes: both rebuild. Include Surface and Point paths and at least one Joint grouping change already covered by current fixtures.
3. Worker count 1/2/4, one Load/Fork suffix and one existing canonical worker fault with drain/retry. The prior old-wide/narrow graph suites need not be rerun wholesale.
4. Paired baseline/candidate dense and rag short windows, recording last Prepare observations with their limited scope. If no nonzero feature-only event appears, that fixture cannot measure this candidate's intended route.

This change removes unnecessary graph/color reconstruction; it does not introduce persistent numerical contact rows, reduce four Narrowphase passes, alter substeps/iterations, amortize scheduler run setup, or solve the whole 64Hz deficit.
