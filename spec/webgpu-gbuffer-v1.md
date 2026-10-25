# 共通 WebGPU GBuffer v1

2026-10-11。`Engine.Rendering` の未 Cook Plan から、同じ Scene／View の完全な Surface GBuffer、作者照明、Normal／Roughness の読取りを `render-authoring-webgpu-v1` へ接続する。Windows の `MaterialShaderAuthoring.WrapGBuffer` と `GBufferLightingShaderAuthoring` の生成器・数値 guard を共有し、海専用 Renderer や publish 分岐を持たない。

この工程は Linux の C# Build、Slang／WGSL／reflection、実 JavaScript executor の fake-device 確認である。実 GPU、Browser 実行、画面、性能の確認は実行していない。既存 Windows Forward／Vulkan Deferred の実行実績を、新しい共通 GBuffer adapter の成功へ読み替えない。

## 公開 C# と所有

```csharp
var b = new RenderAuthoringBuilder();
var surface = b.GBuffer("primary", RenderGBufferLayout.StandardHalf);
var g = new ShaderGraphBuilder();
var pixel = g.CurrentPixel(g.GBufferSurface());
var light = b.GBufferLighting("lighting", surface,
    g.Build("surfaceLighting", pixel.Surface.BaseColor));
var history = b.History("surface-history");
b.StoreHistory(history, light);
RenderAuthoringPlan plan = b.Build(b.Fxaa("fxaa", b.ToneMap("tone", light)));
```

`GBuffer(id, layout)` は builder が所有する一つの raster 宣言を返す。`GBufferLighting(id, surface, program, uniforms)` は同じ builder の handle を要求し、EveryFrame の LinearColor HDR 出力を返す。照明 program の資源は `gbufferSurface` に限定し、Pair、auxiliary input、任意 sample、Scene Light／Shadow／Cube の binding をこの初期 ABI へ追加しない。Emission、exposure、PBR lighting は暗黙に加算せず、作者が式へ含める。

後段の Shader／Compute には `RenderAuthoringSample.Normal(surface)` と `RenderAuthoringSample.Roughness(surface)` を名前付き sample として渡す。前者は `WorldNormal`、後者は `None` semantic、両方とも Nearest／Clamp で、同じ `gbuffer-guides-<id>` を読む。Normal は共有 reader が検査・再正規化した world normal、Roughness は lighting floor 前の作者値である。背景の guide は零。可視性が必要な式は同じ UV の現在 Depth も読む。

`StandardHalfWithSurfaceUv` は [全精度 UV と固定グリッド変形 Motion](webgpu-surface-uv-and-geometry-motion-v1.md) の二回 raster を使う。`RenderAuthoringSample.SurfaceUv(surface)`／`SurfaceUvBuffer`／`SampleSurfaceUv` は Float2／None、Nearest／Clamp／LOD0の読取りを公開する。作者照明は `g.SurfaceUv(g.GBufferSurface())` で同じ pixel の値を読む。Normal／Roughness と同じ owner・前処理依存・現在frame再利用の制約を維持する。

GBuffer 宣言は従来の Forward raster を置き換える。少なくとも一つの `GBufferLighting` が必要で、従来の暗黙 `SceneColor`／`extracted` を Pass の input、auxiliary input、sample、History source に使うと `AUTHORING_GBUFFER_FORWARD_COLOR_UNAVAILABLE` で拒否する。明示照明の戻り値から後段の Color、History、Tone、FXAA へ接続する。raster 前の Geometry／Material prepass は、この frame の GBuffer／guide に依存できない。

共通 fixture は [WebGpuGBufferRecipe](../src/Engine.Rendering.WebGpu.Tool/GBufferProbe.cs)。typed Scene、既定材質と opaque 作者 Surface、名前付き Float／Float3 Uniform、Normal／Roughness consumer、Shared History store、Tone／FXAA を含む。History は既定の LinearColor／Shared reset／AllAppearance／初期値零で、照明出力を保存する。保存だけで temporal resolve や自動 reprojection が実装済みとはしない。

## 保存 schema4 と互換性

GBuffer を宣言する Plan だけ `schemaVersion: 4`、`geometry: "deferred-surface-v1"` を使用する。root `gbuffer` は `id`、完全な layout 宣言、派生した `guidesResource` と、UV layout の場合だけ `surfaceUvResource` を保持し、lighting Pass は `kind: "gbuffer-lighting"` と `input: "gbuffer-<id>"` を持つ。JSON reader は builder を通して所有・接続を再検査し、guide／UV 名の偽装や未生成の Forward 色を受け入れない。

`InspectGBuffer()` は layout と派生資源名を返す。未 Cook JSON に native handle、WGSL、GPU pixel を保存しない。GBuffer を持たない Plan の schema1／2／3 と canonical JSON は従来の branch を維持する。既存 ColorPipeline／Vulkan Deferred の保存形式を schema4 へ置き換えない。

## StandardHalf の完全 Surface

WebGPU profile は `RenderGBufferLayout.StandardHalf` または `StandardHalfWithSurfaceUv` の canonical layout と hash の完全一致を要求する。Half layout 自体の schema は2、id は `surface-standard-half`。基本 MRT は次の四 attachment で、合計 **28 byte/sample**。

| location | attachment | WebGPU format | channel | byte/sample |
|---|---|---|---|---|
| 0 | base-metal | `rgba16float` | BaseColor RGB、Metallic | 8 |
| 1 | normal-rough | `rgba16float` | world Normal XYZ、Roughness | 8 |
| 2 | emission-coverage | `rgba16float` | Emission RGB、Coverage | 8 |
| 3 | ObjectId | `r32uint` | 同じ raster の uint Identity | 4 |

Surface plane と Identity は零 clear、device Depth は0～1で clear1、opaque coverage は1。Depth attachment は `depth24plus`、depth compare は less。同 frame の depth を `r32float` texture へ copy して reader に渡す。BaseColor／Emission は Linear、Metallic／Roughness は0～1、Emission は exposure 前である。

共有 producer は normal を正規化し、finite 値と half の表現可能域を検査する。reader は背景の零 plane／Identity0／Depth1／Coverage0 の整合、finite 値、Identity、Depth、係数域、normal の長さを検査する。StandardHalf は `abs(dot(normal, normal) - 1) <= .002` を維持し、その後もう一度正規化する。raw Half normal が厳密unitになることを要求しない。guide は plane の単純 copy ではなく、この同じ reader を経由する。

`StandardHalfWithSurfaceUv` の logical layout は schema3／36 byte の完全宣言を保存し、物理配置を基本28 byte MRTと別の `rg32float` UV描画へ分ける。UV描画は同じ draw／triangle順を私有Depthのclear1／write／lessでreplayし、第一Identityを照合する。SurfaceUvはfloat32の精度を保持する。`Standard` の52 byte MRTと任意 layout は `TARGET_WEBGPU_GBUFFER_LAYOUT_UNSUPPORTED` で拒否し、core予算を緩めない。選択Layerは後続である。

## Cook／manifest／binding ABI

raster vertex は `commonMaterialVertexMain`、Half fragment は `fragmentGBufferMain`。UV layoutはfull共有Surface評価を保った `fragmentGBufferBaseMain` と `fragmentGBufferUvMain` を使う。既定 Surface とすべての opaque named Material を共有 `ValidateGBuffer` で検査して Cook する。Texture と作者 Uniform は既存共通 Scene の binding を利用する。GBuffer raster の MaterialField は初期範囲外で、`TARGET_WEBGPU_GBUFFER_MATERIAL_FIELD_UNSUPPORTED` を返す。

照明と内部 guide は共有 `gbufferLightingMain`、workgroup **8×8×1**、kernel ABI **`engine-gbuffer-lighting-compute-v1`** を使う。

| group／binding | 資源 | 契約 |
|---|---|---|
| 0／0 | 書込み Storage Buffer | `array<u32>`、RGBA32F の float bits と同じ byte 表現 |
| 0／1 | View Uniform | 176 byte／44 float |
| 0／2 | copied Depth | `texture_2d<f32>`、`r32float` |
| 0／3 | ObjectId | `texture_2d<u32>` |
| 0／4～6 | Surface plane | `texture_2d<f32>`、上記三 plane |
| 0／7 | full precision SurfaceUv | UV layoutだけ `texture_2d<f32>`、`rg32float` |
| 0／31 | extent Uniform | 16 byte、`uint4(width, height, 0, 0)` |
| 2／0 | 作者 Uniform | active の場合320 byte、名前順の float4 slot |

group1 はこの reader のためには空。共有 guard のため group0 の0～6と31、UV layoutなら7も必須とし、作者 Uniform があれば group2／0も必須とする。最適化後の active reflection は許可した binding／kind／size の集合と照合する。作者 Uniform は最大16個の Float／Float2／Float3／Float4、各 offset は `slot * 4` float、未使用 padding は零。manifest の `uniformFloatCount` は作者成分数の合計であり、slot の最大 offset ではない。

lighting Pass metadata は `gbufferId`、上記 `kernelAbi`、`viewUniformFloatCount: 44`、`requiresDepth: true`、`samples: []`、artifact の `outputChannels: 4` を持ち、一般 Color wrapper の `resourceLayout` は付けない。この照明の Storage Buffer は出力一本であり、三 Surface plane と Depth／Identity texture を Storage Buffer 数へ加算しない。後段の guide sample は [共通物理資源配置](webgpu-resource-layout-v1.md) を使用する。

root manifest の `gbuffer` は layout／`layoutCanonicalJson`／`layoutSha256`／`guidesResourceId` と `vertexArtifact`／`defaultArtifact`／`guidesArtifact` を保持する。UVの場合だけsplit `rasterAbi`、`surfaceUvResourceId`／`surfaceUvArtifact`／`defaultSurfaceUvArtifact`を追加し、named Materialも `surfaceUvArtifact` を持つ。named Material の artifact は同じ MRT と generic reflection fields を持つ。GBuffer metadata を execution metadata hash に含め、Browser は allocation 前に Plan、canonical layout、hash、資源名、Pass、MRT、required limits を照合する。layout hash は layout schemaに応じた `gbuffer-layout-v2\n`／`gbuffer-layout-v3\n` と canonical layout JSON から導出する。

source binding ABI は `engine-webgpu-gbuffer-vertex-v1`、`engine-webgpu-gbuffer-raster-v1`、`engine-webgpu-gbuffer-lighting-v1`、`engine-webgpu-gbuffer-guides-v1` の接頭辞と layout hash、必要な共有 Shader ABI で識別する。Forward cache と混ぜず、WGSL の hash と反射を別に照合する。共有 clip reconstruction は `uv * 2 - 1` を保ち、既存 `currentViewUniforms` と vertex 一箇所の Y mapping を使う。View／reader 側へ追加の Y flip を入れない。

GBuffer は guide の world reconstruction にも View を使う。作者照明が定数だけでも、Scene の invertible ViewProjection を export／check 前に要求する。不正 Camera は C# の `COLOR_VIEW_CAMERA`、Browser の `WEBGPU_VIEW_CAMERA` で拒否する。

## 所有予算・失敗保持・resize

Device の color attachment 数4以上、`maxColorAttachmentBytesPerSample` 28以上、Uniform binding capacity320以上を allocation 前に確認する。artifact の active limits、texture extent、Storage binding／Buffer capacity も既存共通検査で確認する。Storage Buffer stage 上限8、Plan の storage budget、固定256MiBの transaction-owned byte budget を維持する。

owner は三 Surface plane、guide の RGBA32F front／back、View176、extent16、既定／guide Uniform、lighting Uniform、pipeline を所有する。Surface plane は `24 * width * height` byte、guide 二面は `32 * width * height` byteで、copied Depth 二面、各照明／Post 出力二面、History二面、guard、Scene attachment 等も固定所有予算へ含める。UVはtexture8＋privateDepth4＋extracted Buffer二面32 byte/pixelを追加する。値は要求した論理 byte であり、driver の物理使用量ではない。旧ownerと候補の同時生存を含む実peak GPU memoryの測定・認証ではない。

実行順は必要 prepass → Surface MRT raster → UV layoutなら同順UV replay → current Depth copy → validated guide／UV extractor → 明示照明 → Color／Tone／FXAA → finite receipt → commit。旧 Forward HDR extract は実行しない。通常 draw は画像／Tensor を CPU へ読み戻さず、guard の16 byte receipt は読む。

照明、guide、History の accepted front、History frames／generation／valid、frame counter は guard と queue completion、error scope の成功後に採用する。History source の copy は共通 commit 内に置く。失敗時は accepted front と byte、accepted Depth、History state を保持し、busy を解除して retry を許可する。Surface planeとhost ObjectId／raster Depthは単一のprivate作業資源であり、失敗frameでも上書きされる。そのattachment内容を保存済み成功画像として公開する保証はしない。

resize は新 extent の完全な独立候補を用意してから採用する。候補失敗は旧 owner／extent／accepted front を保ち、候補の plane／Buffer を回収する。成功後は旧資源を回収し、Scene asset が所有する Material Uniform を owner の dispose で破棄しない。apply／draw／read／resize の並行操作は既存共通 guard で拒否する。

## 入口・検証記録・後続

```bash
pwsh -File eng/engine.ps1 render example-webgpu --recipe gbuffer --output artifacts/my-gbuffer-input
pwsh -File eng/engine.ps1 render check --plan artifacts/my-gbuffer-input/plan.json --scene artifacts/my-gbuffer-input/scene.json --target webgpu --profile render-authoring-webgpu-v1
pwsh -File eng/engine.ps1 render publish --plan artifacts/my-gbuffer-input/plan.json --scene artifacts/my-gbuffer-input/scene.json --target webgpu --output artifacts/my-gbuffer-site
```

Linux の固定 .NET／Slang、派生 lock と publish 入口は [共通 WebGPU 実行](webgpu-render-authoring-v1.md) を使う。`example` と `check` は Slang／GPU を必要としない。`--verify gbuffer` の host fixture は canonical roundtrip、共通 Target と拒否診断、shared guard／ABI、Camera、Cook失敗時の旧manifest保持、warm cache を対象とする。Node は実 module に fake device を与えて MRT／binding／Uniform／実行順、失敗時の accepted state、History、resize、回収を確認する。

```bash
pwsh -File eng/verify-webgpu-authoring.ps1 -Recipe gbuffer -OutputDirectory artifacts/my-gbuffer-check
node eng/verify-webgpu-resources.mjs --site artifacts/my-gbuffer-check/site --focus gbuffer --output artifacts/my-gbuffer-check/node-report.json
```

全 fixture の executor 検証では従来の `--site` を使う。既存 fixture の確認と新しい GBuffer fixture の Cook を別runに保った場合、`--gbuffer-site <focused-site>` でGBufferだけ別の生成元を指定できる。

証拠は [completion.json](../artifacts/webgpu-linux/gbuffer-20261011/completion.json) に集約した。最終の対象結果は次のとおり。

- [focused host](../artifacts/webgpu-linux/gbuffer-20261011/focused-history/site/build-report.json) の12件が成功し、対象Buildは警告0／error0、main Shader Cookのcompile／compiler processは0回だった。
- [通常publish](../artifacts/webgpu-linux/gbuffer-20261011/published-final/build-report.json) は成功し、compile／compiler processは0回。公開した8個のBrowser moduleは現sourceとbyte一致した。[通常Target check](../artifacts/webgpu-linux/gbuffer-20261011/target-check-final.json) は `canExecute=true`、diagnostics0で、lighting1／surface-consumer5／Fxaa2本のStorage bindingを返した。
- [最終Node executor](../artifacts/webgpu-linux/gbuffer-20261011/node-history-final.json) の253件が成功した。このrunは旧fixture回帰とHistory付きGBufferを含み、legacy3件を省略した。History copyの元／先を直接照合する確認を強化した [最終GBuffer focused](../artifacts/webgpu-linux/gbuffer-20261011/node-gbuffer-focused-final.json) は38件成功した。二つのrunの件数を合算しない。
- 以前の `node-gbuffer-scene.json` の254件はHistory追加前のGBuffer36件とlegacy3件を含む別時点の結果として保持する。最終件数へ置き換えず、初回compiler失敗logも保持する。

これらを GPU 数値、実 Browser／画面、半精度品質、性能、Windows 新adapterの正式受入へ合算しない。

その後の全精度SurfaceUv／固定グリッド前成功頂点Motionの追加契約と今回の証拠は [専用仕様](webgpu-surface-uv-and-geometry-motion-v1.md) に分ける。上の件数は初期Half工程の履歴として維持する。

新 schema4 の共通 GBuffer 宣言は Windows adapter 未実装で、`TARGET_COMMON_GBUFFER_BACKEND_UNIMPLEMENTED` を返す。旧 Forward と既存 Vulkan Deferred の入口・契約は維持する。選択 Layer／透明合成、任意topology／skinの変形Motion、Scene LightingBindings／Shadow／Cascade／Cube／IBL、任意 Game WASM／Browser SDK は後続。実 GPU の数値・画質・資源寿命確認と GPU 時間／copy cost／driver memory／性能測定も別工程に残す。
