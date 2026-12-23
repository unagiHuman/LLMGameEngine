# Three.js differences

`Engine.Three` keeps the Three.js names, defaults and behavior. Where it cannot, it stops with a compile error (`CS0619`, `CS1061`), a Cook or build diagnostic or a `THREE_*` rejection that names the alternative. Those cases are listed in the [reference](threejs-reference.md) and returned by `find-api.ps1 -ThreeJs <name>`.

This page lists only the differences that do not stop the game: the scene runs and the image or behavior differs from a browser.

## Sampling passes and cascaded shadows

- `SSAARenderPass` and `TAARenderPass` shift the Vulkan viewport by fractions of a pixel. The projection matrix exposed to shaders stays fixed. Clip edges, projected shader coordinates and depth effects can differ from a camera view offset. Samples share shadow maps and scene uploads. Vulkan adds weighted samples into RGBA16F attachments using hardware blending.
- `TAARenderPass` uses the submitted camera and scene to fill gaps when presentation skips frames. Restart with `accumulateIndex = -1` on movement. An adjacent `RenderPass` for the same view can be toggled with `enabled`. When both are enabled, only the last scene pass draws. The composer samples the main window extent even with an explicit target. The Windows capture is opaque. With fractional `clearAlpha`, compare the drawing buffer's RGB before the browser converts it to a straight-alpha PNG.
- `CSM` fits and snaps light volumes in single precision. A boundary can move one texel. Shadow comparisons, material lighting and final color rounding can also change a few edge or surface values. The constructor accepts `lightColor`, `shadowNormalBias` and initial `fade` directly. Explicit zero values are preserved. Set per-light properties through `lights` after creation.
- `CSMHelper` builds wire volumes with line segments. Line rasterization and the appearance of coincident plane edges depend on the host. The unlit geometry shares the scene's shadow bindings.

## Time, window and input

- `setAnimationLoop` receives milliseconds derived from the host's 64 Hz tick, not the wall clock. Inside animation callbacks `Clock` reads the same time.
- Device pixels (J10): a product started without `--width`, `--height`, `--capture`, an input replay or `--stats` is per-monitor DPI aware. There `window.innerWidth`/`innerHeight` are the client in CSS pixels, `window.devicePixelRatio` is the display's scale (1.25 at 125 %), and `renderer.setPixelRatio` and `renderer.setSize` take any value: the output is `floor(size × pixelRatio)` (`getDrawingBufferSize`) from the next frame, scaled into the window, and `setViewport`/`setScissor` are CSS pixels. Call `renderer.setPixelRatio(window.devicePixelRatio)` for a sharp image; the default ratio 1 draws at the CSS size, like Three.js. The canvas always fills the window (Three.js starts at 300 × 150 until `setSize`). `Create()` sees the real window, and `resize` fires when the window's size or scale changes. A game created before J10 keeps its `ThreeSceneRules.cs` and the old behaviour.
- Captures, input replays, `--stats` and development sessions draw at the window's pixels with `window.devicePixelRatio` 1, so `setPixelRatio` takes only 1 and `setSize` only the window's size there. `Create()` runs with a 1280 × 720 window and an empty `location.search`; the real size arrives before the first `resize` event and the requested view before the first frame.
- Space and R also run host actions. Escape closes the window.
- Pointer and wheel listeners on `window` need the renderer to exist. They receive the events of its `domElement`.
- Fingers are pointer events, as in browsers: `pointerType` is `"touch"`, each finger has its own `pointerId`, and what it goes down on keeps receiving its events until it is lifted. There are no `touchstart`/`touchmove`/`touchend` and no mouse events after a tap; a tap gives `click`. `setPointerCapture` and `lostpointercapture` work on the canvas and on HTML elements. A game created before this keeps its `ThreeSceneRules.cs`, which passes only the mouse.
- `WebGLRenderer` accepts `alpha: false`, `depth: true`, `stencil: false`, `premultipliedAlpha: true`, `preserveDrawingBuffer: false` and any `powerPreference`. Other values stop.
- `PointerLockControls` does not hide or confine the cursor. Turning stops at the window edge.

## Draws in one frame

- A `ShaderMaterial` on a mesh has one set of uniform values per frame. Changing `uniforms[...].value` between two scene `render` calls draws both with the last value. A second material with its own uniforms gives a second value. Fullscreen passes (`FullScreenQuad`, or a screen plane or screen triangle drawn with an `OrthographicCamera`) draw each call with the values it held, as in WebGL.
- A draw that uses a per-render material (`mesh.material` changed between renders, or `scene.overrideMaterial`) casts no shadow.
- Lights are selected by the layers of the main screen camera, also in offscreen renders.
- `onBeforeRender` and `onAfterRender` also run for meshes that frustum culling later removes.
- The number of varyings follows the device's vertex output limit (`MATERIAL_GLSL_VARYING_CAPACITY`); the engine uses some locations itself. WebGPU guarantees only 16 locations, so keep a material that also runs there to 9 varyings.
- A scene drawn into a target with `depthBuffer: false` needs `depthTest: false` on every drawn material (`THREE_TARGET_DEPTHLESS`). A fullscreen pass has no such limit.
- A transparent mesh in an offscreen render is rejected (`TARGET_RENDER_VIEWS_FORWARD`) when another material of the scene reads the opaque color or depth snapshot.
- An offscreen render skips materials that sample the target it writes.
- A scene target read before its first write holds its clear color and far depth. A sampler switched to a target with no color yet reads one default pixel in that frame.

## GTAO and screen-space reflections

- `GTAOPass` uses a reproducible simplex noise field for the Poisson filter. The browser picks a new field at construction. The grain near contacts and silhouettes can move. `OUTPUT.Off` passes the incoming color through.
- `SSRPass` shares the scene color and depth with the main draw. Its ray hits can differ by a pixel near thin edges because depth precision and rasterization differ from the WebGL unsigned-short target. It reads the original scene even after another effect. With `selects = null` all surfaces reflect and the Metalness preview is black, even after an earlier selection.
- With `selects = []` the reflection layer is transparent. The engine skips tracing and filtering, while the ground mirror still appears in the scene. Changing the selection, blur, bouncing or output uses the same Cook. Only Default and SSR outputs with bouncing enabled update history, including when the selection is empty. Resuming uses the last stored result.
- Both passes draw a separate mesh normal view, excluding lines, points and sprites. SSR stores selection in the normal length and normalizes it for shading. `setSize` sizes that view and the sampling grid. The scene color, post images and bounce history stay at the window extent, so reduced sizes can differ in filtering and cost. Disabled passes pass the input through and keep their auxiliary views and post stages allocated.
- `ReflectorForSSRPass` uses the mirror plane and an oblique projection for clipping. Depth attenuation assumes a horizontal ground at world Y = 0. A tilted or offset plane, a nonzero clip bias or a view below the plane can differ from WebGL. The mirror has one shared beauty draw, so other passes using the scene color also see the ground when enabled.

## Geometry and queries

- A mesh without `normal` gets normals computed from its triangles.
- `ExtrudeGeometry` side walls are smooth and split where the outline turns more than 40°. Side UVs are (distance along the outline, z). Outline points closer than a quarter of the bevel merge.
- `BufferAttribute` and `InstancedBufferAttribute` keep the `float[]` you pass, as Three.js does: write to it and set `needsUpdate`. `Float32BufferAttribute` copies it.
- `addUpdateRange` is recorded, but `needsUpdate` always sends the whole attribute or interleaved buffer.
- `setDrawRange` sends the geometry again when the range changes, so do not animate it on large meshes. It is not available on `GLTFLoader` geometry.
- `InstancedInterleavedBuffer` takes `meshPerAttribute` 1 and attributes of 1 to 4 floats without normalization.
- `Box3.setFromObject` uses vertex bounds for both values of `precise`.
- Numbers written as `double` are stored as float32 in transforms, colors and uniforms.

## Materials, light and shadow

- Standard and Phong highlights use the engine's GGX and Phong normalization and can differ in size and peak.
- `aoMap` reads `uv1` when the mesh has it, otherwise `uv`.
- `transmission` is a sorted blend that keeps the dielectric highlight. There is no refraction pass.
- `PCFSoftShadowMap` uses the same Forward PCF as `PCFShadowMap`.
- On a multisampled color target, built-in `alphaTest` smooths the cutoff with screen derivatives. Built-in alpha-tested shadow casters use a 0.5 cutoff.
- A shadow-casting `ShaderMaterial` runs its fragment shader in the directional shadow pass, so `discard` cuts the shadow without `customDepthMaterial`. There `gl_FragCoord.xy` is the shadow-map pixel with a top-left origin, and derivatives use shadow-map pixels.
- The lit scene and its views share one fog.
- Reflections of `Reflector` and `Water` clip built-in materials at the plane, not `ShaderMaterial` objects.
- `ShaderMaterial.depthWrite` and `depthTest` can change until the end of `Create()`; a later change stops.
- Array uniforms take arrays or `List`s of numbers, `Vector2`, `Vector3`, `Color`, `Vector4` or `Matrix4`. The length is fixed when the scene is cooked.
- HDR environment filtering, background mips and the BRDF can differ from WebGL.
- Scene lights on `MeshStandardMaterial` and `MeshPhysicalMaterial` use the Three.js Lambert and GGX sum. Materials that `GLTFLoader` creates keep the engine's energy-conserving split, so their lit faces are up to about 8 % darker (linear).

## Color and blending

- When `UnrealBloomPass` is the last enabled pass, its output stays linear. Three.js converts the picture under the bloom to sRGB there. End with `OutputPass`.
- Transparent and additive draws blend in linear HDR before the output transform, while WebGL blends the encoded sRGB output. Partly transparent surfaces are slightly brighter (for example 102 instead of 96 for 50 % gray over dark gray).
- Clipped ACES and AgX colors, filtered edges and temporal mixing can differ from WebGL. `FXAAShader` uses the engine's directional filter.
- A material with additive, multiply or custom blending and `transparent: false` blends as in Three.js, but draws with the transparent objects, back to front.
- `Color` reads the CSS colors Three.js reads. A style it cannot read stops with `THREE_COLOR_STYLE` instead of a console warning.
- Fullscreen passes into byte targets compute in float and quantize on write. Fullscreen reads of a full-resolution float target interpolate in the shader.

## Textures and assets

- `Data3DTexture` and `DataArrayTexture` filters and wrapping are read in `Create()`. Later changes need a rebuild.
- Implicit `texture()` reads in a fullscreen pass of an authored image select mip 0.
- `TextureLoader.load` runs `onLoad` before it returns.
- Canvas 2D draws on the CPU with four coverage samples per pixel. Every font family draws with the bundled Lato Regular, so text widths differ from a browser.
- `PointsMaterial.size` has no device maximum.
- glTF cubic spline keys play linearly (one `diagnostics` entry). glTF cameras and node extensions are not imported.
- GLSL uses float32 intrinsics. Reductions, interpolation and matrix products can round differently from a browser.
- `renderer.capabilities` reports the Vulkan limits of the Cook adapter.
