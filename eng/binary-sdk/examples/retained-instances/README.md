# Retained instance sets

## Static instances in the game skeleton

In the generated `GameRules : IRetainedSceneRules`, register one mesh, one material and one retained set per static group. The following helper creates a 32 by 32 grid. Call it from `SetupScene` after choosing the group's mesh and material IDs. Supply disjoint object ID ranges for groups that may appear together.

```csharp
private static void RegisterTrees(RenderSceneBuilder scene, string meshId, string materialId)
{
    const int side = 32;
    var worlds = new Matrix4x4[side * side];
    for (int z = 0; z < side; z++)
    for (int x = 0; x < side; x++)
        worlds[z * side + x] = Matrix4x4.CreateTranslation(2 * x - 31, 0, 2 * z - 31);

    scene.AddRetainedInstances(new RetainedInstanceSet("trees", meshId, materialId, worlds, 100));
}
```

Keep the tree declarations out of `UpdateScene` while they are static. If a group's membership or immutable payload changes, construct its new snapshot using the same group ID and call `ReplaceRetainedInstances`. For moving groups, register with `AddInstances` and send changed rows with `SetInstanceTransforms` in `UpdateScene`. See [retained scene authoring](../../docs/retained-scene.md) and [rendering performance](../../docs/render-performance.md#retained-instancing).

## Cluster LOD compatibility example

The downloadable cluster example uses `Describe`, the compatibility entry point.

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
