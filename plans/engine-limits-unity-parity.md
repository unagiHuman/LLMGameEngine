# 描画上限の棚卸しと Unity 相当へ向けた設計案

2026-10-25。調査・設計のみ。[作業指示書](engine-limits-unity-parity-workorder.md)と [AGENTS.md](../AGENTS.md) に従う。上限・エンジンソース・製品は変更せず、Build、Cook、描画・撮影、commit、ブランチ操作、push、SDK 公開は実行していない。追加成果物は本書だけで、AGENTS.md への追記もない。

## 1. 結論と調査条件

**小さい固定の制作枠を、実 GPU の能力、変更可能な資源予算、入力を安全に処理する契約へ分離する方針を提案する。単なる定数の増加では足りない。** Graph 全体の件数は Shader 一段の descriptor 上限と別物である。資源129件を拒否した原因はエンジンの Graph 検査であり、実機 GPU の descriptor 不足と確認されたものではない。

| 制作を止めた項目 | 現行値 | 提案 | 第1段階で必要な付随変更 |
|---|---:|---|---|
| Backend Graph 資源／Pass | 最大128／64 | (a) 件数の制作枠を撤廃、(c) CPU 宣言・実メモリ予算で制御 | GraphCompiler、作者見積もり、完成 Graph、診断用 Graph を統一 |
| Vulkan 作者 Pass／Buffer | 最大32／32 | (a) 件数を警告化、(c) 使用量を検査 | `uint` 再利用 mask、JSON、保存 slot の固定範囲も変更 |
| History | Vulkan 最大6、共通作者4 | (a)+(c) 件数でなく両面の容量・更新費用 | 初期化・成功後交換・失敗時保持の契約を維持 |
| Shader Native／nodes | 32／4096 | (a) 制作枠を撤廃、(c) Cook・宣言予算 | JSON・Catalog・compiler 生成費用も追従 |
| Shader 資源 | 8 | (b) 実際の stage 別 descriptor 構成で判定 | 自動追加 binding を含める。WebGPU は別の device 契約 |
| SPIR-V／生成物1file | 1MiB | (c) 明示した入力・Cook・保存予算 | Package、cache、DPV 展開・file 検査を一緒に扱う |
| 数値／Deferred 論理予算 | 各既定64MiB、最大256MiB | (c) 残す。実メモリ由来の既定値＋明示 API | GPU 実割当と旧新候補の重複を別に見積もる |
| DPV／TPB | 各512KiB、DPV 展開8MiB | (c) 大きい制作物を扱う別契約を設計 | 旧形式の読み込みを維持。新形式は旧版で明示拒否 |
| Material Program／Uniform／Texture | 8／16／4 | 第2段階で (a)/(b)/(c) に分離 | 320／384byte UBO と Shader ABI の再設計が必要 |

調査対象の checkout は `be7ab46e60f377bcda1d0787da23437d3cd45ad5`。着手時の `git status --short` は既存の未追跡作業指示書4件だけで、追跡ファイルの変更はなかった。通常 sandbox から `.git` を読めなかったため、読み取りコマンドだけ権限を切り替え、`git -c safe.directory=C:/Users/tiger/UnityProj/LLMGameEngine ...` で status／rev-parse／log／blame を取得した。永続 git 設定は変更していない。

本書の `R/` は `src/Engine.Rendering/`、`V/` は `src/Engine.Rendering.Vulkan/`、`L/` は `src/Engine.Rendering.Live/`、`W/` は `src/Engine.Rendering.WebGpu.Cook/` を表す。`file:line` は調査時点の行番号。定数の詳細索引は末尾の付録に置く。代表検査場所と依存を本文で整理し、値の選定理由を確認できなかった箇所は「不明」とする。推奨分類は実装・採用決定ではない。

### 制作事例から確認できる事実

- [白波の進捗](breaker-whitewater-texture-progress.md)74行付近：完成 Graph が129資源／57Passで拒否。作者29Passとは数える範囲が異なる。
- [roller v3](breaker-roller-progress.md)233行付近：最大 Shader 1,037,420byte、余裕11,156byte。Native32、撮影 Graph128／57、通常127／55。作者29Pass／5History。数値 Buffer と Geometry 安全化・検査の論理量204,605,504／268,435,456byte。これは全 VRAM 使用量ではない。
- 同進捗の GPU stage 中央値30.280896ms、owner total44.6958msは既存測定。今回の再測定ではなく、全 frame60FPSの認証でもない。上限緩和だけで roller の樋状形・白さ・時間品質が解決する根拠はない。

## 2. Unity 側の確認と仮説の修正

| 領域 | 一次資料で確認した扱い | 本エンジンへの意味 |
|---|---|---|
| URP Render Graph | 内部資源の寿命・未使用 Pass の除去・資源再利用を Graph が管理。import した外部資源の寿命は利用側が管理 | 件数の小さな固定枠を品質上限にしない。外部所有・History を一律に自動回収しない |
| Graph 内部表現 | 公開 Graphics `master` の registry は `DynamicArray`。一方、ResourceHandle の index は16bit、version は15bit、index0は null | 「Unity は一切固定上限なし」は誤り。実装上の表現限界は存在する。これは Unity 6.0 固定版の上限を認証した調査ではない |
| Texture サイズ | Unity 6.0 API 文書は GPU の最大値に加えて Unity 自身の16,384上限と実メモリの制約を明記 | RTX が32,768を報告しても、それを Unity と同義にしない |
| Mesh | 既定16bit index と任意選択32bit index、後者には対象 GPU の対応条件 | 本エンジンは既に `uint` index。65,536頂点制限を16bit index 必須と説明できない |
| D3D11 | stage の入力資源128、sampler16を公式表で確認 | Texture 数と sampler 数、Graph 総資源数を混同しない。Vulkan の値へ転記しない |
| keyword | Unity の2021.2変更説明は local65,534への拡張を説明 | variant keyword 数は本エンジンの Native 関数数に対応する値ではない。Native65,534へ変更する根拠にはならない |

出典：[URP の寿命と最適化](https://docs.unity.com/en-us/engine/6000.3/manual/render-pipelines/universal-render-pipeline/customizing-urp/render-graph/introduction)、[最適化指針](https://docs.unity.com/en-us/engine/6000.0/manual/render-pipelines/universal-render-pipeline/customizing-urp/render-graph/optimize)、[Unity registry](https://github.com/Unity-Technologies/Graphics/blob/master/Packages/com.unity.render-pipelines.core/Runtime/RenderGraph/RenderGraphResourceRegistry.cs)、[Unity ResourceHandle](https://github.com/Unity-Technologies/Graphics/blob/master/Packages/com.unity.render-pipelines.core/Runtime/RenderGraph/RenderGraphResources.cs)、[SystemInfo.maxTextureSize](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/SystemInfo-maxTextureSize.html)、[Mesh.indexFormat](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Mesh-indexFormat.html)、[D3D11 resource limits](https://learn.microsoft.com/en-us/windows/desktop/direct3d11/overviews-direct3d-11-resources-limits)、[Unity の keyword 変更説明](https://discussions.unity.com/t/shader-keyword-system-improvements-in-2021-2-alpha/839685)。参照日2026-10-25。Graph の公開文書で128資源／64Passという制作上限は確認できなかったが、文書にないことだけで無制限とは断定しない。

**修正した仮説**：制作上の規模は変更可能な予算、同時 binding／寸法は有効な device limit、ファイルと ID の解釈は安全契約で決める。Unity の機能・品質・性能との同等性は別の受入であり、本調査では認証しない。

## 3. 実機 Vulkan の取得値

2026-10-25 23:00 JST 前後、既存の `C:\Windows\System32\vulkaninfo.exe` で `vulkaninfo --summary` と `vulkaninfo` を実行。描画・撮影はしていない。Instance1.4.341。Intel は GPU0／2／3 に同じ deviceUUID で列挙されるため、異なる3台として合算しない。以下は GPU0 と GPU1 の通常 descriptor limit であり、update-after-bind の大きな別値を代用していない。

| 項目 | RTX 4070 Laptop GPU（GPU1） | Intel UHD Graphics（GPU0） |
|---|---:|---:|
| vendor／device | `10de:2820` | `8086:a7a8` |
| Vulkan／driver | 1.4.341／610.78 | 1.3.240／101.4255 |
| maxImageDimension2D／Cube | 32,768／32,768 | 16,384／16,384 |
| maxUniformBufferRange（byte） | 65,536 | 134,217,724 |
| maxStorageBufferRange（byte） | 4,294,967,295 | 1,073,741,820 |
| maxPushConstantsSize（byte） | 256 | 256 |
| maxBoundDescriptorSets | 32 | 32 |
| maxPerStageDescriptorSamplers | 1,048,576 | 64 |
| maxPerStageDescriptorUniformBuffers | 1,048,576 | 200 |
| maxPerStageDescriptorStorageBuffers | 1,048,576 | 200 |
| maxPerStageDescriptorSampledImages | 1,048,576 | 200 |
| maxPerStageDescriptorStorageImages | 1,048,576 | 16 |
| maxPerStageDescriptorInputAttachments | 1,048,576 | 7 |
| maxPerStageResources | 4,294,967,295 | 200 |
| maxDescriptorSetSamplers | 1,048,576 | 576 |
| maxDescriptorSetUniformBuffers | 1,048,576 | 1,800 |
| maxDescriptorSetStorageBuffers | 1,048,576 | 1,800 |
| maxDescriptorSetSampledImages | 1,048,576 | 1,800 |
| maxDescriptorSetStorageImages | 1,048,576 | 144 |
| maxDescriptorSetInputAttachments | 1,048,576 | 7 |
| maxDescriptorSetUniformBuffersDynamic／StorageBuffersDynamic | 15／16 | 16／16 |
| maxColorAttachments／maxFragmentOutputAttachments | 8／8 | 8／8 |
| maxVertexInputAttributes／Bindings | 32／32 | 32／32 |
| maxVertexInputBindingStride（byte） | 2,048 | 4,095 |
| maxComputeWorkGroupInvocations | 1,024 | 1,024 |
| maxComputeWorkGroupSize（XYZ） | 1,024／1,024／64 | 1,024／1,024／64 |
| maxComputeWorkGroupCount（XYZ） | 2,147,483,647／65,535／65,535 | 65,536／65,536／65,536 |
| maxComputeSharedMemorySize（byte） | 49,152 | 32,768 |
| maxFramebufferWidth／Height | 32,768／32,768 | 16,384／16,384 |
| maxMemoryAllocationCount | 4,294,967,295 | 4,189,118 |
| device-local heap size（byte） | 8,334,082,048 | 17,024,409,600（共有メモリ） |
| device-local heap budget（byte） | 7,528,775,680 | 16,219,103,232 |
| 取得 process の heap usage（byte） | 0 | 0 |
| 非 device-local heap size／budget | 17,024,409,600／16,219,103,232 | 独立 heap なし |

`usage=0` を他 process を含む GPU 全体の無使用とは解釈しない。heap budget は瞬間値で、将来の確保成功・専有量を保証しない。Intel の共有 heap を専用 VRAM と呼ばない。取得時に layer manifest registry の警告はあったが、両 GPU の properties／limits／memory は取得できた。

本機の実値があるため、表を仕様最低値で埋めていない。対象を広げる場合の Vulkan Core 最低保証の例は push constants128byte、storage buffer range128MiB、stage storage buffer4、sampled image16、sampler16、color attachment4。Vulkan1.4等では強化される。stage 合計や同時使用には追加条件があるので、個別最低値を単純合算して対応を宣言しない。[Khronos limits](https://docs.vulkan.org/spec/latest/chapters/limits.html)

### 現行 device 検査との差

`V/RenderDeviceCapabilities.cs:29` が公開する数値は color attachments、storage buffer range、workgroup invocations、push constants の4種。`V/ForwardDevice.cs:38` で物理 properties を取得するが、公開 capabilities には descriptor stage 別内訳、UBO range、画像寸法、heap budget がない。既存の色経路は storage range64MiB、workgroup64、Forward は push80byte以上等を要求する（同:43,54、`RenderDeviceCapabilities.cs:81`）。

新設する能力表は、選択済み device の事実、実装経路の対応、対象用のオフライン宣言を分ける。宣言で実機情報を上書きしない。1 Pass 内の全 layout を stage visibility ごとに数え、`maxPerStageDescriptor*`、`maxDescriptorSet*`、`maxPerStageResources`、`maxBoundDescriptorSets`、buffer range、push size、format support、workgroup の全条件を検査する。`maxBoundDescriptorSets` は同時に bind する set の数であり、フレーム内に確保する descriptor set 全件数ではない。

`V/RenderPipeline.cs:111` の基本 Compute は sampled image1＋storage buffer4。`V/ColorSampling.cs:104` で作者資源に加えて Motion／Identity／cascade／Cube sampler 等の descriptor が増える。したがって作者資源8を GPU の storage buffer8と同一視できない。Program と reflection から最終 ABI の必要量を算出する必要がある。

## 4. 棚卸し表

分類は (a) 小さい件数枠を撤廃して警告へ、(b) 有効な実 GPU／target limit、(c) 明示変更可能なメモリ・入力・処理予算、(d) 安全・表現契約として固定維持。複合表記は別の制約を併用する意味で、無条件の無制限を意味しない。Unity 対応欄の「独自契約」は同じ保存・作者 API が Unity にないことを表し、Unity 無制限という意味ではない。

### 4.1 Graph・作者宣言・容量予算

| 項目・現行値 | 定義／検査場所 | 値の根拠と依存 | Vulkan／Unity 対応 | 提案 |
|---|---|---|---|---|
| Graph 資源64／96／128、Pass32／48／64 | `R/RenderGraphContracts.cs:15`、同:21 | profile 別の有限 metadata 枠。正確な数の選定理由は不明。配列・Dictionary・string ID。検査 fixture は別節 | 直接対応なし／可変 Graph。ただし Unity 内部ハンドルにも有限表現 | a+c |
| Vulkan 作者 Pass16／24／32／32、Bufferも同数 | `V/RenderImageResources.cs:8`、`GeneralPassBuilder.cs:107,118`、`ColorPipelineBuilder.cs:344` | 初期の小規模 profile を段階拡張。Pass slot、32bit reuse mask、保存 resolver に依存 | 直接対応なし／Graph・処理費用 | a+c |
| 共通作者 Pass16／24／32、Buffer16／24、History4 | `R/RenderAuthoringPlan.cs:114`、`RenderAuthoringResources.cs:169`、同:201,277,336 | Standard／Extended／BoundedComposition。Vulkan の32Buffer／6Historyより狭い。共通 JSON と Web Cook が入口 | 直接対応なし／独自作者契約 | a+c |
| Vulkan History4／4／6／6 | `V/RenderImageResources.cs:10`、`ColorPipelineBuilder.cs:218` | 両面 Buffer を実生成。6を選んだ数値根拠は不明 | storage range と両面メモリ／持続資源 | a+c |
| Vulkan combined17／32／40／64 | `V/RenderImageResources.cs:14`、`ColorPipelineBuilder.cs:372` | Pass＋image＋History＋Geometry×3の予備見積もり。GPU の保証値ではない | 完成 Graph の費用へ統合 | a+c |
| 共通作者 combined17／32／40、推定資源64／96 | `R/RenderAuthoringResources.cs:443` | Geometry×3、History、Shader等の見積もり。入口差がある | 同上 | a+c |
| 固定資源予約18／18／0／0 | `V/RenderImageResources.cs:22` | Geometry profile は完成 Backend Graph で正確に数えるため予約0（コードコメント）。共有予約で合法 Graph を拒否しない | GPU limit ではない | a |
| 作者 sampled image8 | `V/RenderImageResources.cs:72` | image＋packingを別確保。Catalog にも8を直書き | 寸法／format はb、容量c／Graph | a+b+c |
| Geometry入力16、頂点 stream2texel／頂点 | `V/RenderComputeGeometry.cs:70,75,100`、`R/RenderAuthoringResources.cs:175,433` | 固定個数のハードウェア根拠なし。safe copy＋検査32byte／stream、PreviousWorld fallback の予算 | buffer range／vertex input、メモリ | a+b+c |
| Material input32、feature input32、作者 Program8 | `R/RenderAuthoringMaterials.cs:43`、`R/RenderFeatureInputs.cs:30,48` | 作者配列・JSON・Program Libraryへ連結 | 独自契約 | a+c（Program ABIは後段） |
| 作者 Texture宣言32、Cube宣言4、late layer1、feature要求64 | `R/RenderAuthoringTextures.cs:19`、`RenderAuthoringCube.cs:23`、`RenderAuthoringLayer.cs:70`、`RenderAuthoringPlan.cs:115` | 初回範囲。個数根拠は不明。layer1は実行順・blend実装範囲にも関係 | Graph／binding／実装機能 | 宣言数a+c、layerはdを経て設計拡張 |
| 数値Buffer予算 既定64MiB／最大256MiB | `R/RenderAuthoringResources.cs:176`、`V/GeneralPassBuilder.cs:70`、同:76、`ForwardRenderer.cs:101` | 明示 opt-in、誤った大量確保を拒否。256という値の実機由来根拠は不明。全VRAMではない | storage range＋heap／メモリ | c+b |
| Deferred予算 既定64MiB／最大256MiB、最小1MiB | `V/RenderDeferredPipelineDefinition.cs:9,37` | attachments／HDR／guides／binding等の論理和。数値予算とは別の検査 | format／attachments＋heap | c+b |
| 固定Buffer各軸512、relative level0..11 | `V/GeneralPassBuilder.cs:16,44,50`、`R/RenderAuthoringResources.cs:17,33` | row atlas と render-relative 解像度。11の選定理由は不明 | 数値Bufferは imageDimension でなく storage range／dispatch が主。image化した時は画像limitも必要 | b+c、level表現はd |
| LayeredRows 幅512／slice高512／2..4層／合計高1024 | `V/GeneralPassBuilder.cs:32,47` | 行slice補間・field ABI、Catalogに4。真の3D image arrayではない | storage range／画像化時寸法 | b+c、境界計算の契約d |
| RenderField軸knot16 | `R/RenderFieldLayout.cs:12,21` | Shader式・補間展開。16の理由不明、座標単調性は安全契約 | 直接対応なし | a+c、順序・有限性d |
| Color feature stack16 | `V/RenderColorFeatureStack.cs:114` | feature順序をPlanへ展開、件数由来のGPU制約なし | Graphに展開した費用 | a+c |

### 4.2 Shader・Material・Light

| 項目・現行値 | 定義／検査場所 | 値の根拠と依存 | Vulkan／Unity 対応 | 提案 |
|---|---|---|---|---|
| IR nodes4096／parameter64／Native32／resources8 | `R/ShaderGraphBuilder.cs:9`、`ShaderJson.cs:151,162,178`、`ShaderContracts.cs:160` | pure Shader の有限構築。個別数の根拠不明。IDはint、List／Dictionary、JSON・Catalog・Slang生成が依存 | nodes／Native数のdevice limitなし、資源だけdescriptor関連 | nodes等a+c、resources b+c |
| Native式4096文字／開き括弧64／引数16 | `R/ShaderNativeInspection.cs:14`、`R/ShaderCompiler.cs:664` | 有限な式言語の検査、任意C#実行口ではない。括弧64は深さでなく開き括弧の総数。正確な値の理由不明 | 独自の安全契約 | d（別途必要性があればcへ再設計） |
| conditional深さ16／Fold回数2048／component呼出128 | `R/ShaderConditionalRegions.cs:6`、`ShaderFoldRanges.cs:5`、`ShaderGraphBuilder.Components.cs:5` | 再帰・構築暴走と巨大展開の防止。反復の意味と型安全は維持 | 汎用Graphに同一値なし | 深さd、展開量c、component件数a+c |
| Shader JSON2MiB、package内IR／Source／reflection／SPIR-V各1MiB | `R/ShaderJson.cs:70`、`V/PostShaderPackage.cs:50`、`MaterialShaderPackage.cs:53`、`RenderGBufferPackage.cs:54`、`RenderGBufferLightingPackage.cs:48` | parser／Cook／保存安全枠。IR入口で2MiB可でもpackageで1MiB拒否。manifest／layoutは64KiB | module byte数に対応する単一VkPhysicalDeviceLimits値なし／compilerとメモリ | c |
| SPIR-V20..1MiB、4byte整列、SPIR-V1.3、main・stage検査 | `V/SpirvAsset.cs:19,26,30` | W3/W4 compiler生成物の構造guard。1MiBの実機根拠不明。完全SPIR-V validatorではない | byte上限はdevice limitでない | 容量c、整列・header・stage d |
| generated Slang／reflection1MiB | `V/ShaderDevelopmentCooker.cs:172,204`、`GBufferDevelopmentCooker.cs:67`、`R/GBufferLightingShader.cs:206`、`V/ForwardRenderer.cs:110` | binaryだけ拡張してもSourceやreflectionで拒否。cache recipe／hashに関係 | compilerの入力予算 | c |
| Program8／材質128 | `V/MaterialProgramLibrary.cs:7`、`RenderDeferredPipelineDefinition.cs:44` | DPV `slot00..07`、Scene配列、cache、descriptor pool | 同時bindingとは別 | a+c、ABI移行は第2段階 |
| Material Uniform16、Texture2D＋Cube計4、Field4 | `R/MaterialProgramBinding.cs:8,30` | 320byte legacy UBO／384byte field UBO、固定offset、固定binding・生成Shader・reflection・JSON | UBO range、stage descriptor／API上限 | b+c＋ABI契約d |
| Light16、Light UBO1040byte | `R/RenderLighting.cs:68` | CPU packingとShader定数配列、全Light走査費用。16の選定理由不明 | UBO/SSBO range・処理費用／render pipeline依存 | b+c、packing更新が必要 |
| directional owner1、cascade最大4、size16..2048、parameter80／384byte | `R/RenderDirectionalShadow.cs:10`、`RenderShadowCascades.cs:11`、`V/ForwardRenderer.cs:97` | 初回shadow構成、metadata固定layout、cascade用追加descriptor | image寸法、descriptor、メモリ／pipeline実装 | owner／cascadeは機能設計後a+b+c、layout d |
| GBuffer attachment最大8 | `R/RenderGBufferLayout.cs:47`、`V/RenderDeviceCapabilities.cs:29` | layoutの構造上限と実機チェックを併用 | 両GPU8、Core最低4／API limit | b。layout表現の境界d |
| Deferred追加lighting出力4、透明layer1 | `V/RenderDeferredLightingOutput.cs:8`、`RenderDeferredLayers.cs:40`、`RenderDeferredPipelineDefinition.cs:54,67` | 固定filenameと実行構造。layer追加は単なる定数変更ではない | Graph・blend順・メモリ | 出力a+c、layerは設計後a+b+c |
| Post push64byte、Forward push80byte、lighting push8byte | `V/PostShaderPackage.cs:125`、`V/ForwardDevice.cs:54`、`R/GBufferLightingShader.cs:94` | Shader ABIの固定構造。任意にGPU上限まで埋めるものではない | maxPushConstantsSize／API | bで対応可否、構造はd |

### 4.3 Scene・Mesh・Texture・表示経路

| 項目・現行値 | 定義／検査場所 | 根拠と依存 | Vulkan／Unity 対応 | 提案 |
|---|---|---|---|---|
| Mesh頂点65,536／index196,608、三角形indexは3の倍数 | `R/ForwardContracts.cs:22`、`RenderMeshContentHasher.cs:28` | `uint` index。hash／Normal cacheの最大byte式、Geometry、particle上限が依存。65,536を選ぶ理由不明 | allocation／draw／index range、Unityは32bitも可 | 件数a+c、範囲・三角形整合d |
| world grid 幅256／高512、積65,536、index196,608 | `V/RenderComputeGeometry.cs:30`、`R/RenderAuthoringResources.cs:89` | Mesh制限から派生、grid生成・safe頂点検査 | draw／buffer range／メモリ | b+c、overflow guard d |
| Scene Mesh128／Material128／Instance4096 | `R/ForwardContracts.cs:105`、`V/RenderCpuJobs.cs:58,91` | `V/ForwardFrame.cs:16` が4096×160byteを常時確保。ownerコピー／culling／Motion／SceneDocumentも依存 | 総数はdevice limitなし／メモリ・選別費用 | a+c |
| Motion4096、44＋20×N floats | `R/RenderMotionTable.cs:99` | Motion table、object IDはuint、packed surfaceは別のfloat表現あり | storage range／対応するShaderと表現 | a+b+c、packing精度d |
| SceneDocument Instance最大4096、owned64MiB、JSON128MiB | `R/RenderSceneDocument.cs:15`、同:43,48、`RenderSceneDocumentJson.cs` | Scene公開所有コピー。JSONと実payloadは別枠 | 独自Scene保存、Unity同値なし | c、有限・参照整合d |
| Texture2D 各軸1024、RGBA8、Scene／Program群のTexture64MiB | `R/Texture2DAsset.cs:32`、`ForwardContracts.cs`の`TEXTURE_SCENE_BUDGET`、`V/MaterialProgramLibrary.cs:23` | mipを含む論理量、所有コピー。1024の数値根拠不明 | imageDimension／format＋heap／Unity上限16,384 | b+c、format解釈d |
| Reload FMV1 頂点16,384／index49,152、FTX2/3含めpayload1MiB | `R/ForwardReloadContracts.cs:30,42,47`、`Texture2DAsset.cs:105,115` | 通常Meshより狭い。1024²Textureは作成できてもFTX1MiBで運べない | 転送・保存の独自契約 | c、旧encoding読込d |
| Cube各面64、payload1MiB | `R/TextureCubeAsset.cs:39,111` | float RGBA、6面mip・SPB／TPB保存。実機由来ではない | imageDimensionCube・filter format／メモリ | b+c |
| 通常Pipeline各軸16..512、最大262,144pixel、既定256² | `R/RenderPipeline.cs:6,12` | bounded offscreen／CPU参照入口。別の明示GPU presentation経路と区別 | framebuffer／image寸法＋メモリ | b+c |
| DPV開発previewは同extent、最大256²、neural入力最大256／出力2倍 | `V/DevelopmentPipelinePackage.cs:149`、`ForwardRenderer.cs:91` | 既存previewと学習modelの限定契約。1080p実行不能という意味ではない | 独自preview／model範囲 | preview c、model shape d |
| UI512quad、Texture32 | `R/UiCanvas.cs:62`、`R/ForwardFrameValidation.cs:34`、`V/UiOverlayGpu.cs:16` | `_uiBytes`／overlay固定配列、Shader／drawのpacking | vertex buffer／descriptor／メモリ | a+b+c |
| CanonicalState文字数4,194,304、reset理由128文字 | `R/ForwardFrameValidation.cs:33,35` | state hash・有限ログ／識別子。4MiB wireではない（文字数検査） | 独自frame binding | c、hash／意味d |
| LODSTA01 restore最大68MiB、crossfade groupはScene範囲 | `R/RenderSceneLodState.cs:56`、`RenderSceneLodCrossfadeState.cs` | semantic ID再bind、保存hash。GPU History pixel保存ではない | 独自Snapshot | c、version・ID整合d |

### 4.4 保存・Live・SDK・Web

| 項目・現行値 | 定義／検査場所 | 根拠と依存 | Vulkan／Unity 対応 | 提案 |
|---|---|---|---|---|
| DPV1..6外側最大512KiB | `V/DevelopmentPipelinePackage.cs:11,111` | 完全owned closure。Console／CLI／Snapshotに埋込。旧値をcontractとして公開 | GPU limitなし／独自保存 | c、旧decoder d |
| DPV展開最大8MiB、file最大1MiB、最大768file、filename96byte | `V/DevelopmentMaterialProgramClosure.cs:11,38,66`、`DevelopmentDeferredPipelineClosure.cs:77,85,104,115` | 圧縮爆弾・境界外・余剰bytes防止。個別数の理由不明 | 圧縮／CPUメモリ予算 | byte／file数c、path・整合d |
| 色closure最大176file、program resolver8slot／Post resolver24slot | `V/DevelopmentColorPipelineClosure.cs:11`、`DevelopmentDeferredPipelineClosure.cs:121,128`、`DevelopmentMaterialProgramClosure.cs:70,78` | 32作者Passが可能でも保存参照は24Shader folder固定。全PassがShaderとは限らないので常に失敗するという意味ではない | 独自保存 | a+c、新schemaで明示化 |
| TPB1/2最大512KiB、Probe2、binding最大532 | `V/StaticProbePipelineAsset.cs:31`、同:69,121,130,357 | DPVを内包。532＝128×4＋4×(1＋4)。SPB1／SPV1も内包 | 独自完全所有保存 | c、component／hash／結合整合d |
| SPB最大1MiB、SPV512KiB、Atmosphere archiveはDPV上限と同じ | `V/StaticProbeAsset.cs:39`、`StaticProbeVisibilityAsset.cs:22`、`AtmospherePipelineAsset.cs:15,51` | header48、Atmosphere header16KiB。GPU配列ではなく保存枠 | 独自保存 | c、形式安全d |
| Development wire66MiB、metadata512KiB、image256²×4byte | `src/Engine.Development/DevelopmentWire.cs:9,31` | checkpoint64MiBとframingを運ぶ。指示書の一律4MiBはこの経路では該当しない | 独自wire | c、長さ・kind整合d |
| game16MiB／checkpoint64MiB／control48MiB | `src/Engine.Development/DevelopmentContracts.cs:61` | renderer製品だけでなくsimulation等も内包する上位契約 | 独自Snapshot | c、今回simulation契約は変更対象に含めない |
| 描画診断ROI最大4MiB | `V/GBufferGpu.cs:303`、`GBufferLightingGpu.cs:299,323`、`RenderPipeline.cs`の診断検査 | 1回のreadbackを有限化。通常presentation全体のwire上限ではない | transfer／host memory費用 | c。大きい対象は分割ROI維持 |
| Live32source／1file1MiB／合計16MiB、shared assembly cache256 | `L/RenderLiveCompiler.cs:21,57,97,204`、`RenderLiveCompiler.ModuleLoading.cs:11,35` | Roslyn入力・共有assembly保持の予算。個別値の根拠不明 | CPU資源／Unityに同じ入口なし | file件数a+c、bytesとcache c |
| Web manifest8MiB、composition32MiB、transaction owned256MiB | `W/WebGpuRenderAuthoring.cs:32` | Source-free Cookとrollback候補のlogical payload。WASM heap全量と同義ではない | WebGPU／WASM独立予算 | c |
| WebGPU offline：group4、storage8、UBO12、texture16、sampler16、vertex attr16 | `W/WebGpuShaderAbi.cs:131`、`R/RenderTargetSupport.cs:89,423` | 保守的target profile。Vulkan実値を適用してはならない | WebGPU deviceのrequest後limit／API | b、offlineは明示profile d |
| WebGPU workgroup軸256／256／64、積256、binding index1000未満 | `W/WebGpuShaderAbi.cs:124,133` | offline検査。1000の選定理由は不明 | device workgroupとbinding数を照合 | workgroup b、index安全d |
| WebGPU filter最適化：半径10、group幅8、最小sample8、shared16KiB、zero-interval最適化8domain | `W/WebGpuImageFilterTiling.cs:13`、`W/WebGpuZeroIntervalReuse.cs:20` | 汎用描画の拒否上限ではなく最適化適用条件。対象外は元Source経路。数の選定理由は不明 | shared量はdeviceとも照合。Unity同値なし | 閾値はa、shared安全b、同値proofとrecipe d |
| Web実行のattachment byte32/52、簡易packet instance32 | `src/Engine.Rendering.WebGpu/webgpu-renderer.mjs:23,112` | adapterからbyte数を交渉、通常Scene経路とは別の簡易packet | device limit／独自packet | byte b、packet a+c（ABI更新） |

### 4.5 cache・queue・描画機能ごとの限定値

次の値も描画制作の制約になる。主な制限値と根拠を同じ方式で記録する。品質の数値範囲・有限性、enum、hash、stride等を、規模拡張に便乗して緩めない。

| 群・現行値 | 定義／検査場所 | 根拠・依存／Unity対応 | 提案 |
|---|---|---|---|
| Cook memory cache32entry／64MiB、dependency32／4MiB | `V/ShaderDevelopmentCooker.cs:17`、`ShaderCookDependencyReceipt.cs:18`、`ShaderCookCacheSnapshot.cs:53` | CPU保持payload、object overheadを含まない。Snapshotにも同じ検査。Unity同値なし | c、上限到達はeviction／再Cookへ |
| persistent256entry／256MiB、entry32MiB、64file、1file1MiB | `V/ShaderCookPersistentCache.cs:104` | 検証済み製品のdisk保持。1MiB拡張時の後段拒否源 | c、recipeと旧cache識別d |
| driver pipeline cache64MiB | `V/DriverPipelineCache.cs:16,57,96` | driver依存binary、UUID／headerで照合 | c、driver identity d |
| Material hash cache128、Mesh copy cache128、hash/Normal cache各固定byte式 | `V/RenderMaterialHashCache.cs:24`、`RenderOwnedMeshCopyCache.cs:18`、`R/RenderMeshContentHasher.cs:11`、`RenderMeshNormalGenerator.cs:11` | scene上限と同数。copy cacheの削除ID配列128。bytesはMesh上限から派生 | c、固定配列も動的化 |
| frame queue既定2／最大3、control既定32／最大256、GPU in-flight既定1／最大2 | `V/RenderThreadLane.cs:59,63`、`RenderThreadHost.cs:18,26,198` | バックプレッシャー・資源寿命。in-flightでUniform／upload／旧新所有が重複 | dを維持、拡大は別の同期設計 |
| frameのuniform更新128entry、entry内1024名、合計64MiB | `V/RenderThreadHost.cs:51,56` | CPU所有copyの予算、Shaderの実Uniform検査は別 | entry数a+c、bytes c |
| upload staging最大64MiB | `V/RenderGpuUploadStaging.cs:20` | accepted frameに紐づくCPU一時保持 | c、fence前回収禁止d |
| CPU jobs最大32worker、graph1024job、既定vertex閾値8192／batch8 | `src/Engine.Core/Jobs/JobScheduler.cs:11`、`JobGraph.cs:9`、`V/RenderCpuJobs.cs:15` | 並行度・job分割。描画以外の共有基盤でもある | c、通常既定は性能指針a。第1段階で共有job契約は変更しない |
| dynamic Probe staging256MiB、queue既定4／最大64、identity4096、worker1、retirement receipt16 | `V/DynamicProbeUpdateJob.cs:55`、`DynamicProbeUpdateQueue.cs:14,25,27`、`DynamicProbeBackgroundUpdate.cs:17`、`DynamicProbeCaptureContext.cs:25` | CPU/GPU候補の所有重複とretirement、並行実装制約 | bytes/queue c、worker/lifetime d、identity a+c |
| Probe query256／候補8、Probe pair／donor2、Bake samples256／GGX16 | `V/StaticProbeReflectionPlacement.cs:42`、`R/EnvironmentLighting.cs:9`、`ReflectionGgxFilter.cs:10`、`V/StaticProbePipelineAsset.cs:32` | bounded CPU選別・Shader展開・Bake予算。UnityのProbe実装とは別契約 | query等c、donor/ABI dを経て拡張 |
| atmosphere最大16step／solar knot17、fog16step、cloud8..32step／sun4、LUT128KiB、runtime payload1MiB | `R/AtmosphereShader.cs:150`、`VolumeFogShader.cs:34`、`VolumetricCloudShader.cs:63`、`VolumetricCloudLightingLutShader.cs:9`、`AtmosphereRuntimeController.cs:48` | 積分・表生成の品質と生成費用。単なるGraph件数ではない | c、解法・layout条件d |
| AO32sample、SSR64step、depth hierarchy512／level11、SSGI mesh96triangle、proxy4球／8box、trace32ray | `R/ScreenSpaceEffects.cs:8,63`、`ScreenDepthHierarchy.cs:8,36`、`ScreenGiMeshScene.cs:62`、`ScreenGiProxyScene.cs:19,31` | 線形探索・式展開／精度・品質。SSGI重点sampling32/16の限定は対応する実装計画の残務 | c、解法の再設計後に拡張。Unity GI同等性は別受入 |
| Lens64tap／半径32、Line1024point／8key | `V/LensPsfAuthoring.cs:33`、`RenderLineAuthoring.cs:49` | フィルターとMesh生成の有限費用 | c、意味・曲線整合d |
| wave8／interaction event8、FFT8..256・grid最大128／butterfly group最大3、foam resolution256 | `V/OceanWaveAuthoring.cs:133`、`OceanInteractionAuthoring.cs:104`、`OceanFftAuthoring.cs:35`、`WaterFoamAuthoring.cs:12` | Uniform固定配列、FFT段数とgrid生成・Shader式膨張 | c、pow2／数値意味d |
| terrain resolution129、bathymetry256、heightfield129 | `V/WorldTerrainHeightAuthoring.cs:35`、`WorldBathymetryAuthoring.cs:51`、`R/TerrainHeightfield.cs:10` | 保存header＋寸法²×4、整数高さ・patch生成。Unity Terrainと同一仕様ではない | c、整数範囲・保存整合d |
| 草columns v1最大32／v2最大56／v3以降96、2window最大18,432候補 | `R/RenderGrassPopulation.cs:25,41` | GPU一括配置と8batch、rootは32byte、instance160byte、indirect20byte。world cell12bit×2＋band／予約ID領域。最大候補だけ変えてはいけない | c、ID packingと世代契約d |
| 草影のindex prefix192（8刃分） | `R/RenderGrassPerformance.cs:8,10` | 作者Meshのindex順に依存する性能・画質preset。一般index bufferの最大値ではない | dを維持。影品質／Mesh構造を変える工程で更新 |
| particle burst／emitter8..16,384・pow2、schedule16、ordinal16,777,215 | `V/GpuParticleAuthoring.cs:38`、`GpuParticleEmitterAuthoring.cs:9,41` | Mesh最大頂点数と状態atlas、float整数exact範囲。四面体は4V／12I、最大65,536V／196,608I | capacity c、pow2／ordinal表現d |
| sorted billboard128、複合effect3emitters／8sections／capacity128、atlas8×8 | `V/GpuBillboardParticleAuthoring.cs:12,47,205`、`GpuParticleEffectController.cs:16` | 順位付けの全slot走査と式展開。定数増だけで一般大量particle対応にならない | c、algorithmを変えてから拡張 |
| authoring diagnostic path16／target diagnostic256／duplicate候補20 | `R/RenderingAuthoringDiagnostics.cs:17`、`RenderTargetSupport.cs:90`、`V/DevelopmentDeferredPipelineCapacity.cs:24` | 診断表示の有限量。省略件数を記録して制作上限と区別 | d、必要ならページ分割 |
| capability feature32／implementation64、名前等64文字、capability JSON64KiB | `V/RenderDeviceCapabilities.cs:55,69,104`、`RenderTargetCompositionJson.cs:47,50` | 機械可読識別子・宣言サイズ。GPUの機能個数上限ではない | 件数a+c、識別子文法d |
| fence待ち10秒／owner thread終了待ち30秒、観測履歴512 | `V/ForwardRenderer.cs:234`、`RenderThreadLane.cs:192` | deadlock／device lost時の有限待ち、診断メモリ | dを維持。Shader拡大を理由に無限待ちにしない |
| 数値領域・品質の上限：Temporal weight .95、Atmosphere距離10,000m／solar角径の式、波clock86,400秒／水平勾配.8／垂直勾配4、各水面の座標・footprint・変形・height等（詳細値は付録） | `R/CloudTemporalShader.cs:8`、`TemporalAntiAliasing.cs:12`、`TemporalScreenSpaceEffects.cs:29`、`AtmosphereShader.cs:152`、`AtmosphereSolarDiscSettings.cs:8`、`RenderAuthoringShadow.cs:60`、`RenderSceneBuilder.cs:107`、`V/OceanWaveAuthoring.cs:134`、`OceanFftSpectrumAuthoring.cs:79`、`Water*Authoring.cs`等の付録参照 | 有限演算の包絡・逆写像条件・再投影の安定性・品質preset。GPUのcapacityとは異なり、許容領域を広げるには数値の再確認が必要。個々の数の選定根拠は不明。Unityの同じ機能にも同値があるとは未確認 | dを現状維持。全物理量の妥当性を認証したものではない |

### 4.6 値の由来を履歴で確認した範囲

`git blame` では Graph profile と `RenderResourceLimits` の現行行は `28df29d`（2026-10-25、自然環境等の統合）に属する。コードコメントは「32Pass、6History、128 backend resources、owned-byte budget保持」を明記する。これは意図的に有限な profile とした証拠であり、GPUに128資源しかないという証拠ではない。

`ShaderGraphBuilder` の4096／64／32／8は `5544cae`（2026-10-10、開発中ソース保存）。`SpirvAsset` の履歴は W3 `4131fa4`、`3e2f836`、`9c92c16`、`cdba8f3`へつながり、ソースコメントも W3/W4 の構造guardとする。閲覧した履歴には「RTXの能力から1MiBを計算した」等の説明はない。統合・保存commitの日時を個別設計判断の発生日と同一視しない。

[初期色合成仕様](../spec/render-composition-v1.md)14行付近は16Passと64parameter、単queue／同期Fenceという限定範囲を明記。[資源仕様](../spec/render-image-resources-v1.md)、[開発Pipeline](../spec/development-pipeline-v1.md)、[Deferred保存](../spec/development-deferred-pipeline-v1.md) は有限owned closureと旧契約維持を示す。AGENTS.md は「現在のProfile制限を将来の設計上限にしない」「性能予算を無断で緩めない」を要求している。本提案は将来の明示契約変更として扱い、現行fixtureを先に緩めて成功扱いにしない。

## 5. 依存と影響

### 5.1 配列・bitmask・ID・計算量

1. **32bit再利用mask**：`V/ComputeReuseGpu.cs:126` は `uint mask` と `1u << state.Index` を Graph cache keyに使う。C#のuint shiftは下位5bitで回るため、index0と32は区別できない。現在の32作者Pass内では収まるが、拡張後には異なるskip集合を同じものとして再利用する可能性がある。可変bitset、または全skip状態の完全比較へ置換し、33件以上で異なる集合の回帰を行う。単にulongへ替えるだけでは次の64件で同じ壁になる。
2. **stack使用量**：`V/RenderPipeline.cs:604` は `stackalloc ulong[count*2]`。件数撤廃後は大きいGraphでstack枯渇の危険がある。少数時stack、増加時pool等へ切替。サイズ積算はcheckedで計算する。
3. **固定配列**：`V/ForwardFrame.cs:16` のinstance4096×160、UI512×6×24、`RenderPipeline.cs:44` のUI512×32、`UiOverlayGpu.cs:16` のquad配列、`RenderOwnedMeshCopyCache.cs:21` の128削除ID。上限constだけ増やすと、未使用Sceneにも既定確保が増える。使用量に応じたcapacity成長と上限byte検査を同時に行う。
4. **Shader IR**：node ID／binding indexはint、Graphのresource/pass IDはstring。今回確認したGraph資源128に対応する128bit固定maskはない。ShaderのGPU Resourceを増やす場合は生成Sourceとreflectionのoffset計算まで追う。packed normal24bit、particle ordinal24bit、草world IDのbit割当は規模枠と別の精度契約である。
5. **生成量・計算量**：Graph compilerは順序決定に繰り返し`FirstOrDefault`、資源寿命にPass列走査を使う（`R/RenderGraphContracts.cs:44`付近）。件数に対して費用は単純な線形ではない。初期拡張では時間・宣言量を制御し、大規模化時に隣接表・topological sortへ整理する。billboardの順位付け、SSGI mesh総当たり、光源全走査をGraph上限撤廃だけで大量対応扱いしない。
6. **descriptor pool**：現在も多くは実Pass数・資源数からpool量を算出する（`V/RenderPipeline.cs:115`）。metadata枠の撤廃だけなら最大件数分を毎回確保する必要はない。一方、pool数の積算・uintへのcast、layout内の固定追加binding、stage visibilityの総量は新しい境界で検査する。

### 5.2 実行時メモリ・性能

Graph件数、Shader nodes／Nativeの許可枠だけを可変にしても、空のListが上限数分のGPUメモリを先に確保する仕組みにはなっていない。追加した宣言・Cook結果・実GPU資源に応じて使用量は増える。すべての固定配列がこの性質を持つわけではなく、上記Scene/UI配列は変更時に既定確保へ影響する。

History は `V/ColorHistory.cs:43` で実件数を走査し、read/writeの2面を確保する。RGBA32Fなら1History＝幅×高さ×32byte。1920×1080では66,355,200byte（約63.28MiB）で、さらに初期化／upload／in-flightが重なる場合がある。6→任意件数を許す際、History数だけを見る代わりに両面と旧新候補を予算へ加える。

`InspectResourceBudget` は既存検査の論理量と対象範囲を正確に出す入口（`V/RenderResourceBudgetInspection.cs:40`）。declared storage、geometry-safe、Deferred-ownedの範囲は重なり、各予算のUsedBytesを足すと二重計上する。KnownLogicalPayloadBytesもallocation alignment、driver内部、descriptor、CPU node、全in-flightを網羅するVRAM計ではない。新しい全体予算では資源identityで重複を除き、論理payload、実native allocation、host staging、候補overlap、driver推定外を別項目で表示する。

提案する既定値は「実機のheap sizeを丸ごと使う」方式にしない。選択したmemory typeのheap budget、アプリ側既存確保、旧ownerと新候補、in-flight、退役待ち、upload、OS用余裕から利用可能量を計算し、アプリの明示byte予算でさらに制限する。最初は現行64MiBを互換presetとして提供し、新しい自動presetは利用可能量の保守的な割合を使う。割合・最低値・最大値は代表Sceneの確認前には確定しない。ロード中にbudgetが動いた場合は旧ownerを守って候補を拒否し、既に受理した資源を勝手に縮小・破棄しない。

### 5.3 保存・旧版との互換

| 層 | 新版で旧ファイルを読む | 新しい規模のファイルを旧版で読む | 必要な設計 |
|---|---|---|---|
| IR JSON／作者JSON／Color Plan JSON | 旧schemaごとの意味・hashを維持 | 旧array上限、profile、unknown schemaで拒否 | 新しい要求量とschema／capabilityを明記。旧decoderも残す |
| DPV1..6 | 旧外側512KiB・展開8MiBの契約でdecode可能にする | 大きいpayloadはouter length／file／resolverで拒否 | 新しいmagic／versionまたは明示budget付きenvelope。旧writerを暗黙に拡張しない |
| TPB1/2／SPB／SPV | 旧Probe所有・receipt・hashを維持 | 内包DPVや2Probe上限で拒否 | 外側と内包のbudgetを協調。圧縮前の論理byte数も検査 |
| SceneDocument／LOD state | 旧semantic ID・schemaの読込を維持 | 旧scene件数・bytes・versionで拒否 | owner／incarnation／ObjectId衝突を再検査。配列順を不用意に変えない |
| Development checkpoint／wire | simulationとrendererの旧構造を維持 | 親の64MiB／66MiB等で拒否し得る | 新render closureを大きくした時、親のbase64／JSON膨張も見積もる。親だけ無条件増加しない |
| Cook／driver cache | 旧recipeはその検証器で読むかcache miss扱い | 新recipe／ABIは旧版で不適合 | cache keyに安全profile／ABI／compilerを含める。driver cacheはdevice UUID等を維持 |

現在のColor Plan readerはschema1..35（`V/ColorPipelineJson.cs:29`）、共通作者は別schema系列（`R/RenderAuthoringResources.cs:155`）。DPV versionはこれらと独立。`TPB`はProbeのowned archiveであり、テンソルバッファやGPU History Snapshotではない。`ShaderCookCacheSnapshot` もCook製品の所有copyで、GPU画素の保存ではない。

`V/PipelineSpirvPacking.cs:13` にも1MiB検査があり、pack／unpack時に同量のbyte配列を追加確保する。binary loaderだけ変更しても保存では拒否される。Vulkan自体のmodule入力はcodeSizeと整列・有効SPIR-V等の契約を持ち、ここで確認したエンジンの1MiB制作枠とは異なる。[VkShaderModuleCreateInfo](https://docs.vulkan.org/refpages/latest/refpages/source/VkShaderModuleCreateInfo.html)

ファイル内の多くのcount／lengthはInt32、filename長はUInt16（実検査は96byte）。128という値を変えるためだけにすべてのbit幅を変更する必要はない。ただしInt32に収まるから無制限にmallocしてよいわけではなく、乗算overflow、stream残量、展開byte総量、path traversal、enum／hash検査を割当前に行う。新形式を旧版が確実に拒否することは実装後の試験で確認し、現時点で検証済みとはしない。

### 5.4 SDK・Catalog・テストへの波及

公開 `const` はゲーム側に埋め込まれる可能性がある。const値だけ変更してエンジンDLLを差し替えても、既存ゲームが新値を使うとは限らない。新しい `RenderLimits`／`RenderBudgetPolicy` 相当の明示契約とcapabilitiesの取得APIを導入し、旧constは互換経路として扱う。名称は設計案で、今回APIを追加したわけではない。

`R/RenderingAuthoringCatalog.cs:22` のColorPlanSchemaVersion30と、実readerの35には既に差がある。Catalogの「histories4」「images8」「programLibrary8」「extended resources96」等の直書き（同:62,125,194,225,261）を、新device値や新schemaと混同しない表示へ改める。Catalogのschema番号だけ上げてもGPUが対応するわけではない。

| 影響群 | 上限・旧値に依存する代表ファイル／検査 | 実装後に確認する内容 |
|---|---|---|
| Graph | `src/Engine.Rendering.PipelineProbe/RenderInspection.cs:28`（32／64直書き）、`DeferredGraphBudgetChecks.cs:63,75` | 旧presetの拒否は維持、新presetは129資源を受理。完成Graphと撮影Graphの差を数える。cycle／未定義／use-after-release拒否 |
| History／Buffer／image | `DevelopmentColorPipelinePackageChecks.cs:160`、`ImageResourceChecks.cs:196`、`eng/fixtures/RenderResourceBudgetChecks.cs:55,145` | 4／6超・32Buffer超、両面計上、byte超過、展開上限、旧owner保持 |
| Compute再利用 | `V/ComputeReuseGpu.cs:126`、Webのcompute-reuse関連検査 | index0と32等のskip集合差、producer更新・warm再利用・失敗後generation保持 |
| Shader | `eng/verify-shader-authoring.ps1`、ShaderJson／Native inspection／package検査 | Native33、node4097、IR／Source／SPIR-V1MiB超が新予算内で通り、壊れたentry／型／NaN／byte超は拒否 |
| DPV／TPB | `eng/verify-development-color-pipeline.ps1`、`verify-development-deferred-pipeline.ps1`、`verify-development-probe-pipeline.ps1` | 25番目以降のShader、8MiB超、旧ファイル、新形式の旧版拒否、途中切断・展開爆弾・余剰byte |
| Live候補交換 | `src/Engine.GraphicsShowcase.Live/LiveCompilerChecks.cs`、`LiveCookProductReuseChecks.cs`、`LiveStructuralPreparationChecks.cs` | 予算拒否で暖まった旧Scene／History／GPU所有を保持し、失敗候補は回収 |
| VFX／旧Sample | `VfxBillboardTemporalChecks.cs:254`、`VfxCompositeChecks.cs:449` | 現在History上限を失敗誘発に使うfixtureを、新しい明示予算超過に置換。旧失敗を消すだけにしない |
| Scene／Material | SceneDocument／Mesh hash／Normal／Motion／Program Libraryの検査 | 通常Sceneが同じpayload／描画、固定capacityを超えるSceneでID・copy・culling整合 |
| target／SDK | `eng/verify-render-target-composition.ps1`、`verify-render-live.ps1`、WebGpu.Toolの`TargetBudgetProbe.cs` | GPU実値とoffline profileの区別、Sourceなし公開SDK、旧preset、実WebGPUのrequest後limits |

上記は実装時に使う代表確認の選定で、今回は実行していない。scriptはBuildを含む可能性があるため、調査のために呼んでいない。全Sample／全Runtimeの反復を今回の文書確認へ追加しない。

### 5.5 将来の再Build範囲

第1段階の実装では `Engine.Rendering`、`Engine.Rendering.Vulkan`、`Engine.Rendering.Live` と、それらを取り込むCLI／Live host／probe・配布DLLが変わる。schemaや共通作者変更は `Engine.Rendering.Live.Contracts` のリンク共有やWeb Cookのproject構成を確認し、WebGpu.Cook／WebGpu.Tool／ブラウザー生成物、SDK generator／テンプレートへも反映する。NativeAOT実行物には組込済みcodeがあるため再publishが必要。const利用ゲーム、変更ABIを使うgame moduleも再Buildが必要になる。

同じShader意味・生成Sourceを維持するmetadata枠の変更だけなら、既存全Shaderを無条件にCookし直す必要はない。Shader ABI／Source／layout／recipeが変わる場合は、該当Post／Material／GBuffer／Lighting製品の再Cookが必要。範囲はdependency keyで絞る。全旧画像を取り直すのではなく、既存の意味・所有・数値契約が変わった箇所だけ厳密比較する。

実装が別途承認された際は、ユーザー指定どおり `engine` 起点の短命ブランチから `--no-ff` で戻し、push後にengine worktreeでSDK公開する。これは将来工程の条件であり、今回の調査で実行していない。公開SDKを変えていないため `artifacts/engine-sdk/current.json` も変更しない。

## 6. LLM 制作の暴走を止める契約

件数枠の撤廃を、無制限に受理する処理へ置き換えない。作者・LLMと人間が同じ公開APIから次の情報を取得できるようにする。

- **準備前の見積もり**：宣言／IR／生成Source／SPIR-Vのbytes、graph資源・pass・edge、History両面、stage別descriptor、logical payload、旧新overlap。件数は傾向の警告値として表示する。
- **変更可能な予算**：CPU入力・展開・Cook一時量、Cook時間／キャンセル、GPU heap／staging／in-flight／disk cache。上限の由来は「GPU」「アプリ予算」「旧形式」「安全契約」を診断に含める。
- **受理は原子的**：Cookやdevice検査の失敗で旧owner／Historyを保持。候補が旧ownerを含む残予算に収まらなければ、失敗理由と必要量を返す。黙って低品質化・削除しない。
- **構造安全は維持**：所有者、資源寿命、read-before-write、循環、型・色空間、finite、ID／世代、byte長・hash・schema。LLMがfixtureやbudgetを成功するよう自動変更しない。
- **実行費用を別評価**：GPU時間、CPU準備、allocation、draw／dispatch、実行規模の警告をInspectへ。個々のGPU処理を安全に中断できるとは限らないため、極端なdispatch／workgroup／展開量をsubmit前に検査する。

警告だけで許すのは制作品質・性能の目安となる件数である。OOM、parser暴走、device limit違反、安全契約違反は明示した予算・契約で拒否する。

## 7. 段階案と作業量

1人で実装・代表確認・文書更新を行う概算人日。調査だけでは分からないAPI分岐・保存互換の失敗で増える。以下は実行許可済みの変更一覧ではない。

| 段階 | 内容と変更file | 代表確認・終了条件 | 目安 |
|---|---|---|---:|
| 第1段階A：能力と予算 | `V/ForwardDevice.cs`、`RenderDeviceCapabilities.cs`、`RenderTargetCompositionJson.cs`、`RenderResourceBudgetInspection.cs`。stage descriptor／UBO／画像／workgroup／heapの取得・明示予算・候補overlap | RTX／Intelの実値、offline値を偽装しても実device検査、予算超の旧owner保持、予算を重複加算しない | 2〜3人日 |
| 第1段階B：海を止める制作枠 | `R/RenderGraphContracts.cs`、`RenderAuthoringResources.cs`、`ShaderGraphBuilder*.cs`、`ShaderJson.cs`、`V/RenderImageResources.cs`、`ColorPipelineBuilder.cs`、`ColorPipelineJson.cs`、`GeneralPassBuilder.cs`、`ComputeReuseGpu.cs`、`RenderPipeline.cs`。Graph／Pass／Buffer／History／Native／nodesの固定制作枠を予算へ移す。resources8はdeviceで判定 | 129資源、65Pass、33作者Pass／Buffer、7History、Native33／node4097、33件reuseの境界。旧presetの振舞い維持・stack無制限使用なし | 3〜5人日 |
| 第1段階C：Shaderと保存の後段 | `V/SpirvAsset.cs`、`PostShaderPackage.cs`、`MaterialShaderPackage.cs`、`RenderGBufferPackage.cs`、`RenderGBufferLightingPackage.cs`、各Development*Closure、`StaticProbePipelineAsset.cs`、`ShaderCookPersistentCache.cs`、`ShaderDevelopmentCooker.cs`、`PipelineSpirvPacking.cs`、CLI読込入口。1MiBとslot24／8、8MiB展開の連鎖を解消 | 1MiB超の有効製品、25番目Shader、新closureと旧DPV／TPB、旧版の新形式拒否、圧縮爆弾／partial file拒否。byte予算が実際に割当前に効く | 4〜6人日 |
| 第1段階D：公開経路と統合 | Catalog／target検査／Live／SDK generator・公開例。海の旧構成と追加Texture＋独立Passを使う小さい代表条件 | 通常Graphと診断Graph、失敗時暖状態保持、終了回収、SourceなしSDK、NativeAOTの直接影響分、Webの共通入口互換。新しい画質や全frame60FPSは別受入 | 3〜4人日 |
| 第2段階：Scene・Material規模 | `R/MaterialProgramBinding.cs`／`MaterialBindingAuthoring.cs`／`MaterialShaderAuthoring.cs`／`RenderLighting.cs`／`ForwardContracts.cs`／`Texture2DAsset.cs`／`RenderMotionTable.cs`、Vulkanのpacking／descriptor／固定capacity、SceneDocument、Catalog | 固定UBO320／384等の新ABI、16超Uniform／4超Texture／8超Program／4096超Instance、TextureとMeshの実device・予算、旧encoding保持 | 8〜15人日 |
| 第3段階：大規模化の実用性 | Graph compiler計算量、transient lifetime／再利用、queue・streaming、Probe／SSGI／粒子のalgorithm、WebGPU実limit交渉 | 大規模代表SceneのCPU／GPU／memory。予算超時の回復、時間品質。複数view・非同期queueは別設計と明示 | 15〜30人日以上 |

**第1段階は合計12〜18人日（1人で約3〜4週）が目安。** 最初に件数constを倍増して「Unity相当完了」にする工程は設けない。海で既に壁になったGraph、Shader容量、History、Buffer、Nativeを第1段階に集め、Material全般・一般streaming等は後へ分ける。第1段階で1本のShader資源数8を超える例を使うなら、ABIごとのdevice検査が整った対応stageに限る。未対応stage／targetを黙って許可しない。

最小のGPU確認は、Windowsの海の代表構成で既存資源・Historyを保った追加Texture／Passを通すこと、旧新の全allocationを観測すること、候補拒否後に旧描画へ戻り全回収すること。Shader容量緩和後は同条件でCook時間・GPU stage・CPU準備・ピークメモリを短く比較する。rollerの旧洗い波同値を再び要件にする場合は保存済み6tileの全bit基準を維持する。絵の受理は別途近遠と時間品質で行う。

## 8. 主なリスクと未確認事項

| リスク／未確認 | 現在分かること | 次工程で解消する最小確認 |
|---|---|---|
| Graph件数だけ変えると後段で拒否 | author／JSON／complete graph／closure／cache／CLIに別検査がある | 境界ごとに1例を通し、拒否を発生させる全層を検査 |
| 32bit reuse／stack枯渇 | Sourceから依存を確認 | 33件以上の異なるskip集合・大Graphのquery配列 |
| GPUの大きいdescriptor値でOOM | 上限値は確保成功を保証しない | 実allocation／候補overlap／budget変動、旧owner保持 |
| Shader肥大によるCook遅延・GPU timeout | rollerで既に1MiB近辺と重いstage | 最小の容量超えfixtureと代表海でCook・実行時間。既存fence timeoutは無断延長しない |
| 保存互換・base64膨張 | DPV／TPB／checkpoint／wireが入れ子 | 新形式の旧版拒否、親の保存を含むroundtrip、壊れたlength・途中切断 |
| Unity版による差 | 文書は6000.0／6000.3、公開Sourceはmaster | 実装前に対象Unity／URP／HDRP package版を固定。masterの16bit表現を全版に一般化しない |
| WebGPU／他Target | Vulkanの実値は取れた。実ブラウザーのdevice limitsは今回新取得していない | Web対応を変える段階でadapterとrequestDevice後の両値を取得。Vulkan数値を流用しない |
| 実行機能と品質の同等性 | 小規模制限の分離は妥当。Unity全機能／品質／60FPSの同等性は未確認 | 個別代表課題の機能・画質・時間品質・性能を別判定 |
| 機能固有の数値範囲 | 本書は規模・容量・構造を棚卸し。露出や波高など全物理量の許容範囲の妥当性監査はしていない | 対象効果を改良する工程で、その意味・finite・保存と一緒に確認 |

今回の検証はSource・spec・plans・commit履歴の照合、Vulkan情報取得、日本語文書の参照・差分確認に限る。Build／実GPU描画／互換roundtrip／性能・画質試験を実行済みとはしない。

## 付録：描画上限を定義する定数の索引

以下は対象Sourceの `const`／`readonly` 宣言から、名称に Maximum／Limit／Budget／Capacity を持つ行を抽出した詳細索引。本文の表はこれに加え、関数返値のprofile上限、literal検査、固定配列、wire／Snapshot、CatalogとWebの検査を扱う。宣言式の値が別定数参照の場合は本文の値を参照する。索引は実行時測定ではない。

各行の分類・根拠・GPU／Unity対応・主要依存は本文4節の該当群を継承する。同じ行に複数定数がある場合は列挙式をそのまま示す。根拠が本文で明記されない個別数値の選定理由は不明。stride／byte layoutとサンプル専用値は制作規模の許可上限に混同しない。

抽出した定義は147行。同fileの参照行は検査・計算・表示を含むため、拒否を行う主要箇所は本文も参照する。

| 定義場所 | 現行の宣言式 | 同file内の主な参照 |
|---|---|---|
| `src/Engine.Rendering/AtmosphereRuntimeController.cs:48` | `public const long MaximumPayloadBytes = 1024 * 1024;` | 同file:56 |
| `src/Engine.Rendering/AtmosphereShader.cs:150` | `public const int MaximumSteps = 16;` | 同file:254 |
| `src/Engine.Rendering/AtmosphereShader.cs:152` | `public const float MaximumLocalDistanceMetres = 10_000f;` | 同file:54 |
| `src/Engine.Rendering/AtmosphereSolarDiscSettings.cs:8` | `public const float MaximumAngularDiameterDegrees = 2f * .1f * 180f / MathF.PI;` | 同file:30 |
| `src/Engine.Rendering/CloudTemporalShader.cs:8` | `public const float MaximumHistoryWeight = .95f;` | 同file:15 |
| `src/Engine.Rendering/EnvironmentLighting.cs:9` | `public const int MaximumSamples=256;` | 同file:27,36 |
| `src/Engine.Rendering/ForwardReloadContracts.cs:30` | `public const int MaximumPayloadBytes=1024*1024;` | 同file:43,47 |
| `src/Engine.Rendering/MaterialProgramBinding.cs:8` | `public const int MaximumUniforms=16,MaximumTextures=4,UniformBytes=320;` | 同file:30 |
| `src/Engine.Rendering/MaterialProgramBinding.cs:9` | `public const int MaximumFields=4,FieldUniformBytes=384;` | 同file:30 |
| `src/Engine.Rendering/PackedTemporalSurfaceHistory.cs:15` | `public const int MaximumPackedNormal = 16777215;` | 同file:174 |
| `src/Engine.Rendering/ReflectionGgxFilter.cs:10` | `public const int MaximumGgxSamples = 16;` | 本文の同群・partial経路を参照 |
| `src/Engine.Rendering/RenderAuthoringCube.cs:23` | `public const int MaximumCubes = 4;` | 同file:29 |
| `src/Engine.Rendering/RenderAuthoringLayer.cs:70` | `public const int MaximumLayers = 1;` | 同file:77 |
| `src/Engine.Rendering/RenderAuthoringMaterials.cs:43` | `public const int MaximumMaterialPrograms = 8, MaximumMaterialInputs = 32;` | 同file:55,67 |
| `src/Engine.Rendering/RenderAuthoringPlan.cs:114` | `public const int MaximumPasses = 16;` | 同file:275 |
| `src/Engine.Rendering/RenderAuthoringPlan.cs:115` | `public const int MaximumRequiredFeatures = 64;` | 同file:132,272 |
| `src/Engine.Rendering/RenderAuthoringPlan.cs:217` | `public const int MaximumBytes = 8 * 1024 * 1024;` | 同file:105,257 |
| `src/Engine.Rendering/RenderAuthoringResources.cs:17` | `public const int MaximumRenderLevel = 11;` | 同file:31 |
| `src/Engine.Rendering/RenderAuthoringResources.cs:169` | `public const int MaximumExtendedPasses = 24;` | 同file:185 |
| `src/Engine.Rendering/RenderAuthoringResources.cs:171` | `public const int MaximumCompositionPasses = 32;` | 同file:185 |
| `src/Engine.Rendering/RenderAuthoringResources.cs:172` | `public const int MaximumBuffers = 16;` | 同file:201 |
| `src/Engine.Rendering/RenderAuthoringResources.cs:173` | `public const int MaximumExtendedBuffers = 24;` | 同file:201 |
| `src/Engine.Rendering/RenderAuthoringResources.cs:174` | `public const int MaximumHistories = 4;` | 同file:336 |
| `src/Engine.Rendering/RenderAuthoringResources.cs:175` | `public const int MaximumGeometryInputs = 16;` | 同file:415 |
| `src/Engine.Rendering/RenderAuthoringResources.cs:176` | `public const long DefaultStorageBufferBudget = 64L * 1024 * 1024;` | 同file:156,179 |
| `src/Engine.Rendering/RenderAuthoringResources.cs:177` | `public const long MaximumStorageBufferBudget = 256L * 1024 * 1024;` | 同file:188 |
| `src/Engine.Rendering/RenderAuthoringShadow.cs:26` | `public const int MaximumShadows = RenderDirectionalShadow.MaximumMaps;` | 同file:33 |
| `src/Engine.Rendering/RenderAuthoringShadow.cs:60` | `public const float MaximumEnvelope = float.MaxValue / 64;` | 同file:83 |
| `src/Engine.Rendering/RenderAuthoringTextures.cs:19` | `public const int MaximumTextures=32;` | 同file:24,47 |
| `src/Engine.Rendering/RenderDirectionalShadow.cs:10` | `public const int MaximumMaps=1,MinimumSize=16,MaximumSize=2048,ParameterBytes=80;` | 同file:34 |
| `src/Engine.Rendering/RenderFeatureInputs.cs:30` | `public const int MaximumInputs = 32;` | 同file:48 |
| `src/Engine.Rendering/RenderFieldLayout.cs:12` | `public const int MaximumKnots = 16;` | 同file:21 |
| `src/Engine.Rendering/RenderGBufferLayout.cs:47` | `public const int MaximumAttachments = 8;` | 同file:66,162 |
| `src/Engine.Rendering/RenderGrassPerformance.cs:8` | `public const int ShadowIndexLimit=192;` | 同file:10 |
| `src/Engine.Rendering/RenderingAuthoringDiagnostics.cs:17` | `public const int MaximumPathEntries = 16;` | 同file:59 |
| `src/Engine.Rendering/RenderLighting.cs:68` | `public const int MaximumLights=16,LightBufferBytes=1040;` | 同file:77,78 |
| `src/Engine.Rendering/RenderMeshContentHasher.cs:11` | `public const int MaximumBytes = 65536 * 32 + 196608 * 4;` | 同file:12 |
| `src/Engine.Rendering/RenderMeshContentHasher.cs:12` | `public const int MaximumRetainedBytes = MaximumBytes * 2;` | 本文の同群・partial経路を参照 |
| `src/Engine.Rendering/RenderMeshNormalGenerator.cs:11` | `public const int MaximumRetainedBytes = 196608 * 4 + 65536 * 12;` | 本文の同群・partial経路を参照 |
| `src/Engine.Rendering/RenderMotionTable.cs:99` | `public const int HeaderFloatCount=44,ObjectFloatCount=20,MaximumObjects=4096;` | 同file:100,127 |
| `src/Engine.Rendering/RenderMotionTable.cs:100` | `public const int MaximumFloatCount=HeaderFloatCount+MaximumObjects*ObjectFloatCount;` | 本文の同群・partial経路を参照 |
| `src/Engine.Rendering/RenderSceneBuilder.cs:107` | `const double limit=(double)float.MaxValue/32d;` | 同file:109,110 |
| `src/Engine.Rendering/RenderSceneDocument.cs:15` | `public const int MaximumInstanceCapacity = 4096;` | 同file:153 |
| `src/Engine.Rendering/RenderSceneDocument.cs:16` | `public const long MaximumOwnedBytes = 64L * 1024 * 1024;` | 同file:43,48 |
| `src/Engine.Rendering/RenderSceneDocument.cs:17` | `public const int MaximumJsonUtf8Bytes = 128 * 1024 * 1024;` | 同file:65 |
| `src/Engine.Rendering/RenderShadowCascades.cs:11` | `public const int MaximumCascades=4,CascadeParameterBytes=384;` | 同file:22,53 |
| `src/Engine.Rendering/RenderTargetSupport.cs:89` | `public const int WebGpuStorageBufferLimit = 8;` | 同file:417,423 |
| `src/Engine.Rendering/RenderTargetSupport.cs:90` | `public const int MaximumDiagnostics = 256;` | 同file:181,490 |
| `src/Engine.Rendering/ScreenDepthHierarchy.cs:8` | `public const int MaximumDimension=512;` | 同file:25 |
| `src/Engine.Rendering/ScreenDepthHierarchy.cs:36` | `public const int MaximumRenderLevel=11;` | 同file:93,106 |
| `src/Engine.Rendering/ScreenGiMeshScene.cs:62` | `public const int MaximumTriangles=96;` | 同file:18,19 |
| `src/Engine.Rendering/ScreenSpaceEffects.cs:8` | `public const int MaximumSamples=32;` | 同file:19 |
| `src/Engine.Rendering/ScreenSpaceEffects.cs:63` | `public const int MaximumSteps=64;` | 同file:69 |
| `src/Engine.Rendering/ShaderConditionalRegions.cs:6` | `public const int MaximumConditionalDepth = 16;` | 同file:15,71 |
| `src/Engine.Rendering/ShaderFoldRanges.cs:5` | `public const int MaximumFoldCount = 2048;` | 同file:18 |
| `src/Engine.Rendering/ShaderGraphBuilder.Components.cs:5` | `public const int MaximumComponentInvocations = 128;` | 同file:16 |
| `src/Engine.Rendering/ShaderGraphBuilder.cs:9` | `public const int MaximumNodes = 4096;` | 同file:322 |
| `src/Engine.Rendering/ShaderGraphBuilder.cs:10` | `public const int MaximumParameters = 64;` | 同file:172 |
| `src/Engine.Rendering/ShaderGraphBuilder.cs:11` | `public const int MaximumNativeFunctions = 32;` | 同file:40,253 |
| `src/Engine.Rendering/ShaderGraphBuilder.cs:12` | `public const int MaximumResources = 8;` | 同file:122 |
| `src/Engine.Rendering/ShaderNativeInspection.cs:14` | `public const int MaximumNativeExpressionCharacters = 4096;` | 同file:28,30 |
| `src/Engine.Rendering/ShaderNativeInspection.cs:15` | `public const int MaximumNativeOpeningParentheses = 64;` | 同file:28,30 |
| `src/Engine.Rendering/ShaderNativeInspection.cs:16` | `public const int MaximumNativeParameters = 16;` | 同file:29,31 |
| `src/Engine.Rendering/TemporalAntiAliasing.cs:12` | `public const float MaximumHistoryWeight=.95f;` | 本文の同群・partial経路を参照 |
| `src/Engine.Rendering/TemporalScreenSpaceEffects.cs:29` | `public const float MaximumHistoryWeight=.95f;` | 本文の同群・partial経路を参照 |
| `src/Engine.Rendering/TerrainHeightfield.cs:10` | `public const int MaximumResolution=129;` | 同file:20,75 |
| `src/Engine.Rendering/TextureCubeAsset.cs:39` | `public const int MaximumSize=64;` | 同file:48,74 |
| `src/Engine.Rendering/TextureCubeAsset.cs:111` | `public const int MaximumBytes=1024*1024;` | 同file:114,123 |
| `src/Engine.Rendering/UiCanvas.cs:62` | `public const int MaximumQuads = 512;` | 同file:53,88 |
| `src/Engine.Rendering/UiCanvas.cs:63` | `public const int MaximumTextures = 32;` | 同file:53,88 |
| `src/Engine.Rendering/VolumeFogShader.cs:34` | `public const int MaximumSteps = 16;` | 同file:177 |
| `src/Engine.Rendering/VolumeFogShader.cs:35` | `public const float MaximumDistance = 1_000_000f;` | 本文の同群・partial経路を参照 |
| `src/Engine.Rendering/VolumetricCloudLightingLutShader.cs:9` | `public const long MaximumLogicalBytes = 128 * 1024;` | 同file:24 |
| `src/Engine.Rendering/VolumetricCloudShader.cs:63` | `public const int MinimumSteps = 8, MaximumSteps = 32, SunSteps = 4;` | 本文の同群・partial経路を参照 |
| `src/Engine.Rendering.Vulkan/AtmospherePipelineAsset.cs:15` | `public const int MaximumBytes = DevelopmentPipelinePackage.MaximumBytes;` | 同file:51,61 |
| `src/Engine.Rendering.Vulkan/DevelopmentColorPipelineClosure.cs:11` | `private const int MaximumColorFiles=176;` | 同file:44,66 |
| `src/Engine.Rendering.Vulkan/DevelopmentDeferredPipelineCapacity.cs:24` | `public const int MaximumDeferredCapacityDuplicateCandidates = 20;` | 同file:91 |
| `src/Engine.Rendering.Vulkan/DevelopmentMaterialProgramClosure.cs:11` | `public const int MaximumExpandedBytes=8*1024*1024;` | 同file:38,60 |
| `src/Engine.Rendering.Vulkan/DevelopmentPipelinePackage.cs:11` | `public const int MaximumBytes=524288;` | 同file:89,108 |
| `src/Engine.Rendering.Vulkan/DriverPipelineCache.cs:16` | `private const int MaximumDriverCacheBytes = 64 * 1024 * 1024;` | 同file:57,96 |
| `src/Engine.Rendering.Vulkan/DynamicProbeBackgroundUpdate.cs:17` | `public const int MaximumWorkers = 1;` | 本文の同群・partial経路を参照 |
| `src/Engine.Rendering.Vulkan/DynamicProbeCaptureContext.cs:25` | `public const int MaximumRetirementReceipts = 16;` | 同file:189 |
| `src/Engine.Rendering.Vulkan/DynamicProbeUpdateJob.cs:55` | `public const long MaximumStagingPayloadBytes = 256L * 1024 * 1024;` | 同file:89,90 |
| `src/Engine.Rendering.Vulkan/DynamicProbeUpdateQueue.cs:14` | `public const int MaximumProbeIdentities = 4096;` | 同file:39 |
| `src/Engine.Rendering.Vulkan/GeneralPassBuilder.cs:16` | `public const int MaximumRenderLevel=11;` | 同file:44 |
| `src/Engine.Rendering.Vulkan/GeneralPassBuilder.cs:70` | `public const long DefaultStorageBufferBudget=64L*1024*1024;` | 同file:72 |
| `src/Engine.Rendering.Vulkan/GeneralPassBuilder.cs:71` | `public const long MaximumStorageBufferBudget=256L*1024*1024;` | 同file:77 |
| `src/Engine.Rendering.Vulkan/GpuBillboardParticleAuthoring.cs:12` | `public const int MaximumSortedCapacity=128;` | 同file:47 |
| `src/Engine.Rendering.Vulkan/GpuParticleEffectController.cs:16` | `public const int MaximumEmitters=3,MaximumSections=8,MaximumCapacity=128;` | 同file:29,30 |
| `src/Engine.Rendering.Vulkan/GpuParticleEffectController.cs:169` | `public const int MaximumBytes=ForwardReloadPayload.MaximumPayloadBytes;` | 同file:203,207 |
| `src/Engine.Rendering.Vulkan/GpuParticleEmitterAuthoring.cs:9` | `public const int MaximumSections=16,MaximumOrdinal=16777215;` | 同file:89,153 |
| `src/Engine.Rendering.Vulkan/LensPsfAuthoring.cs:33` | `public const int MaximumTaps = 64, MaximumRadius = 32;` | 同file:44,45 |
| `src/Engine.Rendering.Vulkan/MaterialProgramLibrary.cs:7` | `public const int MaximumPrograms=8,MaximumMaterials=128;` | 同file:17 |
| `src/Engine.Rendering.Vulkan/OceanFftSpectrumAuthoring.cs:79` | `const double relativeTolerance = 0.00002, maximumAmplitude = 100;` | 同file:63,75 |
| `src/Engine.Rendering.Vulkan/OceanInteractionAuthoring.cs:104` | `public const int MaximumEvents = 8;` | 同file:119,204 |
| `src/Engine.Rendering.Vulkan/OceanWaveAuthoring.cs:133` | `public const int MaximumWaves = 8;` | 同file:157 |
| `src/Engine.Rendering.Vulkan/OceanWaveAuthoring.cs:134` | `public const float MaximumTimeSeconds = 86400f;` | 同file:141 |
| `src/Engine.Rendering.Vulkan/OceanWaveAuthoring.cs:135` | `public const float MaximumHorizontalSlope = .8f;` | 同file:175 |
| `src/Engine.Rendering.Vulkan/OceanWaveAuthoring.cs:136` | `public const float MaximumVerticalSlope = 4f;` | 同file:175 |
| `src/Engine.Rendering.Vulkan/RenderColorFeatureStack.cs:114` | `public const int MaximumFeatures = 16;` | 同file:131 |
| `src/Engine.Rendering.Vulkan/RenderDeferredLayers.cs:40` | `public const int MaximumLayers = 1;` | 本文の同群・partial経路を参照 |
| `src/Engine.Rendering.Vulkan/RenderDeferredLightingOutput.cs:8` | `public const int MaximumOutputs = 4;` | 本文の同群・partial経路を参照 |
| `src/Engine.Rendering.Vulkan/RenderDeferredPipelineDefinition.cs:9` | `public const long DefaultMemoryBudget = 64L * 1024 * 1024;` | 同file:30 |
| `src/Engine.Rendering.Vulkan/RenderDeferredPipelineDefinition.cs:10` | `public const long MaximumMemoryBudget = 256L * 1024 * 1024;` | 同file:37 |
| `src/Engine.Rendering.Vulkan/RenderGpuUploadStaging.cs:20` | `internal const int MaximumFrameBytes = 64 * 1024 * 1024;` | 同file:47,59 |
| `src/Engine.Rendering.Vulkan/RenderLineAuthoring.cs:49` | `public const int MaximumPoints = 1024;` | 同file:77 |
| `src/Engine.Rendering.Vulkan/RenderLineAuthoring.cs:50` | `public const int MaximumKeys = 8;` | 同file:346 |
| `src/Engine.Rendering.Vulkan/RenderMaterialHashCache.cs:24` | `internal const int MaximumEntries=128;` | 同file:56 |
| `src/Engine.Rendering.Vulkan/RenderOwnedMeshCopyCache.cs:18` | `internal const int MaximumMeshes = 128;` | 同file:21,47 |
| `src/Engine.Rendering.Vulkan/ShaderCookDependencyReceipt.cs:18` | `public const int MaximumDependencyEntries = 32;` | 同file:45 |
| `src/Engine.Rendering.Vulkan/ShaderCookDependencyReceipt.cs:19` | `public const long MaximumDependencyPayloadBytes = 4 * 1024 * 1024;` | 同file:46 |
| `src/Engine.Rendering.Vulkan/ShaderCookPersistentCache.cs:104` | `internal const int MaximumPersistentEntries = 256;` | 同file:185,186 |
| `src/Engine.Rendering.Vulkan/ShaderCookPersistentCache.cs:105` | `internal const long MaximumPersistentBytes = 256L * 1024 * 1024;` | 同file:197 |
| `src/Engine.Rendering.Vulkan/ShaderCookPersistentCache.cs:106` | `private const int MaximumFiles = 64;` | 同file:158,170 |
| `src/Engine.Rendering.Vulkan/ShaderCookPersistentCache.cs:107` | `private const int MaximumFileBytes = 1048576;` | 同file:162,177 |
| `src/Engine.Rendering.Vulkan/ShaderCookPersistentCache.cs:108` | `private const long MaximumEntryBytes = 32L * 1024 * 1024;` | 同file:164,180 |
| `src/Engine.Rendering.Vulkan/ShaderDevelopmentCooker.cs:17` | `public const int MaximumEntries = 32;` | 同file:137 |
| `src/Engine.Rendering.Vulkan/ShaderDevelopmentCooker.cs:18` | `public const long MaximumCacheBytes = 64 * 1024 * 1024;` | 同file:141 |
| `src/Engine.Rendering.Vulkan/StaticProbeAsset.cs:39` | `public const int MaximumBytes = 1024 * 1024;` | 同file:83,276 |
| `src/Engine.Rendering.Vulkan/StaticProbePipelineAsset.cs:31` | `public const int MaximumBytes = 512 * 1024;` | 同file:69,121 |
| `src/Engine.Rendering.Vulkan/StaticProbePipelineAsset.cs:32` | `public const int MaximumProbes = 2;` | 同file:70,84 |
| `src/Engine.Rendering.Vulkan/StaticProbePipelineAsset.cs:33` | `public const int MaximumBindings = MaterialProgramLibrary.MaximumMaterials * MaterialProgramBinding.MaximumTextures + MaterialProgramBinding.MaximumTextures * (1 + RenderDeferredLightingOutput.MaximumOutputs);` | 同file:71,142 |
| `src/Engine.Rendering.Vulkan/StaticProbeReflectionPlacement.cs:42` | `public const int MaximumQueries = 256;` | 同file:50,52 |
| `src/Engine.Rendering.Vulkan/StaticProbeReflectionPlacement.cs:43` | `public const int MaximumCandidates = 8;` | 同file:51,53 |
| `src/Engine.Rendering.Vulkan/StaticProbeVisibilityAsset.cs:22` | `public const int MaximumBytes = 512 * 1024;` | 同file:64,126 |
| `src/Engine.Rendering.Vulkan/WaterCausticsAuthoring.cs:60` | `public const float MaximumWorldCoordinate = 1000000f;` | 同file:221,225 |
| `src/Engine.Rendering.Vulkan/WaterCausticsAuthoring.cs:61` | `public const float MaximumWorldFootprint = 100000f;` | 同file:250,268 |
| `src/Engine.Rendering.Vulkan/WaterCoastMaterialDeformationAuthoring.cs:11` | `public const float MaximumAllowedGradient = 16;` | 同file:21 |
| `src/Engine.Rendering.Vulkan/WaterCoastMaterialDeformationAuthoring.cs:12` | `public const float MaximumAllowedStretch = 16;` | 同file:22 |
| `src/Engine.Rendering.Vulkan/WaterFilmAuthoring.cs:28` | `public const float MaximumAbsoluteHeight = 1000000, MaximumAbsoluteGradient = 10000;` | 同file:75,86 |
| `src/Engine.Rendering.Vulkan/WaterFoamAuthoring.cs:12` | `public const int MaximumResolution = 256;` | 同file:34 |
| `src/Engine.Rendering.Vulkan/WaterFoamDetailAuthoring.cs:137` | `public const float MaximumWorldCoordinate = 1000000, MaximumTimeSeconds = 1000000, MaximumWorldFootprint = 100000;` | 同file:221,224 |
| `src/Engine.Rendering.Vulkan/WaterSurfaceSharedShading.cs:20` | `public const float MaximumFootprint = 10000;` | 本文の同群・partial経路を参照 |
| `src/Engine.Rendering.Vulkan/WorldBathymetryAuthoring.cs:51` | `public const int MaximumResolution = 256, HeaderBytes = 60, MaximumBytes = HeaderBytes + MaximumResolution * MaximumResolution * 4;` | 同file:66,84 |
| `src/Engine.Rendering.Vulkan/WorldBathymetryAuthoring.cs:52` | `public const float MaximumDepth = 100000;` | 同file:69,286 |
| `src/Engine.Rendering.Vulkan/WorldTerrainHeightAuthoring.cs:35` | `public const int MaximumResolution = 129, HeaderBytes = 32, MaximumBytes = HeaderBytes + MaximumResolution * MaximumResolution * 4;` | 同file:36,59 |
| `src/Engine.Rendering.Vulkan/WorldTerrainHeightAuthoring.cs:37` | `public const float MaximumAbsoluteHeight = 100000;` | 同file:62 |
| `src/Engine.Rendering.Live/RenderLiveCompiler.cs:21` | `public const int MaximumSourceFiles = 32;` | 同file:57 |
| `src/Engine.Rendering.Live/RenderLiveCompiler.cs:22` | `public const int MaximumSourceBytes = 1024 * 1024;` | 同file:23,204 |
| `src/Engine.Rendering.Live/RenderLiveCompiler.cs:23` | `public const int MaximumTotalSourceBytes = 16 * MaximumSourceBytes;` | 同file:97 |
| `src/Engine.Rendering.Live/RenderLiveCompiler.ModuleLoading.cs:11` | `public const int MaximumSharedAssemblyEntries = 256;` | 同file:35 |
| `src/Engine.Rendering.WebGpu.Cook/WebGpuImageFilterTiling.cs:13` | `public const int MaximumRadius = 10;` | 同file:118 |
| `src/Engine.Rendering.WebGpu.Cook/WebGpuImageFilterTiling.cs:14` | `private const int WorkgroupWidth = 8, MinimumSamples = 8, MaximumSharedBytes = 16384;` | 同file:55 |
| `src/Engine.Rendering.WebGpu.Cook/WebGpuRenderAuthoring.cs:32` | `public const int MaximumManifestBytes = RenderAuthoringPlanJson.MaximumBytes;` | 同file:224 |
| `src/Engine.Rendering.WebGpu.Cook/WebGpuRenderAuthoring.cs:33` | `public const int MaximumCompositionManifestBytes = 32 * 1024 * 1024;` | 同file:224 |
| `src/Engine.Rendering.WebGpu.Cook/WebGpuRenderAuthoring.cs:34` | `public const long TransactionOwnedByteBudget = 256L * 1024 * 1024;` | 同file:279 |
| `src/Engine.Rendering.WebGpu.Cook/WebGpuZeroIntervalReuse.cs:20` | `private const int MaximumDomains = 8;` | 同file:123 |
