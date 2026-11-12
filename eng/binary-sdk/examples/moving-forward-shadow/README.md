# Moving light and shadow in direct Forward

This example moves the light used by the direct Forward renderer while keeping the view and geometry fixed. It captures a box and receiver before and after the change. `ForwardCamera.Create` computes the light direction **and** shadow projection together; `RenderSceneFrame.WithCamera` makes a new frame and the existing renderer captures it. The output is a pair of 256×256 PPM images, not a quality or performance certification.

Generate a new `scene-window` game with the SDK `new-game.ps1`, replace its `Program.cs` with this file, and build with `build-game.ps1 -Project <game>`. Run the produced DLL with two arguments: the SDK `shaders` directory and a new output directory. This capture opens the GPU. Inspect both images; the program also checks the two pixel arrays differ and that renderer resources are released.

The separately declared `RenderDirectionalShadow` API is not the direct Forward shadow in the captured example. The code constructs two named declarations solely to demonstrate that changing a light direction changes their layout. `WithProjection` / `WithDirectionalShadowValues` cannot change the direction in place; the separate explicit Sun transaction supports a limited Forward configuration, while other configurations need a complete validated candidate. This example itself does not exercise a per-frame named-shadow update or cover other backends.

Discover `ForwardCamera`, `RenderSceneFrame`, `RenderDirectionalShadow` and `ForwardRenderer` using `find-api.ps1 -Type`. For rejected candidates search `-Code RENDER_SHADOW_PROJECTION_DIRECTION`, `-Code RENDER_SHADOW_VALUES_LAYOUT` or `-Code CAMERA_LIGHT_INVALID`. Do not increase any limit or discard the accepted renderer to bypass a diagnostic.

For an authored, material-owned named Shadow that moves every frame in the supported Forward configuration, see [moving named Sun](../moving-named-sun/README.md). It uses the explicit Sun transaction and reports dependencies the author must review; deferred and cloud configurations remain unsupported by that transaction.
