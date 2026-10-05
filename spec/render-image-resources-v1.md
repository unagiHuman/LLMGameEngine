# 公開Image・資源寿命・拡張Profile v1

2026-10-05。最新制作ロードマップ10.14の公開資源基盤と、その後続の寿命共有の契約。標準C#の同じPass／Resource契約へ接続し、効果専用のSample分岐を追加しない。実行結果は進捗資料へ分け、この文書だけでGPU確認や性能改善を受入済みとしない。

- `ColorPipelineBuilder.Image(id, buffer, format, semantic)` は、作者のfloat4 Compute結果からR32／RG32／RGBA32 float ImageをGPU内で生成する。R32はx、RG32はxy、RGBA32はxyzwをbit同値で格納する。欠ける成分はVulkanのtexture読取契約（0、alpha 1）となる。暗黙の量子化・色変換はない。
- `ColorSampleBinding.Image` を既存の型付きTexture2Dへ接続する。同一Builder、producer順、extent、色／数値semantic、実Deviceのformat／filter能力を検査する。初回は1 mip／2D／同frame／独立またはrender-relative extent。未対応の形式・Stageは拒否する。
- 初回のsemanticは数値`None`または`LinearColor`。sRGB float Imageは入口で`RENDER_IMAGE_SRGB_UNSUPPORTED`を返し、色変換を推測しない。
- 数値Bufferの寿命は既定`Retained`。`FrameTransient`を明示した出力はframe後の公開Read対象にならず、`ReadPipelineTensor`は`PIPELINE_RESOURCE_TRANSIENT`で拒否する。History source／final出力とImage自身は保持する。候補検査から一時出力を除外するという意味ではない。
- [一時Bufferの実メモリ共有](render-transient-reuse-v1.md)では、同じbyte数の`FrameTransient`だけを、通常Capture／完全診断／GPU-onlyの3 Graphすべてで使用区間が非重複の場合に同じnative Bufferへ接続する。初期確保も共有slot単位で行い、descriptor作成前に接続を確定する。上書き前の全float有限性を各producer直後にGPUで検査し、候補境界で保持した16byteの結果を確認する。通常Drawはこの結果や画像をCPUへ転送しない。`ReadPipelineImage`は従来どおり元channel数の独立CPU配列を返す。
- `RenderResourceProfile.Extended` は明示した時だけPass24／Buffer24、合計Pass＋History32、Graph資源96／Pass48を許可する。既存Profileの16／16／17／64／32を維持する。Storageの作者予算、DPV512KiB／wire4MiBは緩めない。容量超過は具体的に拒否する。
- Plan schema11はImage／資源寿命／Profileを所有保存する。寿命共有を行う新しいowned製品は固定finite validatorも所有する。validatorを持たない従来のowned製品は各Bufferの物理保持と従来の候補検査を維持し、再保存／Target再Compileで外部Shaderを要求しない。古いPlanは旧canonicalと既定保持を維持する。GPU Image pixelsやHistory pixelsは保存せず、復元Rendererはcold生成する。再Compile、失敗候補保持、要求時Inspectを同じ境界へ接続する。
- 新資源を持つColor-only保存は、完全な旧Color closureをlossless Brotliで包むDPV6を使う。wireは512KiB以内、展開は既存compressed closureと同じ8MiB以内、file／参照／SPIR-Vの検査を維持する。旧DPV2のbyte表現は変更しない。logical payload versionはColorの2で、physical encodingと区別する。

今回の主要確認は、Runtime間の座標入力の一致、同品質scalar／vector samplingの実GPU値比較と代表時間、Image形式別の実GPU値・所有保存・cold再生成、transient取得拒否と正常回収、拡張ProfileのFog／Cascade／Probe構成である。全UE品質、動的／多bounce GI、froxel／Temporal Fog、長期60、他Targetの認証は別工程。

```csharp
var resources = composer.Resources;
resources.UseResourceProfile(RenderResourceProfile.Extended); // 宣言より先
var data = resources.StorageBuffer("density", RenderBufferExtent.Render);
composer.Compute("density", data, densityDefinition); // 作者の型付きfloat4 Compute
var image = resources.Image("density", data, RenderImageFormat.R32Float);
var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
var value = shader.Graph.Sample(shader.Image("density", image),
    shader.Graph.Input<ShaderFloat2>("uv"), shader.Graph.Constant(0f));
// valueは(x,0,0,1)。この式を次の公開Computeへ接続する。
```

API探索は`eng/engine.ps1 shader catalog --id resource.image`。Planの`InspectImages`／`InspectBuffers`とowned `render pipeline inspect`／`inspect-deferred`からformat／寿命／Profileを取得する。実Rendererの`InspectTransientBufferReuse()`は共有slot、native Buffer handle、使用区間と実割当削減量を返す。offline Inspectの対応能力の表示と、ある実Rendererで共有が成立した証拠を区別する。日常の主要確認は`eng/verify-render-resources.ps1`へbuilt probeとfixed Shader directoryを渡す。`-Scope Image`でImageだけ、`-Scope Environment -Present`で統合構成と短時間の1080p実Presentを確認する。

影付きFog、Shadowを含むProbe Capture、少channel演算ABI／Guide copy削減、Consoleの新Image統合、長期60FPSと他Targetは次工程の残務として維持する。
