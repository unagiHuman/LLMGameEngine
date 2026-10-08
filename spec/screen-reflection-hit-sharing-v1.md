# SSR hit情報の共有と反射先検査の負荷削減

2026-10-06。[反射信号recipe](screen-reflection-quality-v1.md)の追跡重複を公開Shader／Pass／Resourceで削減する。[主要結果と費用](../plans/screen-reflection-source-performance-progress.md)を参照する。

## 型付きhit record

`ScreenReflectionHitRecord.Encode(graph, reflection)`は`ShaderScreenReflection`のhit UV.xy、hit distance、confidenceをFloat4／Noneへ保存する。hitは正のdistance、missは全zero。`Read`はStorageBuffer／NoneまたはFloat4式を検査し、`ShaderScreenReflectionHit(HitUv, HitDistance, Confidence, Hit)`を返す。`Decode`は同じScene Linear HDRをhit UVで取得し、従来と同じ`ShaderScreenReflection`を作る。

confidenceが0でもdistanceが正ならhitを保持する。confidenceからhitを推定しない。finite、UV範囲、distance／confidence範囲、canonical miss、owner／type／semanticを検査し、sticky Divideで不正値の候補拒否を維持する。Nearest・同extent・全RGBA32 float保存を作者が宣言する。bitを失う別packingや別frameの入力を混ぜない。

このrecordは正距離hitの契約を持つ。独自Traceがdistance0のhitを返す場合は共有せず、その表現に合うrecordを明示する。旧Traceの全ての合法Camera／pixelで正距離となることを本工程の代表Scene確認から推論しない。距離0の極端なfrustum条件を含む一般品質は後続対照で扱う。

## recipeの既定経路

`ScreenReflectionOptions.ShareHitInformation`は既定true。反射先filterまたはTemporal source検査が必要なとき、recipeは一つのCompute `hits`を作り、Raw Colorと`hit-source` Computeが同じrecordを読む。`ScreenReflectionCompositionPlan.Hits`と`Passes["hits"]`を公開する。Traceの距離／thickness／maxRoughnessのtyped ParameterはこのPassへ集約する。

```csharp
var plan = ScreenReflectionAuthoring.Build(composer, scene, "ssr",
    new ScreenReflectionOptions(storageBudget)
    {
        GuideStorage = ScreenSurfaceGuideStorage.Buffer,
        ShareHitInformation = true
    });
var trace = plan.Passes["hits"];
var values = trace.Definition.WithParameter(trace.Parameters["distance"], 6f);
session.SetParameters(session.Revision, trace.Id, values);
```

`raw`と`hit-source`にTrace settingsを二重更新する必要はなくなる。反射先情報が不要なら従来の単独Raw Traceとなり共有Bufferを作らない。falseを明示すると従来のRaw＋sourceの二重Traceを使う。構造変更はいつもと同じ候補Cook／交換、失敗時の旧版保持へ接続する。旧owned製品は旧宣言のまま復元できる。

新Computeでは従来hit-sourceの中間finite検査を維持する。hit-source側の`RenderMotionShader.Sample.Valid`は登録ID照合だけでなく、現在位置の再構築、旧Worldへの変換、projection／frustum／finite条件を引き続き検査する。登録flagのみへ置き換えない。元Traceの未使用radianceに関係するfetch／検査がCompilerで全て消えると保証せず、今回の削減対象は二度目のmarchである。

## 資源と診断

共有recordはRetained RGBA32 StorageBuffer、16bytes／render pixel。一つのPass・Resourceと既存Storage予算に加算する。実256×144のBufferは589,824bytes。1080pの計算量は約31.64MiBであり、その解像度での性能・peakを測った結果ではない。既存予算を超える候補は拒否し、上限は変更しない。DPVは既存宣言・製品を所有し、IR／Shader ABI／保存schemaは変更しない。通常Drawの画像readbackは追加しない。

Catalog v31 `screen-space.effects`からhit recordとrecipeを発見する。同じRoomの凍結した旧owned製品との比較入口は次。

```powershell
eng/engine.ps1 render probe ssr-source-cost --baseline artifacts/screen-reflection-quality/gpu-core-v4/quality.dpv --probe artifacts/screen-probe-hybrid/gpu-core-v10/room.spb --output artifacts/my-reflection-cost --shaders artifacts/render-resources/shaders-v1/a
```

outputは新directory。代表CoreCLR実行は直接同じPipelineProbe entryを使った。wrapperはparse・preflightを確認し、変更に無関係なSDK／AOT matrixは追加していない。
