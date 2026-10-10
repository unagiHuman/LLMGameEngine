# 泡の平均年齢・物質座標 v1

2026-10-09。[海制作B2](../plans/ocean-brushup-roadmap.md)の初回範囲。標準C#の公開Shader／Pass／Resource／NumericHistoryで、coverageと同じdonorから年齢と発生地点を運ぶ。確認結果は[専用進捗](../plans/foam-material-transport-progress.md)へ記録する。

## 制作入口

`WaterFoamAuthoring.BuildCoastMaterial`は、既存`BuildCoast`と並ぶ明示的な制作入口である。既存API、RGBAの意味、旧Shader、保存上限を変更しない。

```csharp
var coast = WaterFoamAuthoring.BuildCoastMaterial(composer, "coast",
    foamSource, groundContact,
    new WaterCoastMaterialOptions {
        Coast = new WaterCoastOptions {
            Foam = new WaterFoamOptions {
                Resolution = 128, Size = new(64, 56),
                Boundary = WaterFoamBoundary.Clear, MaximumDeltaSeconds = .5f
            },
            ExportFlowField = true
        }
    }, initialTime: 0, flowSource: flowSource);
var material = coast.SampleMaterial(shader, worldPosition);
var appearance = WaterFoamDetailAuthoring.Bind(shader, detailTexture)
    .SampleMaterialCoverage(material, materialFootprint);
// Same IR clock update: coast.WithTime(elapsedSeconds).
```

SourceとgroundContactは[0,1]、Flowはfoam planeのAxisU／AxisV方向のm/s。Flowは作者の輸送モデルであり、波の位相速度や水粒子の物理速度を暗黙に意味しない。既存の同owner・型・寿命・候補失敗時の旧版保持を使う。

## 状態と輸送

幅2R、高さRのRGBA32F atlasを使う。

| tile | RGBAの意味 |
|---|---|
| 左 | coverage、完了absolute clock、固定地表wetness、valid |
| 右 | coverage×平均年齢、coverage×material U、coverage×material V、0 |

Material座標はOriginからのfoam planeメートル座標。出生時は`uv*Size`。world位置を偽装した値ではなく、公開型ではnumerical Float2である。年齢は秒で、既定上限64秒。物質座標の絶対値上限は既定2048m。live coverageが既定1e-6以下となる明示expiryではcoverageとmomentsを0にする。閾値0も選べる。

同じ4tap、同じ補間係数でcoverageとpremultiplied momentsを読む。空のtexelの座標や年齢を直接補間しない。生き残りmassを`a`、新出生massを`b`とすると、

```text
a = donorCoverage * exp(-DecayRate*dt)
b = (1-a) * (1-exp(-ProductionRate*source*dt))
coverage = a+b
ageMoment = a*min(donorMeanAge+dt, MaximumAgeSeconds)
coordinateMoment = a*donorMeanCoordinate + b*birthPlaneCoordinate
```

湿りは現在のgroundContactから同じworld地表texelで更新し、泡とともに流さない。age／materialは平均の要約であり、異なる出生群の分布を保持するものではない。Semi-Lagrangian補間は数値拡散を含み、有限体積の厳密な面積保存を保証しない。

Momentの上限検査は相対1e-5のfloat丸め余裕だけを認め、その近傍で復号した年齢・座標を宣言上限へ戻す。余裕を超えた値はnonfiniteによるGPU候補拒否となる。不正な座標を任意にClampして採用する政策ではない。

同clockは両tileを全bit保持する。Flow出力はそのframeの現在入力でよい。rewind、長いgap、RenderEpoch等の既存History invalidationは空から再開する。Camera移動、flow停止・反転、sourceの継続変更だけで全Historyを消さない。初回はClear境界だけ受理し、外から来た泡は0。Repeatはtile境界を跨ぐ4tap wrapが未対応のため`WATER_COAST_MATERIAL_BOUNDARY`で具体的に拒否する。Readerはtile内texel中心へClampして隣tileを混ぜない。

## 見た目・資源・診断

`SampleMaterial`はCoverage／Age／MaterialCoordinate、`SampleRecord`はcoverage／完了clock／wetness／validを公開する。Material Fragment／数値Computeから読む。`SampleFlow`は現在Flowで、保存した発生座標の代用品ではない。

`SampleMaterialCoverage`は運ばれた座標でpatchとbubbleを各1回、明示LODで読む。現在flowと周期timeからのUV再計算を使わない。平均年齢2〜20秒の間で既定最大25%の見た目の消散を加える。これはappearanceだけの政策で、保存coverageや出生座標を変更しない。Footprintはmaterial planeメートル単位で作者が与える。strain／material座標勾配を追わない初回範囲では、そのfilterの正確さは別の品質課題である。

一つのHistory、一つのField、任意のFlowFieldで構成する。ComputePairの同extent契約に従いFlowも2R×Rの両tileへ同じ値を出す。R128／Flowありでは旧4個のR×R実体に対し論理1MiB増。Pass数とHistory数は増やさず、24Pass／24Buffer／4History、Native32／node4096／resource8、既存の容量・保存上限を維持する。

Tidal Coveは`-FoamTransport Auto|Material|Legacy`。AutoはSurface＋Spectral時だけMaterial、他の制作構成はLegacyを明示的に解決する。明示Materialを非対応構成へ指定した場合は拒否する。Inspect Sourceの`foamTransport`、`foamMaterialTransport`、`foamFieldWidth`と実Planのextent／memory／clockを照合できる。通常表示でHistory画像のCPU転送は不要。必要時のfield witness／Captureは診断用に分ける。

速度勾配のstrain、自然な伸長・分裂、複数出生群、折返し砕波・spray、動く広域格子、参照動画相当の時間品質は後続。B2全体の完成としない。
