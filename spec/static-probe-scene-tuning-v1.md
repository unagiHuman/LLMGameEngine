# 実SceneのProbe配置・遮蔽品質・更新予算

2026-10-06。「一般SceneでのProbe配置・遮蔽品質と更新予算の調整」の対象。[SPV1](static-probe-visibility-v1.md)、[TPB2／Console](development-probe-visibility-v1.md)、[個別Bake予算](static-probe-quality-budget-v1.md)の上へ、作者の調整と診断を追加する。[進捗・実測](../plans/static-probe-scene-tuning-progress.md)を参照する。

## 配置を確認する公開入口

`StaticProbePlacement.Inspect(source, options)`はGPUを起動せず、所有copyしたSceneのInstance transformを適用したopaque triangleへProbe位置からの最短距離を調べる。Diffuse／Specularの既存CaptureOptionsを使い、位置・near／far・CaptureSize・InfluenceRadiusの値を別の設定へ暗黙変換しない。

最も近い形状のObject／Entity／Mesh／triangleとworld point、走査数、退化triangle数を診断する。非affine Worldはこの距離診断の対象外として具体的に拒否する。退化triangleはRaster surfaceの最短距離へ混ぜない。

`NearClipRisk`は最短距離が`√3 × NearPlane`以下の場合の保守的警告である。6 faceのnear clipはaxis方向であるため、このsphere clearanceを満たすことは近接面のclipを避ける十分条件になる。警告のない配置が最適、solidの外、全receiverへ可視であることを証明しない。形状がない場合や全退化の場合は距離をnullとして扱い、自動配置・insideSolid判定・一般ray tracingへ拡張したとは扱わない。

この走査は開発時の明示診断であり、毎Tickの描画処理へ追加しない。Sourceの正当性を検査するが、InspectだけでSPB／SPVのCaptureや現在性を認証しない。

## Probeと遮蔽の更新量をまとめる

`StaticProbePairBakePlanning.Estimate`は既存Diffuse／Specular CaptureOptions、または既存SPB recipeから、SPBとSPVの個別見積もりと和を返す。[Capture共有](static-probe-shared-capture-v1.md)により実Totalは6面、Logicalは個別consumerの和12面を区別する。HDR tensor量、decoded Depth量、現在CPU積分のiteration、独立SPB＋SPVの全保存bytesを維持する。

個別SPB1は1MiB、SPV1は512KiBを維持する。`StaticProbePairBakeBudget(Probe, Visibility, MaximumCombinedSavedBytes)`は両個別予算と独立保存量の和を最初のGPU作成前に検査する。この和は、同じCubeを実行DPVにも所有するTPB2全体の保存量ではない。TPB2／DPV各512KiB、Texture合計4、wire4MiBは別途維持する。

`Bake`はSource／options／全予算／cancelを検査し、同じprivate Sourceから6面HDR／Depthを共有取得する。SPB／SPV生成・exact Probe association・保存量の照合後にだけ、新しい二つのimmutable Assetを一つのresultとして返す。保存やConsoleの候補交換はcallerが明示する。失敗・cancelで旧Assetを変更しない。唯一のGPU ownerはCaptureTeardownで一回集計する。

`Timings`はValidation／Radiance／Visibility／Totalの同期wall観測とCapture／Convolutionの内訳を返す。native初期化・CPU積分・Fence待ち・Disposeを含む。時間予算による中断、frame内完了、総VRAMや全readbackの予測を保証しない。現在は一つのRendererでCaptureし、SpecularのDiffuse積分も一回である。Radianceは共有Capture＋Probe生成、VisibilityはCPU Depth変換＋SPV生成を表す。

`AssessUpdate(probe, visibility, package, source)`はまずexact pairを検査し、既存の現在Source照合へ接続する。真正なstaleだけを`RebakeRequired`へ変換し、異なるpairや無効なSourceを「再Bakeすればよい」と隠さない。更新schedulerや自動watcherを追加しない。

```csharp
var options = new StaticSpecularProbeCaptureOptions(
    "room", new(-2, -.3f, 1), 8, 32, StaticDiffuseProbeSource.DirectAndEmissionOnly)
{
    DiffuseSize = 3, SpecularSize = 8, Samples = 16,
    NearPlane = .05f, FarPlane = 12
};
var placement = StaticProbePlacement.Inspect(currentSource, options);
var estimate = StaticProbePairBakePlanning.Estimate(options);
var budget = new StaticProbePairBakeBudget(
    new StaticProbeBakeBudget(98_304, 4_096, 16 * 1024),
    new StaticProbeVisibilityBakeBudget(24_576, 128 * 1024),
    MaximumCombinedSavedBytes: 128 * 1024);
estimate.RequireWithin(budget);
var next = StaticProbePairBakePlanning.Bake(capturePackage, currentSource, options, budget);
var candidate = currentArchive.WithProbe(next.Probe, next.Visibility);
// 同位置・shape・Capture定数の交換だけ。配置や解像度変更は公開宣言から再authoring。
```

上記の数値はCapture32／Diffuse3／Specular8／Samples16の作者の選択例である。現在の積分は2,880 iterationsで、このrecipeの独立保存量は約106KiBへ収まる。全Sceneの画質・時間を保証するpresetではない。位置やnear等を変えた時には、Shaderへ埋め込む定数、Resource、TPB2 bindingも同じ公開C#から再構築する。

Capture SourceのMaterial Programは影の有無に依存せず、libraryの有無、登録Program、Uniform／Resourceの契約を事前検査する。不正な入力をGPU作成後まで持ち越したり、`AssessUpdate`で単なるstaleへ変換しない。

## 遮蔽品質を調整する

既存`StaticProbeVisibilityBinding.Factor(context, axisBias)`を使い、CaptureSizeとworld-axis biasを明示する。receiver WorldPositionを別領域へ写像せず、Captureと表示で同じMesh／transformを使う。大きなbiasはreceiver面の誤遮蔽を減らす一方、壁の向こうの寄与を通す可能性がある。解像度を増やしても全receiverで必ず良くなるとは保証しない。

品質参照は、実receiver方向のdouble rayと全Instance transform適用後のtriangle交差である。false-lit／false-blockedをstable地点とsilhouette近傍に分けて報告する。receiver自身の終点は小さな数値許容で扱い、床等を参照から削除しない。

GPU実装契約の参照は別に、texel中心ray、radialからface-axisへの補正、near／far／bias比較を独立計算する。GPUとこの近似契約の一致を、真のreceiver rayとの品質一致と混同しない。HDRの比較はPostより前に行う。

## 今回の主要確認

公開Scene APIの小型Workroom／corridorに、斜め壁、細い柱、狭い戸口、実floor／wall receiverを配置する。固定tick・identity vertex・同じScene／Cameraで、安全な室中心Capture16、同位置32、同室の壁近傍32、戸口を実geometryで閉じた後の同位置32再Bakeの4pairを使う。48 face以内とし、同室2配置のDiffuse＋Visibility合成は同じAssetを再利用する。

bias0／.02／.2の分類と、代表Deferredのsphere対照／visibility、HDR／PNG、所有TPB2 cold復元を確認する。個別／合計予算拒否とcancelが最初のGPU前に成立すること、door変更時の旧pair stale、旧所有bytes保持、通常Drawの画像転送0と正常資源回収を対象とする。

これは一つの実Sceneでの主要調整である。一般Scene全体のGI品質、反射方向の正確な交差、透明／変形geometry、動的GI／多bounce／streaming、1080p再Bakeや長期60、他Target、LLM制作成功率、全旧回帰／CI／正式保存点は別工程へ残す。

制作例の実Scene／公開C#構成は[StaticProbeSceneTuningChecks.cs](../src/Engine.Rendering.PipelineProbe/StaticProbeSceneTuningChecks.cs)の`SceneTuningScene`／`SceneTuningLighting`へ保存している。測定入口は`eng/verify-static-probe-scene-tuning.ps1`。built PipelineProbeと固定Shaderを指定し、Source Buildや別suiteのGPU実行と排他で使う。
