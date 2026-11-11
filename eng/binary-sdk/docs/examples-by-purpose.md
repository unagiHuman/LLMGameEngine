# Examples and components by purpose

The SDK examples are starting points for the public API. They do not certify natural appearance, temporal quality, performance, or every target. Follow each linked example for its inputs, build and run steps; indexed diagnostic codes can be looked up with `find-api.ps1 -Code`.

| Purpose | Example and principal types | Scope and quality |
| --- | --- | --- |
| Water, waves, foam, atmosphere, clouds | [coastal-water](../examples/coastal-water/README.md): `CoastalWaterPreset`, `OceanFftAuthoring`, `WaterFoamAuthoring`, `AtmosphereSkyAuthoring`, `VolumetricCloudAuthoring` | Composes public parts; the water and sky appearance and motion are still being adjusted. The supplied sample targets WindowsDeferred; WebGPU is not established. |
| Larger declared scenes | [device-budget](../examples/device-budget/README.md): `RenderBudgetPolicy`, `RenderBudgetSupport` | Resource and ownership example, not an image-quality or frame-rate claim. |
| GPU2 and present modes | [gpu2-local-window](gpu2-local-window.md), [loop](../examples/gpu2-local-window/FrameLoop.cs): `RenderThreadWindowPresenter`, `RenderWindowPresentationOptions`, `RenderPresentMode` | Explicit FIFO, Mailbox or Immediate; unsupported modes are rejected. GPU1 is the game-skeleton default. Performance and input latency depend on workload and device. |
| Offscreen image | [offscreen-capture](../examples/offscreen-capture/README.md): `ForwardRenderer`, `ForwardFrameCapture` | Reads the same state without a window; not a visual-quality certification. |
| Physics preflight | [physics-preview](../examples/physics-preview/README.md): `PhysicsPreview`, `RigidDynamicsWorld` | Steps a saved clone; not a proof of future behavior. No image-quality claim. |
| Shader expressions | [shader-expression](../examples/shader-expression/README.md): `ShaderExpressionCompiler` | Typed graph expressions and explicit bindings; target restrictions remain. No image-quality claim. |
| Text overlay | [small-text](../examples/small-text/README.md): `WindowsTextRasterizer`, `TextCookOptions`, `UiDocument` | Measures and cooks text for actual output dimensions; fonts and visual quality depend on the environment. |
| State and checkpoint | [state-checkpoint](../examples/state-checkpoint/README.md): `GameFormat`, `UiDocument` | One state for Step, display, inspection and save/load; example appearance is illustrative. |
| Tone mapping and exposure | [tonemap](../examples/tonemap/README.md): `ToneMapOperator`, `RenderAuthoringComposer` | Reinhard or explicit ACES approximation and profile-owned exposure; appearance requires review. |

## Choose an API before building your own

| Need | Available support and limits |
| --- | --- |
| Directional shadows with a moving light | Directional shadows exist through `RenderDirectionalShadow` and `RenderAuthoringComposer`, but there is no turnkey continuous light-direction update: direction belongs to the shadow layout. A direction change requires a new validated candidate and consistent lighting, projection and sampling; do not assume an atomic per-frame update. |
| Tone mapping and exposure | `ToneMapOperator` and `RenderAuthoringComposer` provide explicit profile choices and exposure. The direct ACES input must already be exposed; see the tonemap example. |
| Text drawn over the scene | `WindowsTextRasterizer` and `UiDocument` provide text textures and image overlay; sizing, font availability and readability remain the author's responsibility. |
| Expressions in a shader | `ShaderExpressionCompiler` parses supported typed expressions into an explicit graph; discard failed candidates and retain the accepted renderer. |
| Water surface | `CoastalWaterPreset` composes public water/FFT/foam parts. The sample is a construction example, not an accepted beach or a complete water solution. |
| Antialiasing | `RenderPipelineSettings.Fxaa` is opt-in for the explicit pipeline; direct Forward uses `ForwardShaderPaths.DefaultFxaaCompute`. See [visual authoring](visual-building-blocks.md). TAA is not a supported profile selection. |
| Sky and clouds | `AtmosphereSkyAuthoring` and `VolumetricCloudAuthoring` expose separate composition parts; supply their resources and review the result. |

For exact public signatures, use `find-api.ps1 -Type` with a type name above; use `-Code` with a complete indexed diagnostic. Search matches type/member names and known diagnostic codes, not arbitrary prose or every possible code; if a code is not indexed, search the related type or linked guide. For the development host and `-ShaderIteration`, read [fast edit and delivery](fast-edit-and-delivery.md); for FIFO/Mailbox/Immediate and `--gpu2`, read [GPU2 local window](gpu2-local-window.md).
