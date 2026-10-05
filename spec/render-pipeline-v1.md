# Windows Render Pipeline v1 — implementation scope

2026-10-03: user authorized implementation in order: (1) variable resolution / intermediate resources / pass connection, (2) HDR / Bloom / color adjustment / FXAA, (3) one actually trained Neural effect. Existing plan originals remain proposals; this document fixes the small additional scope before measurements.

- Extend the existing Forward Vulkan renderer with an opt-in pipeline capture API. Legacy constructors, full diagnostic planes and Console wire remain unchanged. New capture reports internal and output extent separately; it does not pretend differently sized Depth/ObjectId planes match final pixels.
- Bound render/output extents to 16..512. HDR lighting is RGBA32 float before tone mapping. Single graphics+compute queue, synchronous completed fence, no aliasing or asynchronous compute. Every pass declares distinct outputs, access and resource lifetime in the existing RenderGraph.
- Initial effects: optional bounded 5x5 bright-pass Bloom, exposure / saturation / contrast, Reinhard tone mapping and sRGB output, optional basic directional FXAA, conventional bilinear scaling. UI rectangles are composed after image effects/upscaling. Existing opaque/one-texel material limits remain.
- Neural uses licensed, externally trained weights, fixed supported convolution/clamp/pixel-shuffle operators, a bounded model package and CPU reference. Exact model/license/input contract will be recorded before use. GPU input and intermediate tensors remain on the same device. Neural is opt-in and conventional scaling remains available; model output never affects Simulation.
- New CLI demonstrates/captures the engine API and exposes settings, graph, per-pass timestamps and model identity. It is not a general Scene editor or all-URP implementation.

## Main-path verification fixed before implementation

1. CPU contracts reject invalid extents, nonfinite/unbounded settings, unsupported graph access, malformed models/hash/operator/shape. CPU reference uses independently observable effect invariants.
2. Windows x64 CoreCLR and NativeAOT actual GPU: non-square sizes and distinct output size, pass enable/disable changes, HDR values >1, CPU/GPU effect and Neural comparison (float absolute tolerance 0.003, final channel tolerance 2), conventional fallback, binding/Simulation state unchanged, repeated capture, fence/barrier ordering and Dispose live0.
3. Sample old Forward GPU path and short Console state/Reload checks after the shared backend changes. No all-history acceptance, fresh clone or hosted CI requirement for this development step.
4. GPU timing, workspace and quality comparison are reported with conditions. No stable60/physical Present/other Target/quality advantage is inferred from a successful dispatch. Neural can remain opt-in when slower or worse; failed runs are retained.

Scope is Windows first. Metal, Mobile, XR, temporal history, motion vectors, general ONNX, arbitrary effect plugins and a Universal Render Pipeline clone are outside this addition.

Long-term design added on 2026-10-03: [LLM-first C# / TSL-style rendering environment](llm-rendering-development-architecture.md) and [UE capability roadmap](ue-rendering-capability-roadmap.md). These describe future architecture and the broader user goal; this v1 implementation and acceptance scope stays distinct.

## Selected Neural contract

Before GPU integration, selected Saafke/FSRCNN_Tensorflow `FSRCNN-small_x2.pb` at commit `6a4812c4ef1c4f5947d79beafa32a05a6eb4a94d`, Apache-2.0. Original SHA256 `429e4793d049c1ae16ddbbc322fd11c3c08831c0c20137390b4d098976a2b0d9`; converted FP32 weight SHA256 `1da689a636a969ad095c6c467a0b45f3a629f938e2b95c908e0de3e59aec50e8`. Preserve original/license/source and modified-package notice. Do not infer a license for an older checkpoint from a subsequently changed repository license.

Input is SDR RGB after tone mapping, float4 AoS; learned inference uses Y=.299R+.587G+.114B. Five fixed HWIO SAME/zero-pad Conv layers with four learned PReLU stages, DepthToSpace2 and final scalar bias. Neural input16..256, output exactly2x. Bilinear color-difference reconstruction is the engine adapter and differs from upstream bicubic chroma. CPU/GPU tolerances above remain fixed. Test images are generated independent engine/oracle fixtures; no natural-image dataset superiority is claimed.

Implementation/results/commands: [progress](../plans/render-pipeline-progress.md). New pipeline captures are separate from existing Console full snapshots; connecting the new final Color to Console requires consistent preview/full output and explicitly matched diagnostic planes.
