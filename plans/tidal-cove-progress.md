# 海の統合Scene — Tidal Cove（10.57）

2026-10-08、10.59後の品質再調査により、今後の制作順・依存・代表動画の受入条件を[海の参照品質ロードマップ](ocean-reference-quality-roadmap.md)へ具体化した。現計画の機能一覧だけで参照品質を保証しない。主波の実高さと浅瀬での減衰、岸の水位／遡上、微細泡、材質・照明、Scene反射／caustics、連続水中視点を追加・再優先する。下記の10.57／10.58時点の設定・確認・次工程は履歴として維持し、最新の湿り保持実装は[10.59進捗](material-fields-and-coast-progress.md)を参照する。

2026-10-08の「次は1の統合Scene制作」に対応する。10.56の成功済みsuiteは繰り返さず、公開C#による一つの海Sceneと移動Cameraの代表確認を行う。

## 対象

- 岸の地形／岩／桟橋、choppy FFT、owned海底深度による波減衰、岸泡と有限wake。
- 同SourceのSky／太陽／Cloudと反射、空気側屈折・水深の色。
- world泡／旧頂点／packed Surface／HDRの4 HistoryとFrameTransient。
- 同じSceneの別水中構成（平均水面RGB輸送）。
- Live C#変更、宣言済みPassの数値更新、owned保存、GPU共有1080p描画。

入口は[Sample README](../assets/showcase/tidal-cove/README.md)。海固有APIは既存[制作契約](../spec/ocean-rendering-priority-v1.md)、History／精度／寿命は[10.56契約](../spec/foam-motion-console-v1.md)を使う。既存Pass／Resource／History／保存／容量上限は変更しない。

## 確認状況

主要経路確認済み（Windows CoreCLR）。原本は `artifacts/tidal-cove/`。GPU確認のBuildは `product-v5`、警告0／エラー0。保存・表示のextentを分離した後、最終Sceneの `moving-1080p-v2` と `underwater-v2` は正常終了した。最終 `product-v6` も警告0／エラー0でBuild済み。v5後の実行コード差分は共有setterを呼ぶ2行のCRLF→LF整形のみで、GPU確認の再実行はしていない。Source／製品hashと完了判定は `source-final.json`／`product-fingerprints.json`／`completion.json`。

海上はFFT32・固定96セル格子・振幅の全時刻上限1.2、海底深度33×33、泡／event field128×128。21 Pass、4 History、owned485,448bytesで既存512KiB内。6回のworld逆写像は位置残差／正JacobianのGPU guardを維持する。水中は同じterrain／Sky／Cloudのwater除外Layerを使い、owned287,325bytes。単一FFT帯域の代表Sceneであり、2帯域LODの全構成を同時に認証したものではない。

最終海上の180 frameでCamera179変更、時刻値540更新、4 Historyは全てgeneration1のまま181成功frame。通常producerの画像readbackは各Drawで0を検査し、最後のconsumer Presentも画像readback／CPU画像転送0。1920×1080のproducer出力をGPU共有し、表示windowのSwapchainは1440×810への縮小表示。consumerの明示Captureは1920×1080で、通常費用から分離する。海上／水中のactual PNGは各 `consumer/aureole-*.png`。

`moving-1080p-v2/measurement.json` はGPU Profiler有効・固定animationStep1/60・初期32frameとCaptureを除いた147点。Source＋PostのGPU stage観測は中央値9.682016ms／p95 12.740224ms／最大14.324384ms、producer wall中央値9.9259ms。Scene／値更新のhost準備は中央値0.8597ms／p95 2.1157ms。producer native peak752.32933MiB、consumer peak33.22266MiB。論理Deferred／Storageの各256MiB上限とnative peakは別の数値。振幅も変更したため、v1との差を時刻更新APIだけの改善率とはしない。短いqueryとhost応答を長期60FPS／物理scanoutの証明にしない。

`reload-v1/reload-check.json` は同host・調整前SceneのC#失敗候補→旧revision1のPlay／Capture継続→正しいSource復旧→revision2の共有再接続／Captureを確認。Sourceの元bytesを復元し、2producer owner／consumer／ALCを正常回収した。最終Sceneは海上owner568／568・水中owner477／477、consumer各23／23でlive0／allocation0、NT handle各9／9。別run・台帳の件数を独立資源寿命総数へ合算しない。

## 実装した接続と残務

公開 `IRenderLiveParameters` が同じelapsedで `Frame` の後、候補初回／通常Drawの前にPass数値を更新する。`ForwardRenderer.SetShaderParameters` と従来sessionはIR・Stage・Clock・sample・所有handle・受理Shadow検査を共用する。検査にplan全体のExport／Inspect複製は要らない。固定eventは公開Time parameterだけを更新し、毎frameの全slot再packを避ける。旧Live moduleの契約を維持し、Cook／native再作成を通常frameへ追加しない。

保存は明示 `--save-size 256x144` のowned宣言と実1080p表示を分離する。直接1080p extentでのDPV保存上限は変更しない。`--save-pipeline` はopt-inで、保存を要求しない既存Liveに追加の容量条件を課さない。起動／再現入口はSampleの `run.ps1`。

少数画面の目視では海底／屈折／岸泡／太陽とSkyの表示を確認。広い灰色のSky／Cloud反射、FFT32の細部、屈折先Depth／fallback境界に見える斜めの色差は後続の画質調整へ残す。一枚の見た目だけで境界原因を断定しない。wake60秒／ring24秒は有限の受理snapshotで、連続boat sourceではない。海上から水中への同一rendererの切替・変形水面exit／TIRは認証していない。

失敗原本 `smoke-v1`（Layer API接続のCompile）、`smoke-v2`（12反復Shaderが1MiBを超過）、`smoke-v3`（1080p extentの旧DPV保存拒否）は保持。API接続修正、6反復への縮小、保存extent明示で解消し、上限／残差guardを緩めていない。成功済み10.56 suiteは再実行していない。

全海構成のGravityGate Consoleへの接続、一般LOD／clipmap、breaking／TIR／physical caustics／spray、長期60FPS、Native全GPU／SDK／他Targetの完成とは区別する。

追加した共通APIの契約は[Live制作の数値更新と明示保存](../spec/render-live-parameters-v1.md)を参照する。

## 画質目標と次の制作順（2026-10-08）

ユーザー指定の品質目標は[Hajime Tsui氏の海岸シミュレーション映像](https://x.com/hajimetwi3/status/2104381179151753464)。ブラウザで海上・波打ち際・水中・水滴の場面を確認した。参照映像の内部実装・物理精度・性能は未確認であり、投稿本文や公開promptの要望を本エンジンへの個別実行指示として扱わない。10.57の機能接続・主要経路確認と、この映像に近い画質の達成は別である。現状のTidal Coveは画質目標に未達。

|順|制作課題|現在の不足と進め方|
|---|---|---|
|1|白い岸帯・屈折境界の解消|岸泡は水深.01〜.8mの帯へ常時生成し、勾配.17の浜では約4.65m幅となる。生成2.4／減衰.4と定数白色の合成も広い白帯に整合する。泡fieldの寄与を分け、幅・生成・減衰・疎密を調整する。斜めの色境界は屈折先Depth／fallbackなどの仮説を表示比較で切り分けて修正する。|
|2|細波と反射のきらめき|FFT32の単一帯域、最短波長2.5m、浅瀬の変位減衰では細部が不足する。大波と独立した短波／pixel法線を公開制作から接続し、反射・屈折で同じ法線を使う。距離に応じたfilter／roughnessと太陽反射を整え、必要な近傍地物には既存SSR／Probeを接続する。|
|3|砕波・遡上／引き波・濡れ砂|水深だけの泡帯を、波のcrest／岸への到達と連動する生成・移流・消散へ拡張する。濡れた領域の保持／乾燥と材質変化を構成する。岸の波高増加や砕波は現在の単純減衰と区別し、表現モデルを追加する。|
|4|空・照明・地物の質感|現在はSky face8、Cloud8 step、geometry Shadow無効、砂以外は定数材質中心。晴天／雲の明暗、露出・出力、接地影、岩・木・砂のtexture／normal／roughness、遠景の大気を調整する。既存能力の未接続と、新しい能力の不足を区別する。|
|5|浅瀬／水中の光と連続視点|水深吸収・RGB輸送はあるが、caustics、変形水面の出口／TIR、海上と水中の連続切替は未対応。同じ波・太陽・海底に整合する表現とcamera通過を順に追加する。|
|6|景観と演出|海岸の素材・地形・植生を整えた後、魚・鳥・spray・レンズ水滴を追加する。これらの装飾だけで水面と岸の画質不足を解消した扱いにしない。|

標準C#のShader／Pass／Resource／Historyによる制作を維持し、必要な汎用APIは公開境界に追加する。エンジン内部のSample専用分岐、既存容量上限の無条件引上げで画質を成立させない。保存容量に合わせて全Sceneを低品質へ固定する政策も見直し対象とする。

完了判断は、浜辺・浅瀬・沖・水中の代表視点で、波／Cameraが動く短い映像を参照と見比べること。白い帯・接続境界・ちらつき・残像の有無、水の細部／泡／濡れ砂／反射の見え方とGPU費用を確認する。GPU数値・回収passedだけでは画質完成としない。今回の画質レビューではコード変更・Build・GPU suite再実行は行っていない。

## 計画3の制作基盤と依存（10.58の確認）

濡れ砂を完成させる前に、**一般Compute field→Materialの公開bindingとCompute→Deferred依存**を整備する。10.58時点のMaterialはstorageBufferを受け取らず、同G-buffer Lightingもnumeric fieldを受け取れない。後段Colorで砂を暗くするだけではroughnessと直接光／IBLの応答、他Layer／反射の整合を変えられない。10.59でMaterialのfield接続と湿り保持／乾燥を実装した。[公開契約](../spec/material-fields-and-coast-v1.md)／[実結果と性能の優先順](material-fields-and-coast-progress.md)を参照し、下記の未対応・次工程は10.58時点の提案として読む。

最小構成は同ownerのRetained fieldをMaterialへsampleし、形式・寿命・依存・GPU同期・owned保存・失敗旧版保持を公開境界で検査する経路。Camera Depth／G-bufferを沿岸fieldの入力にせず、FFT／terrain／clock／旧Historyから作り、循環を避ける。同じwetnessで砂BaseColorとRoughnessを変えたG-bufferをmain／背景Layerで使う。

現在の4Historyを増やさず、泡Historyをopt-inの沿岸record `(foamCoverage, wetness, completedTime, valid)`へ置き換える。泡はflow donorから移流し、砂の湿りは同world texelから更新する。濡れ砂を泡と一緒に移流しない。旧泡record `(coverage, time, reserved0, valid)`とsamplerの検査は維持する。

`WorldBathymetry`は非負深度で乾いた地面高さを失う。遡上水位との交差には共通の符号付きterrain高さ／勾配が必要で、既存保存形式を変更せず一般HeightFieldかゲーム側の共通terrain式を追加する。波到達→泡生成→後退→湿り保持→乾燥を同じ水位に一致させ、Geometry・法線／接線・全時刻boundsと正Jacobian／逆写像の検査を維持する。最小の近似表現と浅水流体solver／折れ返る砕波は区別する。

現状の固定damp材質帯は湿りHistoryではない。完了判断は、到達・後退・乾燥の動画、Camera変更でfieldが移動しないこと、同時刻保持、cold復元と失敗旧版保持。これらは今回の1・2の画質修正とは別の次工程とする。

## 画質制作の初回実装・確認（10.58）

2026-10-08の「計画書にしたがって作業して」に対応。順1・2の初回改善を実装し、同じSceneの空・地物照明（順4）も接続した。**参照動画の品質には未達**で、順3・5・6の完成を意味しない。実装は標準C#の公開Shader／Pass／Resource／Historyを維持する。

- 岸泡sourceをdepth .015〜.34mへ狭め、同FFTの波高・岸への到達、world疎密と消散へ連動。生成1.5／減衰.95、foam色／coverageの調整により、以前の広い白帯を緩和した。
- 新しい公開 `WaterSurfaceAuthoring.BuildAuthored`／`WaterSurfaceAppearance` からworld法線・泡coverageを組み立てる。opt-inの屈折はray方向の検索距離とtexel中心Depth復元を使い、画面端・ray残差のconfidenceで受理側とfallback側のBeer–Lambert radianceを混合する。厳密なbehind-water検査を維持する。境界の完全解消や画面外の屈折を完成扱いしない。
- FFT64／最短波長2m、8方向の短波・phase warp・footprint filterを追加。Signal・Color・反射は同じdetail法線／時刻を使い、GGX太陽反射を構成する。N32→64は2蝶段の融合により同じ7field Pass。振幅の全時刻上限1.2、Seed23、contracting水平変位、6反復の残差／正Jacobian検査を維持する。
- Sky face16、Diffuse8／Specular16、MieとSunの調整、密度の3scale noiseを追加。16×8×32の64KiB雲照明LUTは同じ密度factory／Mediumから一度準備し、WhenInputsChangeで再利用。可視雲はhalf resolutionのpaired S/T・16step、反射は同LUTの8step。固定2048／PCF1の太陽Shadowを両Lightingへ接続し、岩／桟橋等をcasterにした。雲の積分段差と粗い地物・影の品質は残る。

公開契約・最小例・診断入口は [水面の法線・泡と屈折confidence](../spec/water-surface-appearance-v1.md)。Catalog v56／21契約／30,865bytesから発見できる。通常frameのClock更新は構造変更・Cook・native再作成を伴わず、4Historyを保持する。細波の前時刻法線をTemporalへ接続したものではなく、一般のちらつき／残像品質は残務。

### 検証と実費用

原本は `artifacts/tidal-quality/`。最終エンジン `product-v4` のBuildは警告0／エラー0。focused `api-gpu-v1` の10確認passed（finite Signal／clear画素のidentity法線、compiler-free cold保存一致、Cookなしの両Pass数値更新、NaN候補の旧版保持、通常画像転送0、正常回収）。`catalog-api-v2` は水面／FFT CPUとCatalogの92確認passed。成功済みの全GPU suiteは再実行していない。

最終 `moving-v3` は固定animationStep1/60・180frame、1920×1080 producer／1440×810縮小共有Present。Camera179変更、数値1,080更新、24Pass／4Historyは全てgeneration1・181成功frame。通常表示の画像転送0、producer614／614・consumer23／23・discovery76／76、NT9／9、outstanding0／ALC0、live0／allocation0。回収台帳の件数は独立した寿命総数へ合算しない。水中 `underwater-v1` は新Sceneの代表24frame／Camera23変更を別構成で確認し、通常画像転送0・producer518／518／consumer23／23・live0／allocation0／ALC0で正常終了した。

`moving-v3/measurement.json` はGPU Profile有効、warmup32frameと明示Captureを除いた98点。Source＋Post GPU stage中央値**14.379072ms／p95 18.5406128ms**、frame span中央値12.88712ms、producer wall中央値14.8148ms。producer native peak832.26474MiB、consumerの別peak33.22266MiB。論理256MiB上限と全native peakを分ける。安定60FPS／長期Present／物理scanoutは未達・未確認。

10.59の訂正: 上記GPU stageは生成Geometryの先行ComputeとSource最初の区間を重複計上していた。旧原本は保持する。同じ98点のraw timestampを整数64bitで再集計すると、最初のFFT→最後Postの中央値12.9534ms／p95 17.0770ms／最大19.9149ms。[訂正原本](../artifacts/coast-material-fields/old-periodic-capture-corrected.json)。当時の3frame毎Captureを通常表示性能へ流用しない。新しい計測は周期Captureなし／Profileとtrue NoProfileを分けて記録する。

同じ固定clock・180frame・3frame毎Captureの調整前 `moving-v2` はGPU中央値17.299696ms／p95 22.4935376ms。反射雲16→8stepとShadow1024→2048／bias変更を同時に行った最終値との差であり、純粋な一要因比較ではない。反射Pass中央値は5.801472→2.506752ms。10.57の9.682msとはScene／画質／Productが異なり、画質追加が無料になった扱いにはしない。

実GPU連番PNGから [3秒の比較用GIF](../artifacts/tidal-quality/moving-v3/tidal-cove.gif) と [1920×1080の最終画面](../artifacts/tidal-quality/moving-v3/consumer/aureole-180.png) を作成した。GIFは960×540・診断Captureの抽出で、20frame/s相当の再生は実行FPSの証明ではない。録画費用は通常表示の計測から分ける。

### 保存と次の工程

8step／FFT32の途中構成 `smoke-v3` はowned520,857bytes／4History／22Passで512KiB内。16step雲LUTを含む `moving-v1` はGPU準備後に `DEV_PIPELINE_SIZE` で保存を拒否した。Sampleの保存は `-SavePipeline` の明示要求へ変更し、既存DPV／Shader／Pass等の容量上限は増やしていない。最終高品質Sceneはsource＋Cook cacheで起動できるが、**全Sceneのowned保存・compiler-free復元は大きいAsset／Shader bundleへの拡張が残務**。保存に合わせて通常Sceneを一律低品質へ固定しない。

`smoke-v2` のNative式の複雑度拒否は式分割、`smoke-v4` のLUT atlas1024拒否は512幅への明示設定で解消した。失敗原本を保持し、いずれも正常回収。検査上限を無条件に引き上げていない。

次は上段「計画3の制作基盤と依存」の一般Compute→Material接続と沿岸field、その後に遡上／引き波・湿り保持／乾燥を実装する。雲の段差、近傍地物のSSR／Probe反射、砂・岩・木の素材、変形水面exit／TIR／caustics／連続camera、景観演出、Consoleへの高品質Scene統合は後続。順1・2も一般の画質完成ではなく、明瞭な境界／規則的な筋の残りを映像で継続評価する。
