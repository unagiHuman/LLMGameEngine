# Three.js differences

Create a Windows Forward game with `new-game.ps1 -Template game-three -Name MyGame`. Write your scene in `AuthorShaders/ThreeScene.cs` and keep the `THREE.IScene` wrapper and its static `Create()` method. Use `using THREE = Engine.Three.THREE;`. The generated host supplies the usual `dev-game`, Inspect and capture commands.

| Area | Difference |
| --- | --- |
| Window and time | The host owns the window and reports physical pixels. Pixel ratio is 1. The resize callback runs with the new extent before the animation callback. The optional `antialias` flag selects FXAA. `setAnimationLoop` receives presentation milliseconds derived from the host's 64 Hz tick. `Clock` methods return seconds. |
| Scene and geometry | `Scene.background` accepts a `Color`. Use `Object3D`, `Group`, `PerspectiveCamera`, `Mesh` and `InstancedMesh`. Geometry accepts indexed or nonindexed triangles with position, normal, uv and up to four named float instance attributes. Missing mesh normals are computed from the triangles. Instanced materials are opaque. Set `needsUpdate` on edited arrays. |
| Material GLSL | `ShaderMaterial` is unlit. Supply uniforms via `uniforms["name"].value`. Supported values include numbers, bool, vectors, colors, `Matrix4` and owned samplers. Supported clip expressions use `projectionMatrix * modelViewMatrix * vec4(local, 1.0)` (optionally with `instanceMatrix`) or `projectionMatrix * viewMatrix * world` with affine world positions. Additional cameras supply their own built-ins and use rigid transforms with the standard symmetric `PerspectiveCamera` projection. |
| Draw order | The first frame fixes the render schedule. A target's first draw initializes color and depth. Use `autoClear = false` for consecutive scene draws with the same camera and an empty overlay background. Author uniforms are shared for the frame. The renderer supports up to 32 distinct scene visibility selections per frame. Returning later to a previous target and retaining attachments across frames are unsupported. |
| Color and depth targets | For scene targets use clamp sampling and no mipmaps. The main scene target and subsequent color passes match the window. `DepthTexture` reads host-managed device depth with nearest clamp. An offscreen view excludes the materials that sample its own output. Fullscreen passes into byte targets quantize the stored values in float-backed compute buffers. |
| Fullscreen and color | Use `FullScreenQuad` with the supplied fullscreen vertices or the usual `vUv = uv; gl_Position = vec4(position.xy, 0.0, 1.0);` vertex shader. Scene and intermediate color are linear. Without a final quad the renderer writes sRGB with no tone mapping, like the `WebGLRenderer` defaults (`NoToneMapping`, `SRGBColorSpace`). A final quad writes display sRGB and may use `#include <colorspace_fragment>` to encode linear output. `#include <packing>` supplies `perspectiveDepthToViewZ`. |
| Scope | Custom projection matrices in multiple cameras, arbitrary clip-space shaders, Web output, DOM, `EffectComposer`, cube cameras, Three.js lights and physical materials are outside this entry. Use the lower-level API for those techniques where available. |

| Diagnostic | Where to look |
| --- | --- |
| `THREE_TARGET_LOAD`, `THREE_TARGET_LOAD_PIPELINE` | Check consecutiveness, camera, first clear and inline Forward depth. |
| `THREE_VIEW_CAMERA_PROJECTION`, `THREE_VIEW_CAMERA_TRANSFORM` | Update the projection with `PerspectiveCamera.updateProjectionMatrix()` and remove scale or shear from the camera hierarchy. |
| `THREE_RENDER_ORDER_CHANGED`, `THREE_TARGET_LAYOUT_CHANGED`, `THREE_MAIN_TARGET_SIZE` | Keep the Cook schedule and target layout fixed. Resize the scene and color targets to the current window extent. |
| `THREE_TARGET_FORMAT`, `THREE_WINDOW_SIZE` | Use `RGBAFormat` with `UnsignedByteType`, `FloatType`, or `HalfFloatType` and the dimensions supplied by the host. |
| `THREE_SHADER_GLSL`, `THREE_SHADER_UNIFORM_TYPE`, `THREE_SAMPLER_ORDER` | Open the indicated shader line, validate the GLSL declaration and bound C# value, or move the target producer earlier. |

Search with `find-api.ps1 -ThreeJs ShaderMaterial`, `-ThreeJs setRenderTarget` or `-ThreeJs InstancedMesh`. See the [mapping to lower-level API](threejs-map.md).
