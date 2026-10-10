# 泡の物質座標・変形と細部filter v1

2026-10-10、海制作10.84。[輸送とpacking](foam-material-transport-v1.md)を維持し、同じ現在Fieldから平均物質座標の局所微分を読む。実装・確認範囲と起動は[進捗](../plans/foam-material-deformation-progress.md)。標準C#の公開Shader／Pass／Resourceへ展開し、追加History・Pass・Backend分岐・保存schemaは導入しない。

## 読む量と意味

`WaterCoastMaterialComposition.SampleDeformation`、またはcallerが公開Computeで同契約のatlasを制作するときの`WaterFoamAuthoring.SampleMaterialDeformation`から読む。入力はRetained RGBA32F、2R×R、Clear領域、正規化されたplane basisとmetreのSize。左tileはcoverage／completed clock／wetness／valid、右tileはcoverageでpremultiplyしたmean age／出生U／出生V／zero。

`ShaderWaterFoamMaterialDeformationSample`は`Material`、`Gradient`、`Metrics`を返す。`Gradient=(dU/dx,dU/dy,dV/dx,dV/dy)`で、x/yは宣言したplane AxisU／AxisVのmetre。mean material coordinateは4tapのcoverageとmomentsを同じ重みで補間してから割る。勾配も同じ補間の微分である。

```text
mean = materialMoment / coverage
Dmean = (DmaterialMoment - mean * Dcoverage) / coverage
Metrics = (最大特異値, 最小特異値, 1 / 最小特異値, confidence)
```

float32のSVDは`JᵀJ`の列norm差から`δ=(a-b)²+4c²`を作る。`trace²-4det²`の近等方での桁落ちを避け、得た`sigma`と`det/sigma`を明示的にhi／loへ整序し、`stretch=1/lo`とする。1ulpの順位逆転を不正map扱いにせず、公開`hi>=lo`とDetail側の厳密検査を維持する。

これはworldから出生座標への逆変形mapである。最大特異値はmaterial detailの保守的footprint倍率、最小特異値の逆数は伸長量となる。現在velocityの大きさやclockの周期から伸長を作らず、停止・反転しても保存した座標へ接続する。座標そのものが模様を変形させるので、描画で同じstretchを二回掛けない。

平均cohortの見かけの変形であり、粒子identity、各出生群の分布、履歴strain tensor、正確な物理strainではない。新しい泡が古い泡と混ざると平均mapも変わる。

## 支持と拒否

4tapのclock／validを照合し、coverage／momentsの数値と宣言boundsを検査する。nonfiniteや壊れたatlasはNaN sentinelで通常の候補検査へ接続し、成功旧版を保持する。Repeat、違うextent／形式／寿命、別ownerや別world意味は具体的な診断で拒否する。

有限な空・Clear領域外・clamp端・支持不足・非正det・宣言範囲外の変形は、明示的にconfidence0、identity Gradient／Metricsを返す。Materialのcoverage／age／座標はその有効な再構築を維持する。4tap最小coverageが支持閾値から2倍まで増える間はsmoothstepでconfidenceを0→1へ接続し、穴の応答とfilter倍率を連続に戻す。未支持であることを隠して正しいstrainと扱わない。`WaterCoastMaterialDeformationOptions`で支持coverage、最大勾配、最大伸長を宣言する。

支持閾値は1e-6〜.5、最大勾配／伸長は1〜16。最大勾配はmap最大特異値を制限する。SVD計算前にもcomponentを検査し、宣言上限を超える有限値は計算用identityを選んでoverflowを防ぐ。これは許可された支持fallbackで、nonfiniteをidentityへ隠す処理ではない。valid0の検査済みrecordは未完了の空として再構築する。異なるcompleted clockの支持はconfidence0となり、正しい同時刻の変形を証明しない。

## 伸長と分裂の見た目

`WaterFoamMaterialDeformationDetailOptions`は既存Detail設定と、stretch／age応答の開始・終了、穴のerosionと追加消散量を宣言する。`SampleDeformedMaterialCoverage`は運ばれたmaterial UVを変更せず、伸長と年齢のsmooth応答からcellular patchの穴を広げる。stored coverage・moments・wetnessは変更しない。見た目の消散と輸送のmass誤差を混同しない。

2回のexplicit-LOD texture readでpatch／bubbleを読む。world footprintへ`lerp(1,最大特異値,confidence)`を掛け、未解像のpatchはfiltered平均、bubbleはowned面積平均へ寄せる。十分な支持で保守的な等方filterとなり、部分支持のblendは明示的な品質近似である。楕円filterやthresholdの正確な面積積分ではない。未支持mapは明示identity方針で通常のage／detailだけを続け、strainによる分裂は止める。

```csharp
var deformation = coast.SampleDeformation(shader, world, new() {
    MinimumSupportCoverage = .001f, MaximumGradient = 8, MaximumStretch = 8
});
var detailed = WaterFoamDetailAuthoring.Bind(shader, ownedDetail)
    .SampleDeformedMaterialCoverage(deformation, worldPixelDiameter, new() {
        Detail = new() { PatchWorldSize = 8, BubbleWorldSize = .8f },
        SplitStretchStart = 1.15f, SplitStretchEnd = 3,
        SplitAgeStartSeconds = .25f, SplitAgeEndSeconds = 4,
        SplitErosion = .35f, MaximumSplitCoverageLoss = .15f
    });
```

Compute／Color／Materialから使う。worldは同builderのWorldPosition、footprintは非負の数値metre。Vulkanの既存float32 capability・sampler・Native契約を使い、上限32Native／4096node／8resource、式の括弧64・長さ4096を維持する。旧`SampleMaterial`／`SampleMaterialCoverage`とproducer式は残し、比較に使える。

`Metrics`／`Gradient`の成分を独自Computeへ接続するには`Graph.Component`を使える。MaterialのFragmentでは数値vectorを公開Native関数の引数へ渡す。FragmentへCompute専用のComponent操作を使わない。Detail入力ではfootprint自身と未blendの`footprint*最大特異値`をどちらも100000m以内へ明示制限する。Shader定数の範囲／owner／意味はBuild前に、動的な数値とSVDの整合は通常GPU検査で確認する。

## 制作と診断

Tidal Coveの`-FoamDeformation Auto`はMaterial transportでGradient、それ以外でMean。`Mean`は従来の年齢・物質座標detail、`Gradient`は新readerとfilter／分裂で、非Materialへの明示Gradientは拒否する。Source Inspectに`foamDeformation`、支持bounds、stretch／age／erosion設定と近似範囲を公開する。GPUで読むGradient／Metricsは公開Computeの数値出力へ接続でき、必要時Capture／Inspectで確認する。通常表示へ画像転送を追加しない。

全Target・SDK・NativeAOT、全B2の参照映像品質、保守的な輸送solver、複数cohortのfold解消、一般時間品質や安定60FPSの認証は今回の限定実装と区別する。

通常DrawにもShaderのnonfinite sentinelと一部Transientのinline scanはあるが、Liveの候補準備時の全field finite検査は通常Drawごとには実行しない。`closed`／Present件数／回収だけで全時刻の数値・映像品質を合格としない。今回は動的な近等方mapのGPU数値確認と実画像による不具合確認を追加した。一般のruntime全field失敗通知は別工程である。
