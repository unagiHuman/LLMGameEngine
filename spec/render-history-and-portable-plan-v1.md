# 前フレーム色Historyと描画Planの所有保存 v1

2026-10-04。「次をよろしく」「よろしく」による公開描画APIの継続。長期設計§8.2のHistory/資源寿命とUE対応表D6の基礎を対象にする。これはTAA/GI/反射の完成仕様ではない。

## 公開契約

`ColorPipelineBuilder.History(id, space, initial)`で前フレーム専用の色資源を宣言する。LinearColor/SrgbColor、有限RGBA、最大4個。同一Builderの`ColorSampleBinding.History(handle, filter, address)`を、Shaderの型付き`ColorBuffer`へ束縛する。RGBA32f、Render extent、明示LOD=0の既存Sampling契約を使う。

```csharp
var shader = new ShaderGraphBuilder();
var previous = shader.Sample(shader.ColorBuffer("previous"),
    shader.Input<ShaderFloat2>("uv"), shader.Constant(0f));
var current = shader.Input<ShaderFloat4>("color", ShaderSemantic.LinearColor);
var ir = shader.Build("trail", shader.Lerp(current, previous,
    shader.Uniform<ShaderFloat>("weight")));
// irを既存shader color buildでCookし、PostShaderPackageを読み込む。
var builder = new ColorPipelineBuilder();
var history = builder.History("trail");
var blend = builder.Shader("blend", builder.SceneColor, package,
    new Dictionary<string,float[]> {{"weight", [.5f]}},
    samples: new Dictionary<string,ColorSampleBinding> {
        {"previous", ColorSampleBinding.History(history)} });
builder.StoreHistory(history, blend);
var plan = builder.Build(builder.ToneMap("encode", blend));
```

各HistoryはStoreをちょうど一度宣言し、同じ色空間のSceneまたはPass出力を指定する。同frameの依存循環とは別に、前回の完了frameを読む。所有者違反、Store不足/重複、色空間違反をNative作成前に拒否する。32Pass/64resourceに収まるようNeuralの予約を含めて合算し、過大Planは`COLOR_HISTORY_GRAPH_BUDGET`を返す。現在は色Pass最大16、Texture最大14。

## GPU寿命とReset

各Renderer/HistoryにDEVICE_LOCALのread/write二重bufferを所有する。前回write→今回Compute read、再利用するpendingのCompute read→Transfer write、Store元のCompute write→Transfer readをGraphへ載せ、`vkCmdCopyBuffer`で保存する。完了Fence後だけswapし、次frame前にdescriptorを束縛し直す。通常frameでHistoryのCPU転送/Native作成は行わない。

初回と`ResetColorHistory(reason)`は両bufferをinitialへ戻す。zeroはGPU Fill、RGBA別値は一時uploadからcopyし、完了後にuploadを解放する。Fence失敗で参照中かもしれないuploadはRenderer所有に残し、Device teardownへ委ねる。device failureは旧資源の安全な継続を保証せず、既存restart-required契約を使う。

`CapturePipeline`と`DrawPipeline`は呼出しごとに描画frameを進める。同じSimulation Tickでも進む。`DrawPipeline`は画像readbackをせず、ColorRgbaが空のFrame metadataを返す。`ReadColorHistory(id)`は次frameが読む値の明示readback、`ReadPipelineTensor`は現在frameの通常出力診断であり、両者はHistoryを進めない。

現在は一つのRendererが一つのViewと同期queueを所有する。新Renderer、extent変更/再起動/候補交換はcold。Direct利用側はCamera cut・Simulation rewind/branch・不連続なScene変更で明示Resetする。連続Camera移動ではResetしない。複数View、in-flight frame、motion vector、reprojection、disocclusionは後続。

`InspectHistory()`は静的宣言、`InspectColorHistory()`はValid/Frames/Generation/ResetReason・現在のread/write native対応を返す。native値はそのRendererの診断値で永続IDではない。FrameのGraph/実行barrierはその描画時の対応で、完了後のInspectは次frameのread対応である。`render inspect`は保存済みHistory captureのPass/資源/状態を局所取得する。

## Planの保存とConsole

Authoring JSON schema3にHistory初期値・参照・Store元を保存する。GPU cacheの内容は含めず、再読込はcold。HistoryなしのJSON schema1/2と既存Shader/DPV1は維持する。

`ExportColorPipeline()`は現在のUniformをコピーした所有Planを返す。`DevelopmentPipelinePackage.Create(..., colorPipeline: plan)`はHistoryの有無にかかわらずPlanをDPV2へ保存する。Plan/すべてのCook製品/Texture全Mip/UI/Effects/Materialを512KiB以内の一つのassetへまとめる。Shader CacheKey/Texture content hashで重複を除く。読込は所有ファイルresolverだけを使い、外部pathへのfallback、改ざん、不足、余剰を拒否する。従来Postとの同時指定は拒否する。

Consoleの既存render-pipeline assetはEncodingVersion=1を維持し、内部magicでDPV1/2を区別する。asset交換を通してRenderEpochを進め、全Planと現在値をSnapshotへ保存する。既存の完全Capture/Preview/別Runner再開/候補失敗保持へ接続する。1MiB asset/4MiB wireの予算を緩めない。

2026-10-04の「では実装よろ」で、History付きPlanもConsoleへ保存・復元できるようにした。[Console History契約](development-history-v1.md)に従い、保存するのは宣言・初期値・Store元・Uniform・所有Cook資源であり、GPU cacheのpixelsは含まない。新Rendererはinitialから再蓄積する。完全Snapshotの権威あるSimulation/入力/各epoch/assetは復元して照合するが、温まった旧Rendererと新RendererのHistory Colorの同一性は保証しない。Historyなしの画像同一性は維持する。

Console full/preview captureは、同じ描画入力の直前frameを再利用する。Preview後の完全診断は保持されたColor/Depth/Object ID/Shadowのcopy-only Graphで取得し、Store/swapしない。Directの`CapturePipeline`/`DrawPipeline`が同Tickでもframeを進める契約は変わらない。

## 確認範囲

必要な確認は、所有/Store/予算/JSON、RGBA別initial、同Tick3frameの独立漸化式、二History独立swap、Reset初回同値、GPU-only readback0、候補失敗時の旧warm cache、回収。DPV2は元Cook/Textureフォルダなしでの実GPU・Console交換/Preview/完全Capture/別PID復元/失敗保持を確認する。結果と未確認は進捗へ記録し、性能60FPS/他Target/正式保存点の認証には用いない。
