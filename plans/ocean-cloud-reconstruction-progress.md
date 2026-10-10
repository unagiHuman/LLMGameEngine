# 雲照明のC1再構成と内部密度の帯域調整

2026-10-10、10.96。[制作契約](../spec/ocean-cloud-reconstruction-v1.md)／[参照画質の制作順](ocean-reference-appearance-plan.md)。10.95で残った雲の面状陰影と横帯を、同じ16／8 step・8tap・128KiB内で整える初回改修。Engine Buildと旧成功suiteの再実行は行わない。雲の横帯・参考品質は未完成。

## 制作した変更

ゲームの標準C#から、公開Shader／Buffer APIで`AtmosphereAppearance.LightingTransmittance`を組み立てた。8点の整数読取と4guardを保持し、fractionだけを`t²*(3−2*t)`へ替える。既存5 Nativeを同数の`tidalCloudC1*`で置換し、ReflectionのNative32を超えない。C1 convex再構成はknotの値と範囲を保つが、affine fieldの再現性を失う。解像度・物理精度向上とはしない。

`-CloudReconstruction Auto|Linear|Smooth`で選ぶ。AutoはCumulusでSmooth、LegacyでLinear。Linearは従来の公開readerへ直接委譲する。View／Reflectionは同じreaderを候補作成時に選び、両readerをGPU条件分岐で併存させない。stage-v1の短い表示後、fallback Viewだけ旧readerを使う不一致を修正した。stage-v2は`BuildCloudTransport`を通常fusedとfallbackの双方へ共有し、fallback Smoothは公開Compositeへ接続する。Linear fallbackは元の公開LowResolution recipeを維持する。通常CoastSunの実Cookは抽出前と同一。

密度の同world形状・9puff・三帯域・tight支持・Sun／HG／Skyfillを保つ。内部では中帯域係数を1.15→.85、細部を.70→.22へ弱め、edgeに向かって元の係数へ戻す。輪郭侵食を残して内部の未解像の変化を弱める制作で、ray方向に応じた厳密なband limitではない。LUT生成・可視雲・反射へ同じimmutable density factoryを渡す。

## 凍結と狭い確認

最終[stage-v2](../artifacts/ocean-cloud-reconstruction/stage-v2/freeze.json)は24入力／16C#、10.95公開stage-v9から6file変更。10.95の実GPU基準は本文が同値のstage-v8／coastsun-v8であり、Source byte基準と区別する。受理済み10.91のEngine／Live19製品を完全再利用した。後発のroot Engine Source／並行VFX全体の一致を主張しない。

- [CPU10 focused群](../artifacts/ocean-cloud-reconstruction/cpu-v1.json)は独立double／FP32モデルとSource契約照合。端点、convex範囲、定数、XYZ境界と微分、affine非再現、閉Box、安全address、重み0の異常tapを確認。C#／GPU実行のoracleへ読み替えない。
- [Cumulus Inspect](../artifacts/ocean-cloud-reconstruction/inspect-v2.json)はCompile1,281.8765ms／error0。[同条件Legacy Inspect](../artifacts/ocean-cloud-reconstruction/legacy-inspection-v2.json)は新scalar1／metadata2を除いた作者情報が旧と完全一致。旧GPU画素／IRの再認証ではない。
- [実Cook照合](../artifacts/ocean-cloud-reconstruction/cook-v2.json)は25Cook／29IR、変更がLUT・View・Reflectionの3 Shaderだけ。LUT532nodes／24Native／resources0、View1848／27／2、Reflection2747／32／8。全max3256／32／8、全資源・静的Sample数を維持した。ViewのLUT Load128＝16×8、Reflection64＝8×8。4guardは実IRの式・入力・型契約が完全一致し、名前とSourceSpanの変更を区別する。静的読取数は動的fetch費用の測定ではない。

CPU10、Cook85照合、summary179項目を機能テスト件数へ合算しない。小型raw tensorの異常tapをGPU候補へ注入して旧版保持を確認する試験、Linear／Smooth単独の実GPU対、fallback／他Sun条件のGPUは今回行っていない。旧guard保持と通常の最終表示の範囲で受理する。

## 実表示と費用

最終[coastsun-v2](../artifacts/ocean-cloud-reconstruction/coastsun-v2/run-conditions.json)はBalanced16／8・Cumulus／Smooth・Reference CoastSun／CoastalDay、CameraLod／SmoothCell／Spectral、Reflection Temporal、1080pの同clock制作。

| 実行結果 | stage-v2 |
|---|---:|
| GPU完了／共有Present／Camera変更 | 720／720／719 |
| producer／共有Swapchain | 1920×1080／1440×810 scaled FIFO |
| 通常画像readback／CPU画像転送 | 各0bytes |
| 作者Pass／History | 24／4・世代1 |
| producer native peak | 859,700,048bytes・旧同量 |
| producer／consumer／共有資源の未回収 | 0 |

[summary-v2](../artifacts/ocean-cloud-reconstruction/summary-v2/summary.json)はpassed。[12秒・5fpsの実録画](../artifacts/ocean-cloud-reconstruction/summary-v2/preview.gif)、[同clockの雲比較](../artifacts/ocean-cloud-reconstruction/comparison-v2/comparison.gif)を保存した。比較は左10.95／右10.96、実PNG12〜360の30組・6秒・補間なし。陰影の切り替わりは少し柔らかいが、右雲の横帯と端の筋、低解像度の輪郭は残る。大きな画質向上・参考品質・60fps時間品質の合格とはしない。

Profile720のwarm30と明示Captureを除いた632件。Capture近傍の影響は残り、同GPUの別run比較で厳密なABBA差分ではない。

| 計測 | 旧10.95 median／p95 ms | 今回median／p95 ms |
|---|---:|---:|
| 可視雲transport | 1.588912／2.773856 | 1.536064／1.578016 |
| 雲composite | .407552／.624640 | .407552／.414720 |
| native GPU stage全体 | 19.227648／20.509952 | 17.522976／18.156032 |
| Draw wall | 23.069050／27.933700 | 26.548300／42.135100 |

可視雲の暫定2ms予算は今回のmedian／p95で満たした。GPU stageは共有publication copy／Presentを含まず、他Passも変動している。全体GPUの差を今回のreader／密度だけによる高速化へ帰属しない。Draw wallは悪化したため全体速度・ばらつき改善／安定60を主張しない。初回Presentも113,557.3181→191,015.1923msで、ゲームCompile約1.38秒とは別のCook／準備待ちが残る。

## 原本と次

stage-v1／look-v1の8frame、stage-v2の720frameを区別する。初回look-summaryの相対run指定、Cook監査のresources省略／同名Air roleの分類、Legacy InspectのFixed／CameraLod条件不一致は監査側の失敗で、製品の失敗へ置き換えない。fresh修正結果と失敗原本を残した。[completion](../artifacts/ocean-cloud-reconstruction/completion.json)は選択Source・19製品・最終run・狭い確認の限定照合である。

再現はworkspace `run.ps1`へfresh OutputDirectory、SourceDirectory=`artifacts/ocean-cloud-reconstruction/stage-v2/source`、ProductDirectory=`artifacts/ocean-lod-filter/build/product-live-v2`、ShaderDirectory=`artifacts/ocean-quality-q1/fixed-shaders/a`、その他は最終run条件を渡す。`run-candidate.ps1 -Stage stage-v2 -Name <fresh> -Profile`も同条件の入口。凍結wrapperを移動先で直接実行しない。

次の主制作は太陽反射・輝点・広い光学応答へ進む。残る雲の横帯は、固定midpointの配置と密度を正しく結ぶquadrature／footprint API、Cloud用Temporalと世界に安定したsamplingの別工程として保持する。32step既定化・前回失敗した群別ray clipへ戻さない。multiple scattering、晴天／別Sun／fallbackの実GPU品質、泡破断・Film筋、参考品質、owned8MiB、初回待ち・Draw外れ値・安定60、SDK／NativeAOT／GPU2／他Targetは未完了。
