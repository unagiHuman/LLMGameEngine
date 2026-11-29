# Skeleton basic rendering features

This Windows Vulkan example uses Three.js basic rendering features in the standard game skeleton with the same names an LLM would write in Three.js.

Generate a game using the SDK that contains this example. Set `$game` to a short new directory and `$sdk` to the published SDK directory.

```powershell
$example = Join-Path $sdk 'examples/skeleton-basic-gaps'
& "$sdk/new-game.ps1" -Template game-skeleton -Name BasicGaps -OutputDirectory $game
Copy-Item -LiteralPath "$example/GameRules.cs","$example/skeleton-render-profile.txt" -Destination $game
& "$sdk/dev-game.ps1" start -Project $game -SessionDirectory "$game-dev" -FixedTick 0
& "$sdk/dev-game.ps1" update -Project $game -SessionDirectory "$game-dev" -Views 'near,far,portal,shelf' -Capture "$game-views"
& "$sdk/dev-game.ps1" stop -Project $game -SessionDirectory "$game-dev"
```

## Clipping planes

| Three.js | This engine |
| --- | --- |
| `material.clippingPlanes = [new THREE.Plane(normal, constant)]` | `ForwardMaterial.ClippingPlanes = [new Plane(normal, constant)]` |
| `material.clipIntersection` | `ForwardMaterial.ClipIntersection` |
| `material.clipShadows` | `ForwardMaterial.ClipShadows` |
| `renderer.clippingPlanes` | `draw.Builder.SetClippingPlanes(planes, clipShadows)` |
| `renderer.localClippingEnabled = true` | Not needed |

`GameRules.DescribeClipping` cuts a sphere with a plane that moves up and down, and removes one octant of a box with `ClipIntersection`. A point is kept where `Vector3.Dot(plane.Normal, p) + plane.D >= 0`, the same rule as `THREE.Plane`. Both materials use `ForwardSide.Double` so the inside of the cut shows, as with `side: THREE.DoubleSide`.

`RenderSceneBuilder` cuts the triangles on the CPU when it builds the frame. The cut is therefore the same in every Forward pipeline, view and shadow. Each clipped instance owns a cut copy of its mesh; the copy is made again when the mesh, its transform or the planes change.

- A shadow-casting instance needs `ClipShadows = true` (or `clipShadows: true` for scene planes), because the shadow is cut with the mesh. Otherwise the frame is rejected with `MATERIAL_CLIPPING_SHADOW` or `SCENE_CLIPPING_SHADOW`. Three.js does not cut shadow maps with `renderer.clippingPlanes`; here the scene planes cut shadows too.
- Meshes moved on the GPU cannot be cut: GPU skinning and morph targets (`MATERIAL_CLIPPING_DEFORMATION`) and GLSL vertex programs (`MATERIAL_CLIPPING_VERTEX_PROGRAM`). In a GLSL material, discard in the fragment instead: `if (dot(vWorldPosition, plane.xyz) + plane.w < 0.0) discard;`. The cutout shadow uses the same test.
- Particles, lines, text and UI are not cut by scene planes.

Use `find-api.ps1 -ThreeJs clippingPlanes`, `-ThreeJs clipIntersection` and `-ThreeJs renderer.clippingPlanes` for the mappings, and `-Code MATERIAL_CLIPPING_SHADOW` for the rejections.

## Stencil portal

The renderer needs a stencil buffer. The example's `skeleton-render-profile.txt` contains `hdr-forward stencil`: the HDR Forward renderer with an 8-bit stencil, cleared to 0 each frame. This is the counterpart of Three.js `new WebGLRenderer({ stencil: true })`. The dev session applies a changed profile when it restarts the game.

| Three.js | This engine |
| --- | --- |
| `new WebGLRenderer({ stencil: true })` | `hdr-forward stencil` in `skeleton-render-profile.txt` (or `RenderPipelineSettings.Stencil`) |
| `material.stencilWrite = true` | `RasterState = new() { StencilWrite = true, ... }` |
| `stencilFunc = THREE.EqualStencilFunc` | `StencilFunc = ForwardStencilFunc.Equal` |
| `stencilRef`, `stencilFuncMask`, `stencilWriteMask` | `StencilRef`, `StencilFuncMask`, `StencilWriteMask` |
| `stencilFail`, `stencilZFail`, `stencilZPass = THREE.ReplaceStencilOp` | `StencilFail`, `StencilZFail`, `StencilZPass = ForwardStencilOp.Replace` |
| `material.colorWrite = false` | `ColorWrite = false` |
| `mesh.renderOrder` | `renderOrder:` of `draw.Mesh` |

`GameRules.DescribePortal` draws an invisible window first (`renderOrder: -1`, `ColorWrite = false`, `DepthWrite = false`). It writes stencil 1 where it covers the screen. The gem and the dark backdrop behind it test `StencilFunc = Equal` with `StencilRef = 1`, so they appear only inside the window frame. As in Three.js, the stencil test and operations run only when `StencilWrite` is true; setting other stencil values without it is rejected with `MATERIAL_STENCIL_STATE`.

The stencil buffer belongs to the main Forward view. A stencil material is rejected with additional render views (`MATERIAL_STENCIL_VIEW_UNSUPPORTED`), with MSAA (`FORWARD_STENCIL_MSAA_UNSUPPORTED`) and in Deferred. When some material reads the scene (opaque depth or color), transparent materials draw with read-only depth and stencil, so a transparent material that writes the stencil is rejected (`MATERIAL_STENCIL_TRANSPARENT_WRITE`); write the stencil with an opaque material instead. Use `find-api.ps1 -ThreeJs stencilWrite`.

## Shadow-only material

| Three.js | This engine |
| --- | --- |
| `new THREE.ShadowMaterial({ color, opacity })` | `ForwardMaterial.Shadow(id, colorLinear, opacity)` |

`GameRules.DescribeShadowCatcher` places an invisible shelf in the air and a sphere above it. Only the sphere's shadow shows on the shelf, so the shadow floats over the ground. As in Three.js, the surface draws its color with alpha = opacity × (1 − shadow), where shadow is the product of the visibility of every shadowed light; without a shadowed light it is fully transparent. It is a transparent material (`Blend = AlphaBlend` on the standard PBR surface), so it needs the HDR Forward renderer: in a skeleton, `hdr-forward` in `skeleton-render-profile.txt`, author shaders or MSAA select it. Draw it with `castShadow: false`. It uses only the base color, the base color map's alpha and the opacity (`MATERIAL_SHADOW_ONLY_MAPS`). WebGPU rejects it with `TARGET_WEBGPU_SHADOW_MATERIAL_UNSUPPORTED`. The `shelf` view shows it near. Use `find-api.ps1 -ThreeJs ShadowMaterial`.

## Decals

| Three.js | This engine |
| --- | --- |
| `new DecalGeometry(mesh, position, orientation, size)` | `ForwardGeometry.Decal(id, mesh, meshWorld, position, orientation, size)` |
| `material.polygonOffset = true; polygonOffsetFactor = -4` | `RasterState = new() { PolygonOffset = new(-1, -4) }` |
| `material.alphaTest` | `ForwardMaterial.AlphaCutoff` |

`GameRules.DescribeDecals` projects a ring onto the ground and around the left edge of the box. As in Three.js, the target triangles inside the box are cut at the box faces, and the box's local X/Y face gives the UV: `(0.5 + x / size.X, 0.5 + y / size.Y)`. The box looks along its local -Z. The result is in world space, so it is drawn with `Matrix4x4.Identity`. On a face parallel to the projection the image stretches, as it does in Three.js. `Decal` returns null when the box misses the mesh.

The default skeleton renders in LDR, where alpha-blended standard materials are rejected (`MATERIAL_ALPHA_FORMAT_UNSUPPORTED`). The example therefore cuts the ring out with `AlphaCutoff` on the standard PBR surface (`PbrMaps = new()`). Use `find-api.ps1 -ThreeJs DecalGeometry`.
