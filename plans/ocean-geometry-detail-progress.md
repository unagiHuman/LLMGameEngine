# 近景Geometryの高さ・残余Normal

2026-10-09、10.81。B1の近景heightを追加し、Geometry／Shading／集光の二重加算を防ぐ。[制作契約](../spec/ocean-geometry-detail-v1.md)／[六工程ロードマップ](ocean-brushup-roadmap.md)。全B1・参照動画品質の完成と区別する。

## 実装

- 既存97×97格子が解像する1.85m波を、固定sigma=.192450mと1.25の軸Nyquist余裕でfilterする。8波中1波だけを保持し、height包絡3.720mm／RMS2.630mm。Camera移動でGeometry filterを変えない。
- Filmの後へ岸fade付き`A*G`を公開`OceanSurfaceAuthoring.AddWorldHeight`で加える。接線には`A*gradG + G*gradA`を渡し、描画とShadowの共通Boundsを広げる。contact・runup rate・泡sourceは既存macro modelを保つ。
- NormalとRendered Coarse／Near集光はsigned残余`P-A*G`を使う。Pの従来の岸・画素／source filter政策を保ち、負の差分も残す。BRDFへ渡す消失powerは元の`full-P²`とし、Geometryと残余の相関を二重計上しない。
- 同clockのHistoryClockUniformを生成頂点へ接続し、旧成功頂点Motionで実際の高さ変化を扱う。追加Pass／Buffer／Historyなし、作者24Pass／4History・既存上限を維持する。
- GridのCoastal Shaderだけ既存3成分取得Nativeを型付き演算へ置換する。Virtual／Coherent／Legacyの旧経路を維持。`-GeometryDetail Auto`はSurface＋Bands＋RenderedでGrid、その他はVirtual。明示Gridの不足条件は具体的に拒否する。
- 初期のMoving Reflection TemporalがNative32上限で拒否されたため、GridのTemporalも既存Signalの同画素Normal／Footprintを読む構成へ修正した。独自再計算と2つの追加clockをなくし、既存公開`WaterSurfaceShadingData.Sample`からPack／Resolveへ接続する。失敗原本を保持し、上限を緩めない。

## 確認と原本

`artifacts/ocean-geometry-detail/`に凍結Source、CPU oracle、実GPU／共有表示、実頂点の独立解析を保持する。実行エンジンは受理済み10.79の`product-live-v2`を再利用し、エンジンDLL／SDK／過去全GPU suiteをBuildし直さない。Source-v1の固定pair／Nearは初期履歴、Source-v2のTemporal共有修正後を確定結果とする。

CPU独立oracle46確認、旧Bands59／Coherent56／Legacy56確認passed、Warning／Error0。G、A*G、P−A*Gのheight／勾配／Hessian／固定world時間微分、岸product rule、dry／deep、signed遠景補正と18条件の相関分散閉包を検査した。相関閉包最大誤差8.67e−19、lost power閉包7.36e−11。通常Source16件の上限を保ち、検査用manifestは通常wrapperのModule.csを外して専用moduleを入れる。初回17件の拒否と修正後原本を残す。

固定Time6の9409頂点ではX／Z／UV全bit保持、追加高さ最大3.719898mm、独立A*Gとの差最大0.000167mm、Normal差最大0.000778°。A=0の1657頂点は高さ加算0、完全dry1625頂点は地形下を保つ。全18,432三角形×7点でrasterと連続A*Gの高さ差p95 .955mm／最大1.158mm、smooth Normal差p95 .186°／最大.229°。局所J最小.992395の固定観測であり、連続波面や全時刻の完全一致を主張しない。

確定Source-v2／同凍結Product・Shader toolsのTime6／Clearwater浅瀬／Sharp／FineWave各120を比較した。通常画像転送0、同24Pass／4Historyを維持する。Geometry301,088bytes、X／Z／UVは全bit保持、Normal／Yが変更された。

| warm seq20〜120、101sample | Virtual | Grid |
|---|---|---|
| 全GPU span 中央値／p95 ms | 20.029696／21.085536 | 20.543552／21.324832 |
| host Draw 中央値／p95 ms | 23.2330／28.7582 | 23.8883／28.6033 |
| mapping 中央値ms | .108544 | .115712 |
| density 中央値／p95 ms | .721920／.902144 | .720896／1.189504 |
| native定常bytes | 858,060,848 | 858,061,040 |

全GPU中央値は約2.57%増、p95も約1.13%増、native定常192bytes増。host p95はわずかに減ったが最大は増加し、60FPS／ばらつき改善を達成したとはしない。共有NormalのFrameTransient寿命をTemporalまで延ばしても、この構成の大きなBuffer追加は発生しなかった。

Near8、Offshore Moving＋Reflection Temporal120／Camera119変更、Runup24／Static Camera＋動くclockを完了した。4Historyは全5runでgeneration1を維持、全shared Present完了・通常画像転送0・producer／consumer／discovery・NT/export回収、ALC0。Coarse／Near最大mapping残差.734743m、Offshore .777269m、Runup .822339mで既存1m/axis内。producer1920×1080、Swapchain1440×810 scaled FIFO。短いclockのsmokeで、実scanout1080／長期60／一般動画品質は未認証。

実CookのIR／SPIR-V hashを全5run照合。Clearwaterの3runは26 IR／32製品、SceneのOffshore／Runupは25 IR／31製品。最大Shader node3256／Native32／resource8、Geometry31／3、Moving Reflection Resolve31／8で既存上限内。Extended96 Graphは実GPU受付で確認し、正確なlowered countsは未export。Virtualの26 IR＋32 SPIR-Vは10.80 Bandsと全58fileのbyte hash一致、旧生成を保持した。

[最終完了receipt](../artifacts/ocean-geometry-detail/completion.json)／[同条件比較](../artifacts/ocean-geometry-detail/comparison.json)／[実頂点・三角補間解析](../artifacts/ocean-geometry-detail/geometry-analysis-v2.json)／[Shader予算](../artifacts/ocean-geometry-detail/shader-budget.json)／[旧Shader一致](../artifacts/ocean-geometry-detail/virtual-shader-compatibility.json)。凍結Source-v2は16 C#＋6 manifest＋run.ps1の23入力で、実行後の現Sourceとの一致も確認した。専用CPU217確認（46＋59＋56＋56）passed、Warning／Error0。Shader候補コンパイルは各run約1.0〜1.2秒。候補全体のCook／Device待ちはこの時間へ含めない。

[Grid浅瀬の実画面](../artifacts/ocean-geometry-detail/grid-sharp-v2/consumer/aureole-120.png)／[沖の移動後画面](../artifacts/ocean-geometry-detail/grid-offshore-moving-v2/consumer/aureole-120.png)。初期Source-v1の全GPU中央値20.373→20.667ms、p95 22.598→23.280ms、native定常208bytes増は、Temporal共有修正後の性能値へ流用しない。

## 次

B1の主FFT／Coastalの正確な時間微分と、contact／flowの一般result。泡の時間品質B2では位相速度と輸送を分け、年齢・物質座標・strainとHistory packingを見積もる。近景の細部輪郭が必要なら、残余を無filterで格子へ加えずB4の多段格子／LODへ進む。

全時刻のfilter／raster誤差、一般first-hit・physical flux、泡sourceへの細波、連続PSD、広域海／水面横断／spray・浮力、owned8MiB保存、長期60、Native／SDK／GPU2／他Target、LLM制作成功率は今回の完成条件に含めない。

## 2026-10-09の空・海岸カメラ表示

ユーザーの表示依頼ではSource-v2／同ProductのRunup＋Scene／Static Camera／動くclockを120frame撮影した。空・Sun・砂浜・水際・海を同時表示し、30実PNGから約2秒／960×540 GIFをencode、1920×1080原画を保持した。[実映像](../artifacts/ocean-geometry-detail/coast-sky-camera-preview/coast-sky-camera.gif)／[原画](../artifacts/ocean-geometry-detail/coast-sky-camera-preview/consumer/aureole-120.png)／[撮影条件](../artifacts/ocean-geometry-detail/coast-sky-camera-preview/recording.json)。明示Captureありの表示撮影で、性能測定へ流用しない。

先に試したBeach／Scene／低Sun＋SurfaceMatchedはPrepare時caustic mappingのfinite guardで拒否された。[失敗原本](../artifacts/ocean-geometry-detail/beach-camera-preview/live.json)。ViewだけでなくBoundaryも変更していたため、Cameraの原因と断定しない。低Sun／RMS.18のwide受光fieldにある沖の石で、source地点では浅くactiveでもrayの終点が低い地形になる条件が、既存1m/axis残差包絡を越えた可能性がある。bad texel／拒否理由は未取得、原因確定ではない。後続のfocused確認は同Source・Time0でBoundaryだけLegacy／SurfaceMatchedを比較し、必要ならVirtual／Gridを独立に分ける。source位置・Normal・source／hit高さ・ray・target残差・拒否理由を診断し、上限増大やtarget clampで失敗を隠さない。今回は通常沿岸設定のRunupで表示を完了し、追加の修正・全回帰は行わない。

## 2026-10-09の青い昼空への調整

夕焼けに見えるという指摘を受け、通常Sceneの既定を`LightingPreset ClearDay`へ変更した。従来RunupはSun高度約9.21°、昼設定は同方位の55°。Mie散乱.2e-6/m／吸収.025e-6/m、複数散乱近似scale.35、地表albedo .12とする。純物理のv1／v2では低空の灰色感が残ったため、v3は物理大気から作った上半球Cubeへ明示chromaticity blend .7／radiance gain1.35を施す。grade前のluminanceを保ち、地平線へsmooth fade、下半球と白い直射Sunは維持する。この色調整は純物理の散乱精度改善と区別する。

同じowned `SkyRadiance`を画面・反射・IBL・雲ambient・水底環境光へ接続した。Sun／雲のdirect照明／空気のphysical輸送は共通AtmosphereModelを使う。`GoldenHour`は従来Scene設定、`ReferenceView Clearwater`は比較用Sun31°と従来の未調整大気を優先する。wrapper引数、保存run条件、Inspectのrequested／resolvedと係数を追加した。追加Pass／Buffer／History／Engine DLL Buildなし。

Source-v3／既存product-live-v2を使い、前回と同じRunup／Scene／Static Camera／動くclockで実GPU120frame／共有Present120を完了した。24Pass／4History、producer1920×1080／Swapchain1440×810 scaled、通常画像転送0、native全回収・failure／cleanup無し。明示Capture30枚は表示用でFPS測定へ使わない。Source23入力は現制作Sourceとのhash一致を確認。最終候補Compile約1.04秒で、Cook／Device初期準備の待ち時間とは分ける。

[昼空の実画面1920×1080](../artifacts/ocean-clear-day/coast-preview-v3/consumer/aureole-120.png)／[実行と回収receipt](../artifacts/ocean-clear-day/completion.json)／[最終Source Inspect](../artifacts/ocean-clear-day/inspect-clear-day-v3.json)。v1／v2の中間表示は`artifacts/ocean-clear-day`に保持する。低Sun＋SurfaceMatchedの既知mapping guard残務、B1以後の海制作残務、容量／長期60の未認証は継続する。

## 2026-10-09の高い斜め見下ろしカメラ

ユーザーの構図指定に従い、Runup／SceneのEyeを(-2,1.85,8.5)から(-2,4.5,8.5)m、look directionのpitchを-.23から-.28rad（俯角約16.04°）へ変更した。yaw-.10rad／縦FOV54.43°を維持し、海を広く捉えて空を上部・海岸を前景下部へ残す。Clearwater・他Viewの既存poseは維持。InspectのcameraEyeX/Y/ZとcameraPitchDegreesで実値を取得できる。cameraPitchDegreesは下向き正の俯角で、Eyeへ向かうForwardCamera.ViewDirectionから計算する。

Source-v1／既存product-live-v2、前回同様のClearDay／Static Camera／動くclock／Grid／Sharp／FineWave Temporalで実GPU120frame／共有Present120を完了した。producer1920×1080・Swapchain1440×810 scaled、通常画像転送0、全回収、failure／cleanup無し。候補Compile約1.10秒、Engine DLL Buildなし。明示Capture30枚は構図確認用で性能測定に流用しない。[実画面](../artifacts/ocean-elevated-camera/coast-preview/consumer/aureole-120.png)／[実行receipt](../artifacts/ocean-elevated-camera/completion.json)／[Camera Inspect](../artifacts/ocean-elevated-camera/inspect-camera.json)。現海域は既存の有限格子のままで、一般広域海／LODの完成とは区別する。
