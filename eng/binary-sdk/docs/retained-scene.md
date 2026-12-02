# Retained scene authoring

The Windows game skeleton calls `IRetainedSceneRules.SetupScene(SceneDraw)` when it creates a scene owner for the current rules, assets, capture view and size. Register shared resources and instances in that method. `UpdateScene(SceneDraw)` runs before each frame. Use it to edit changed registrations, set the camera, and supply the current shader values. The shell freezes the builder with `BuildRetainedFrame`. It keeps immutable draw data across frames and updates the frame binding independently.

```csharp
using System.Numerics;
using Engine.Rendering;

// Members of GameRules : IRetainedSceneRules
private RenderInstanceHandle actor = null!;

public void SetupScene(SceneDraw draw)
{
    draw.Plane("floor", 12, 12);
    var scene = draw.Builder;
    var mesh = scene.CreateGeometry(ForwardGeometry.Quad("actor-mesh"));
    var material = scene.CreateOpaqueMaterial("actor-material", Vector4.One);
    actor = scene.CreateInstance("actor", mesh, material, Matrix4x4.Identity, 500, castShadow: false);
}

public void UpdateScene(SceneDraw draw)
{
    // This value would usually come from StateData or presentation animation.
    draw.Builder.SetTransform(actor, Matrix4x4.CreateTranslation(0, 1, 0));
}
```

Keep handles on the rules instance and reacquire them in SetupScene. Use `Remove` to detach a registration. Register fixed groups once with `AddRetainedInstances` and change their snapshots with `ReplaceRetainedInstances`. Register moving groups with `AddInstances` and pass a zero-based row range to `SetInstanceTransforms`. For a compound change, use `TryEdit(builder.Revision, candidate => …)`; its result contains the original contract code and revision. For local lights built with SceneDraw, call `ClearLighting` before authoring a replacement set.

## Dependencies

| Accepted edit | Dependent checks and renderer data |
| --- | --- |
| Instance transform or range | Owned row, transform and derived coordinates. Main, additional and shadow view selection and packing can depend on the row. Previously built frames retain their rows. |
| Existing mesh replacement | Mesh validation and bounds, instances that reference the mesh, retained set bounds, native mesh storage and the views and shadow maps that draw it. |
| Material values, textures or program | Material format, binding and budget. Blend, raster or deformation changes can affect render requests, visibility, transparent order and shadow draw packing. Named and library programs use the existing Cook and candidate checks. |
| Add, remove or replace a retained group | IDs, references, indices, budgets and order. Topology changes rebuild the affected layout before rendering. Render caches retire dropped resources under their existing fence ownership. |
| Camera, light, shadow or view settings | Camera/light values, view membership, finite derived coordinates and shadow selection. Validate dependent projections when they change. Clipping or deformation uses the complete validation path when a local proof is unavailable. |
| Target Profile, budget or Live candidate | Revalidate against the candidate profile and currently owned resources. The candidate may coexist with the accepted renderer until it passes the existing Live checks. The installation generation gates renderer preparation reuse. |
| Rigid transform or mesh correspondence with Forward TAA | On a consecutive owned frame, only affected rows update motion, including rows that stopped moving. Geometry or program changes can invalidate correspondence. The completed GPU frame advances the previous-pose receipt. |
| Material or post uniform with Forward TAA | Value edits follow `ForwardTaaAppearancePolicy`. The skeleton preserves TAA color, depth and motion for value edits. Producer identity changes and incompatible instance assignments reset the affected history. Authored histories use their own reset policies. |
| Camera or view layout with Forward TAA | Ordinary camera motion updates the reprojection matrices. The main selection uses the unjittered projection and keeps a margin for jitter. A camera cut, projection-mode change, main-layer change or target layout change resets TAA history. |

The standard frame uses ID order. When the composition requires author-ordered premultiplied blending, preserve registration order. A scene layout change that needs a different transparent order must explicitly rebuild that order. Keep presentation values that must survive save or reload in StateData. A method reload recreates the registrations before showing the candidate frame. Rollback recreates them from the accepted rules and checkpoint. Live asset candidates are built with a separate scene owner.

GPU1 can reuse the previous selection from a consecutive frame revision. A changed range updates the selected rows when their visibility membership is unchanged. Main and reflection views use their own visibility rules, and recompute selection when a changed projection or row makes the previous result uncertain. If a renderer skips an intervening revision, the usual comparisons establish reuse. Device budgets still account for simultaneous native allocations during candidate preparation.

## Compatibility

Existing rules can implement `Describe(SceneDraw)` and keep using the declaration host. It treats omitted declarations as removals and uses its existing ownership and validation contracts. To migrate, put shared resource and instance registration in SetupScene, keep handles as fields, and move camera, transforms and uniform updates into UpdateScene. Build and compare the same views before retiring Describe. The [static mesh example](../examples/skeleton-retained-mesh/README.md) shows how to share mesh snapshots in the compatibility API.
