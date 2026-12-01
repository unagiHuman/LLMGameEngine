# Choose meshes for the main camera, reflection and two shadow maps

Generate a `game-skeleton` with `new-game.ps1`, copy both files from this directory to the game root and run `build-game.ps1` followed by `run-game.ps1`. The main camera draws the body and top. The mirror samples a view containing smaller proxy blocks. Each cascade draws one dedicated caster.

Color masks come from `RenderViews.WithMainLayers` and `RenderView2D.Layers`. Entries target a specific object ID. An unlisted instance uses bit 1. An entry with mask 0 stays out of every color camera. Use `RenderViews.ForMainLayers` to select the main view when there are no additional cameras.

Each shadow map has its own mask. Set `castShadow` on the proxy and use `WithInstanceLayers` and `RenderShadowCascade.Layers` to select it. To reuse a far map, set `Update = Manual` and keep its projection stable, then advance its revision when the projection or casters need to change.

For vegetation, give a color-hidden caster its own named material program and use the same vertex deformation as the visible tree when its shadow should move with it. An alpha-only program can derive atlas UVs and assign just `materialOpacity` and a constant `materialBaseColor`. With `BuildAlphaToCoverageSurface`, the map uses a binary 0.5 cutoff. Use `textureLod(mask, uv, 0.0).a` to hold the existing LOD or `texture(mask, uv).a` with a mipmapped image to have the light map choose its footprint. Verify atlas padding and coverage at the chosen mip levels. The main camera can keep its existing material, LOD and coverage.

Set `ENGINE_GPU_PROFILE_DIRECTORY` and `ENGINE_GPU_PROFILE_SCENE=1` with `ENGINE_GPU_PROFILE_VIEWS=1` to time each map. Use `ENGINE_GPU_PROFILE_SHADOW_DRAWS=1` in a separate profiling run to break down the map by material and mesh. A reused map has no draw time for that frame.

Find this example with `find-api.ps1 -ThreeJs 'camera.layers'` or `find-api.ps1 -Query 'shadow proxy LOD'`. Use the Windows HDR Forward GPU1 profile. A zero main-camera mask produces `RENDER_VIEW_MAIN_LAYERS`. A layer entry for an object absent from the scene produces `RENDER_VIEW_INSTANCE`.
