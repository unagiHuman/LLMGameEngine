# Generic WebGPU HDR Cube sampling

Common Color and Compute programs can own an immutable `TextureCubeAsset` with `b.Cube(id, asset)` and bind it through `RenderAuthoringSample.Cube(handle)`. The logical Shader IR remains `TextureCube` / `SampleCube`, Float4 / LinearColor, Linear / Clamp. At most four owned assets are declared per Plan. This is a general asset route for reflections, sky and numeric Compute inputs.

Plans with Cube assets use schema7; older Plans preserve their canonical schema and JSON. `cubes` records contain `id`, derived `resource` (`user-cube-<id>`) and `payloadBase64`. Matching execution metadata contains `id`, `resource`, `contentSha256`, `size`, `mipCount` and `logicalBytes`, and participates in the metadata hash after LightingBindings. Existing optional GBuffer, Layer and LightingBindings remain optional in schema7.

The payload is the existing CUB1 contract: 16 bytes of magic and little-endian size, mip count and logical byte count, followed by mip-major, face-major RGBA32F. Faces are +X, -X, +Y, -Y, +Z, -Z. Size is 1–64, including non-power-of-two sizes. Partial authored mip chains are preserved; each extent is `max(1,size>>mip)`. RGB must be finite and nonnegative; alpha must equal one. Raw float bits, including negative zero, and all authored HDR values are preserved. SHA256 covers the complete payload including its header. Decode, bounds, texels, hash, descriptor and resource ownership are validated before GPU allocation.

## Core physical ABI

Cube-bearing programs use `webgpu-resource-layout-v3`, one `rgba32float` Texture with six layers and all authored mips, reflected as `texture_2d_array<f32>`. The binding layout uses `unfilterable-float` and a `2d-array` view. There is no sampler or optional `float32-filterable` requirement. Linear filtering is explicit `Texture2DArray.Load` / WGSL `textureLoad`; no half conversion, sRGB conversion, nearest fallback or mip regeneration occurs.

Aliases of the same logical Cube share one physical binding while retaining their separate 16-float metadata slots: `(size,size,mipCount,1,0,4,...)`. Storage buffer deduplication and overflow packing operate independently in v3; Cube textures never enter the read-only storage arena. The same eight Storage binding ceiling applies. The adapter's texture extent, layer count and sampled texture limits are checked before allocation, and each Cube's logical byte size is counted once in the fixed 256 MiB candidate-owner budget.

Lowering changes only the generated backend wrapper suffix. The authored Shader source prefix, source mapping and Windows Vulkan sampling route are preserved. Reflection rejects native `texture_cube` and sampler bindings in this physical ABI. Shader keys include the physical layout, but omit asset contents: changing Cube values with the same IDs/layout changes Plan and metadata identities while allowing Shader products to be reused.

## Sampling and lifetime

Major-axis projection uses the existing CPU convention: ties choose X, then Y, then Z. Sampling uses half-texel bilinear taps in each selected mip and trilinear interpolation between adjacent authored mips. Out-of-face taps reproject the tap direction onto one adjacent face, including corners, with the CPU `Cube.Project` / `TextureCubeAsset.Sample` convention. This single-face corner rule is the v3 contract. Native Windows Cube filtering may average three incident faces at a corner; all-coordinate native pixel equality is not claimed (see [existing Cube quality contract](static-probe-reflection-quality-v1.md)).

The generated Shader retains the shared strict input guards: finite direction, finite squared length at least 1e-12, finite LOD within `[0,mipCount-1]`, and finite sampled result. Invalid evaluation sets the existing invalid flag; it is rejected at the successful-frame guard boundary. This is stricter than the CPU asset helper, which clamps LOD.

Owner Cube textures are separate from numeric front/back resources, History, finite-buffer validation and arenas. Retained `WhenInputsChange` Compute accepts immutable Cubes as leaves and signs their resource IDs and content hashes separately from producer generations. Decisions commit only with the successful frame. Value replacement prepares a new owner through the existing Plan transaction; failure reclaims its textures and retains the accepted owner's Cube, Color, History and reuse state. Successful replacement and disposal reclaim the old textures. There is no dynamic Cube mutation setter.

## Validation scope and following work

Linux validation covers common C# save/restore, actual Slang/WGSL Cook and reflection, cache reuse, normal publisher/Target diagnostics, and the actual JavaScript executor with a fake device. Payload upload order, owned bytes, ABI, rejection before allocation and failure/retry/disposal are checked. CPU reference cases describe the sampling convention; fake-device checks do not execute GPU filtering arithmetic.

Physical GPU radiance, seams, numerical accuracy, driver memory and performance remain unverified. GBuffer lighting Cube resources, scene reflection-probe producers, true Shadow/caster packets and the generic C# NativeAOT WASM host/SDK are subsequent work. Existing Windows/Vulkan paths are not accepted by the new Linux checks.
