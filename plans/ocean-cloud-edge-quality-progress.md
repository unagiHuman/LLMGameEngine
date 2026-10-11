# 海Sceneの雲body・輪郭とSun照明

2026-10-10、10.95。[制作契約](../spec/ocean-cloud-edge-quality-v1.md)／[参照画質への制作順](ocean-reference-appearance-plan.md)。雲の横帯と滑らかな塊を改善する初回制作。公開C#の密度factoryと既存Cloud／Pass／Resourceを使い、Engine Buildは行わない。雲の参考品質と第2工程全体は未完成。

## 反映した制作

既存9 ellipsoidのworld位置・半径を共通のimmutable定義へまとめ、形状の元boxを固定する。View／Reflection／to-Sun LUTのmediumだけを全支持のAABB＋.05mへ狭めた。範囲は約`(-48.85,17.55,-175.25)..(57.65,52.85,-71.15)m`。雲を縮小・移動した変更ではなく、空領域を除いて同じLUT128KiBへ配分する。

三帯域noiseを同じ固定直交world基底へ回し、`.024/.13/.26 per metre`の低・中・細部でbodyと輪郭を侵食する。同じ密度delegateを可視雲・水面反射・solar LUTで共有し、変更は候補全体として制作する。SolarIrradiance・extinction `.18/m`・albedo `.97`・coverage `.85`を維持し、HG anisotropyを`.68`、同Skyの平均fillを`.4`へ調整した。これは単一散乱＋遮蔽なしSky fillの制作で、multiple scatteringや別の輪郭発光ではない。

`-CloudAppearance Auto|Legacy|Cumulus`を公開する。AutoはReference SurfaceでCumulus、それ以外はLegacy。Legacyの従来box・密度・位相`.55`・fill1とidentity経路を保つ。品質は既定Balanced16／8、明示VisibleHigh32／8、High32／16。Cumulusだけversion tagをidentityへ追加し、stepや範囲をmetadataから確認できる。

[同clockの雲比較GIF](../artifacts/ocean-cloud-edge-quality/comparison-v2/comparison.gif)は左10.93／右10.95、実PNG sequence12〜360の30組、5fps／6秒。[全景12秒](../artifacts/ocean-cloud-edge-quality/summary-v8/preview.gif)も保存した。旧10.93の雲は10.94で変更していないが、泡は異なるため雲領域をcropして比較する。bodyとSun側の明暗差、輪郭の凹凸は改善した。右側の雲の横帯、内部の面状陰影と柔らかい輪郭はまだ見える。全消失・参考品質・60fpsの時間品質を受理した記録ではない。

## 採用しなかった候補

各stageと実runを上書きせず保持する。stage-v1／v2は720共有Presentに成功しても滑らかな塊が強く、画質を受理しなかった。stage-v3の群別ray範囲試作は候補準備中に`SHADER_SEMANTIC_MISMATCH`、stage-v4はShaderCompiler `0xC00000FD`で失敗した。stage-v5では既存の関数呼出し保持を使ってCookと8frame表示に成功したが、雲群のhit集合が変わると全midpointの配置が跳び、雲間に虫状の筋が出たため採用しない。最終Sourceには群別clip・RayOffset・そのためのDot lobe試作を残さず、既存4 density Nativeへ戻した。

stage-v6はCPU Inspectのみ、stage-v7は可視32／反射8の試作とmetadata修正。実720 Profileの可視雲中央値9.839632ms／全GPU27.188064msで既定への採用を見送った。stage-v8は16／8を既定へ戻し、32／8を明示VisibleHighへ分離する。32と16は別runの制作候補比較で、同時刻ABBAによる厳密な高速化率の認証ではない。

## 最終製品と狭い確認

[stage-v8](../artifacts/ocean-cloud-edge-quality/stage-v8/freeze.json)は24game入力／16C#、10.94基準からAtmosphereAppearance／Scene／Pipeline／Module／run.ps1の5file変更。受理済み10.91のEngine／Live19製品を完全再利用する。[Cumulus Inspect](../artifacts/ocean-cloud-edge-quality/inspect-v8.json)はCompile1285.8057ms・error0、[Legacy Inspect](../artifacts/ocean-cloud-edge-quality/inspect-legacy-v8.json)もerror0。旧成功suite・全root Build・Legacy GPU画素一致の再認証は行わない。

[実Cook差分](../artifacts/ocean-cloud-edge-quality/cook-delta-v8.json)は雲LUT・可視transport・Reflectionの3 Shaderだけが変更。LUT532nodes／24Native／resources0、View1848／27／2、Reflection2747／32／8で基準と同じ数。全29 IRの資源・静的Sample宣言が一致し、Native名追加なし。密度・hash・noiseの3既存定義だけが変わる。全体max3256nodes／32Native／resources8を維持する。静的照合とGPUの動的fetch数を区別する。

| 最終実行 | stage-v8 Balanced |
|---|---:|
| GPU完了／共有Present／Camera変更 | 720／720／719 |
| producer／Swapchain | 1920×1080／1440×810 scaled FIFO |
| 通常画像readback／CPU画像転送 | 各0bytes |
| Pass／History | 24／4・世代1 |
| producer native peak | 859,700,048bytes・基準同量 |
| producer／consumer・共有資源の未回収 | 0 |

[summary-v8](../artifacts/ocean-cloud-edge-quality/summary-v8/summary.json)はpassed。summary・Cook内部照合件数をCPU／GPU機能テスト数や画質合格へ合算しない。

## 費用と限界

Profile720のwarm30と明示Capture frameを除いた632件。可視雲中央値1.588912ms／p95 2.773856ms、雲composite中央値.407552ms、全GPU stage中央値19.227648ms／p95 20.509952ms、Draw wall中央値23.06905ms／p95 27.9337ms。雲の暫定2ms予算は中央値では満たすがp95では超える。GPU stageは共有publication copy／Presentを含まず、Capture近傍の影響も残る。安定60FPS・長期ばらつき改善・旧10.93からの厳密な高速化を認証しない。

初回Presentは113,557.3181msで、ゲームCompile約1.3秒とは別に初回Cook／準備の待ち時間が残る。論理LUT・Pass／Historyとnative peakは維持した。完全owned8MiB・SDK／NativeAOT／GPU2／他Target・全workspaceの後発Source一致は今回の受理に含めない。[completion](../artifacts/ocean-cloud-edge-quality/completion.json)は選択入力、19製品、実runと比較の限定照合である。

最終workspaceのPipeline改行形式だけを作業前の混在形式へ戻し、[stage-v9](../artifacts/ocean-cloud-edge-quality/stage-v9/freeze.json)へ保存した。24入力中Pipelineだけがstage-v8とbyte差を持ち、CRLFを正規化すると全24入力が一致する。Cumulus／LegacyのCPU Inspect結果も完全一致した。[入力の同値照合](../artifacts/ocean-cloud-edge-quality/source-equivalence.json)に記録し、この形式復元のためのGPU再実行は行わない。実GPU原本はstage-v8、公開workspaceのbyte凍結はstage-v9として区別する。

## 再現と次

workspaceの`assets/showcase/tidal-cove/run.ps1`へfresh OutputDirectory、SourceDirectory=`artifacts/ocean-cloud-edge-quality/stage-v9/source`、ProductDirectory=`artifacts/ocean-lod-filter/build/product-live-v2`、ShaderDirectory=`artifacts/ocean-quality-q1/fixed-shaders/a`を渡す。その他は[最終run条件](../artifacts/ocean-cloud-edge-quality/coastsun-v8/run-conditions.json)。CloudAppearance=Cumulus、CloudQuality=Balanced。凍結wrapperを移動先で直接実行しない。

雲bodyと照明の初回制作を反映した。次は同じ費用内で固定stepの横帯とLUT補間の面状陰影を整え、晴天／逆光／Camera移動で輪郭の時間品質を確認する。その後に計画の太陽反射・輝点・光学応答へ進む。multiple scatteringとCloud専用Temporal、泡の自然な破断・Film筋、参照品質、保存容量と60FPSは残務として保持する。
