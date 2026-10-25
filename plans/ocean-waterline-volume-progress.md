# 水際の泡厚み・細かな気泡：実装と検証状況

2026-10-11。[制作仕様](../spec/ocean-waterline-volume-v1.md)。[前工程](ocean-waterline-edge-progress.md)の先端泡は位置と孔が見える一方、薄い膜状の印象が残った。先端の実Geometry厚み、泡専用の細泡照明、既存輸送materialによる年齢応答を順に追加し、最終GPU対象stage-v5／Engine v2を900Frameの移動Cameraで実行した。[実水際の拡大GIF](../artifacts/ocean-waterline-volume/recording-v5/waterline-focus.gif)／[全景GIF](../artifacts/ocean-waterline-volume/recording-v5/preview.gif)。先端の丸い盛上がりと明暗は確認したが、細泡の規則性・灰紫の薄膜に見える区間が残り、狭い白い泡縁の全長・参照品質や安定60FPSは未達。

## 実装した接続

- Geometryでrim／尾部relief／fold前のFilm depthと地表から先端支持を求め、最大5.5cmの丸い高さと積微分を追加。同支持・unlifted depth・rim高さ・地表高を同producerのFloat4 companionへ保存する。
- 公開`BuildWithVertexField`／`Field.Sample`で、同frameの実raster SurfaceUvと公開三角形を使って表示側へ接続する。旧`Build`とGeometry ABIを維持し、追加producer Pass／Historyは0。
- 75mm／32mm、4mm／1.5mm相当のC2閉capとbounded cavityをFoamRadianceへ接続。同Sun／Sky／geometry Shadow、同Bands footprint政策を使う。水Normal／Snell／SSRは変更しない。
- 先端の孔は既存mean age／material coordinateを使い、erosion .25〜4秒・loss.35、split .25〜3.5秒・loss.30。失効座標は現在の局所UVへ戻す。細泡の半径はglobal clockで連続変化し、gas Historyは追加しない。
- edge出生は持上げ前のFilm／flowから既存Coast Historyへ注入する。Continuous＋Materialで未使用flow exportだけを省き、simulationのflow advectionは維持する。
- 公開`SurfaceCoverageFromFoam`で最終光学泡からFilm合成coverageを補う。coverage三variantの排他と有限性検査を明示し、追加resourceを作らない。

companion599,072 bytesから未使用export524,288 bytesを差し引き、論理容量は+74,784 bytes。native allocationの実測値ではない。最終候補は24作者Pass／4History、Native32／nodes4096／resources8、Graph96の既存上限内でGPUに受理された。

## Buildと限定CPU確認

[Vulkan Build v1](../artifacts/ocean-waterline-volume/vulkan-build-receipt-v1.json)は、受理済み233入力から3既存入力変更＋1追加の234入力を凍結した隔離offline Build。Vulkan DLL／PDBの2製品を再Buildし、非VulkanのEngine／Live17製品はhash一致で再利用した。警告0／error0。全root Buildやruntime19製品の完全再利用と記録しない。

[実C# focused probe v1](../artifacts/ocean-waterline-volume/probe/receipt-v1.json)は27確認passed、Cook2／cache hit2。公開補間の端点・両三角形・共有対角、不正UV／NaN／lane不一致、所有者とbinding、ComputePairのfield extent／Geometry ABI、旧Build graph、coverage三variantの排他を確認した。旧成功suiteは反復・合算しない。これはv1 DLLに対する限定CPU／小Shader Cookであり、実Scene・Device・GPU・画質の認証ではない。

v4の実GPU前検査後、公開`FoamCoverageWithVisibility`を追加した。既存water maskを受け、旧`FoamCoverage`と排他。ゲームの`Graph.When`でstrict vertex-field samplerをactive water内だけ実行する。v1の27確認をv2製品へ付け替えず、最終[probe v3](../artifacts/ocean-waterline-volume/probe/receipt-v3.json)を実v2 DLLで実行して29確認passed／Cook2／hit2を得た。

| 最終製品の確認 | 状態・追記欄 |
| --- | --- |
| Engine v2隔離Build／凍結hash | [Build receipt](../artifacts/ocean-waterline-volume/vulkan-build-receipt-v2.json)、19.59秒／警告0／error0。234入力、非Vulkan17製品再利用／Vulkan2製品再Build。DLL SHA256 `f6a850fb89c6f07c7eb571b80516b358554ed54f7d2d5dfa4b38ec3e03bdaeeb` |
| v2対象の限定probe／追加callback排他 | 29passed、同Vulkan hash。独立probe Build3.96秒／警告0／error0。旧DLLがCandidateAssemblyFilesで先に解決されたprobe問題を明示HintPath限定で修正し、失敗logと[参照監査](../artifacts/ocean-waterline-volume/probe/reference-audit-v3.json)を保存 |
| 最終GPU対象game stage／Compile | [stage-v5](../artifacts/ocean-waterline-volume/stage-v5/freeze.json)、24入力／16C#。Live Compile1,593.9307ms／error0 |
| Shader／Graph上限 | 最終候補のGPU受理を確認。既存Native32／nodes4096／resources8／Graph96を変更しない。最終runの新Cook1／compiler開始1／disk hit30と、書出IR1を全使用Shaderの独立検査件数へ加算しない |

公開後の[stage-v6](../artifacts/ocean-waterline-volume/stage-v6/freeze.json)は、Inspect説明の`continuousFoamCavity`／`waterlineFoam`二つの文字列だけを実装と一致させた。24入力のうち変更はModule.cs一つで、描画recipe／数値／製品はstage-v5と同じ。[CPU Inspect v6](../artifacts/ocean-waterline-volume/inspect-v6.json)はCompile1,357.1822ms／error0。v6のGPU再実行は行わず、実測・動画はstage-v5に紐付ける。[最終hash・出所監査](../artifacts/ocean-waterline-volume/completion.json)へ各scopeを記録する。

## 失敗原本と評価の区別

stage-v1のCPU Float2型エラー、stage-v2のColor生成Sourceでのundefined UV、stage-v3の`GRAPH_BOUNDS`は修正前の原本を保持する。Build成功を、これらのゲーム候補のGPU成功として扱わない。

[stage-v4](../artifacts/ocean-waterline-volume/stage-v4/freeze.json)／[coastsun-v4](../artifacts/ocean-waterline-volume/coastsun-v4/live.json)は900Frame／Moving／Profileを要求したが、Signalの`PIPELINE_NONFINITE_RESULT`で前検査を拒否され、Presentは0。clear／別object由来のSurfaceUvをeagerなstrict samplerが読んだことを修正対象とする。要求900Frameを900Presentや実動画の成功へ読み替えない。

最終候補v5は既存water maskと`Graph.When`でreaderを囲み、900Frameを完了した。範囲外UVの許容や、非有限値のclampによって成功扱いにする変更ではない。v4の失敗条件・製品・Sourceを保持し、新製品と新stageの実行証拠を別に記録する。

## 最終GPU・画質・性能

[性能原本](../artifacts/ocean-waterline-volume/performance-v5.json)／[実run](../artifacts/ocean-waterline-volume/coastsun-v5/live.json)／[録画入力と条件](../artifacts/ocean-waterline-volume/recording-v5/recording.json)。warmup30とCapture frameを除いた725件を集計し、Capture隣接frameは残る。GPU stageは共有publication copy／Presentを含まない。

| 確認項目 | 結果・根拠 |
| --- | --- |
| 最終stage／runtime製品／run | stage-v5／product-live-v2／coastsun-v5。原本・hashを保存 |
| 実1080p producer／共有Swapchain寸法 | 1920×1080／1440×810 scaled表示 |
| 実Present／Camera更新数 | 900／899、Camera Moving |
| 通常image readback／CPU画像転送 | 0／0bytes。要求Captureは別経路 |
| Pass／History世代 | 24作者Pass／4History、各世代1 |
| producer／consumer／共有handle回収 | 全owner live0、producer822生成／822破棄、consumer25／25、共有NT handle9／9、consumer終了確認、retired context0 |
| 厚み・細泡・孔・前進／後退 | 実111Capture（sequence240〜900、animation clock4〜15秒）をGIFへ。丸い隆起、細泡明暗、泡の残留・孔の変化を確認。300／360／366／372／600／606／780の別読み取り評価も、整列した粒・灰紫の薄膜・滑らかな先端の区間を指摘。細い白い泡縁の全長や不規則な泡群の品質は未達 |
| GPU stage中央値／p95／最大 | 25.102592／27.005408／28.719424ms、725件。安定60未達 |
| Draw wall中央値／p95／最大 | 29.3862／35.5036／49.3316ms |
| native allocation／producer peak | 861,841,920bytes。前工程861,767,072bytesとの差74,848bytesは別長さrunの実確保差で、論理差74,784bytesと区別する |
| 初回Present待ち／ゲームCompile | 69,268.6066ms／1,593.9307ms。候補準備とGPU初期化をCompile時間へ混ぜない |

再現手順は[隔離helper README](../artifacts/ocean-waterline-volume/README.md)と各runの条件／凍結receiptを使う。新しいstage／run番号を選び、既存Cook cacheの再利用と新Cookを区別する。GPU stageは共有copy／Presentを含まないため、実表示の60FPSと同一視しない。

2026-10-11のユーザー依頼による整理では、最終GIFに使わないsequence240未満の40PNG、終了した隔離Build／probeのobj等、過去の不要consumer traceを削除した。最終録画入力111PNG／GIF／凍結source／製品／receipt／失敗候補の原本は保持。31性能ログは元のpath・長さ・日時・SHA256を保ってNTFS圧縮し、完全重複81PNGと非Vulkan17製品は参照pathを保つハードリンクへまとめた。[整理記録](../.cache/cleanup-20261011/cleanup-summary.json)。整理前の全151Captureのうち初期40枚は現在の保持対象ではなく、過去receiptの取得時点と区別する。描画変更・Build・GPU再実行は行っていない。

前工程のGPU中央値24.186880msから今回25.102592msへ増えたが、480／900Frameの別runであり厳密な性能pairではない。速度改善は主張しない。GIFは実Captureを100ms間隔で並べたanimation clock再生で、frame補間0。wall-clock FPSや60fpsちらつき／残像の解消証明ではない。

次は、狭い先端帯の白さと崩れる輪郭を優先し、world cellに整列した細泡を不規則な複数径の群へ改める。輸送material座標との一体化・生存期間ごとの破裂、先端のより細かな実形状／内部陰影を仕上げる。現在のcapは局所照明近似、保存状態は既存mean cohortであり、独立泡体積／gas／合体・破裂／sprayの完成とはしない。参考品質、安定60FPS、一般surface metric／connected front、完全owned8MiB・SDK／NativeAOT／他Target・全rootの残務を保持する。
