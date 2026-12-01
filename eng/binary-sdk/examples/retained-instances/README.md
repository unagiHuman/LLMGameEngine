# Retained instance sets

The scene keeps one immutable set per cluster and LOD. The camera selects which set to declare, and a directional shadow and a planar reflection draw the same selected sets. Use views `1` and `2` to exercise the two LOD distances.

```powershell
$example = Join-Path $sdk 'examples/retained-instances'
& "$sdk/new-game.ps1" -Template game-skeleton -Name RetainedClusters -OutputDirectory $game
Copy-Item -LiteralPath "$example/GameRules.cs","$example/skeleton-render-profile.txt" -Destination $game
& "$sdk/build-game.ps1" -Project $game
& "$sdk/release-game.ps1" -Project $game -OutputDirectory "$game-release"
```

`RetainedInstanceSet` snapshots matrices, optional linear RGB tints and optional named streams. Supply disjoint object ID ranges for sets that may appear together. Keep the same object in successive `Describe` calls. To change the payload, build a new set and declare it under the same ID. Omit an inactive set from `Declare`, or call `RemoveRetainedInstances` for a registration outside `Declare`.

You can supply a conservative world-space bounds box. If the current mesh cannot prove containment, the registration is rejected. With omitted bounds, the builder computes the box where supported. Each view tests this box and uses per-instance visibility at an ambiguous boundary or for shader displacement. Additional views currently use the existing transform-only rule for instance streams.

Use `find-api.ps1 -Query InstancedMesh` or `find-api.ps1 -Type RetainedInstanceSet`. `ForwardRenderer.InspectCpuPreparation()` reports packed rows, comparison bytes, view-row copies and upload reuse. Large unchanged batched scenes increment `RetainedInstanceCandidateRows`.
