# 細波の時間品質・全輝点Lens PSF・比較と軽量化

2026-10-09、描画制作10.76。ユーザーの4「細波・きらめきの時間品質」、5「全輝点のPSF応答」、6「条件をそろえた比較と軽量化」を実装・比較した。10.75の[前方投影caustics・屈折境界・素材](forward-caustics-seabed-progress.md)を再利用し、標準C#の型付きShader／Pass／Resourceで制作する。Sample専用Backendや固定Pass列は追加しない。限定400確認、同1080p GPU pair、静止／移動の旧・新4録画を完了した。Clearwater相当の画質、ちらつき・残像の解消、安定60の受入とは区別する。

## 実装と選択

- [細波・時間品質](../spec/fine-wave-time-quality-v1.md)：8解析波を保ち、非等間隔の波数・方向・独立した固定位相へ変更。宣言1/60秒の対称box露光を係数へ事前適用し、同じ高さから勾配とHessianを求める。6mmの最小footprintとgrazing filter、失われた空間／露光の勾配分散を同じ反射・Sun glintのroughnessへ接続する。Legacyの係数・位相式・roughnessを保持し、全画面Temporalの閾値やHistoryWeightは変更しない。
- [公開Lens PSF](../spec/lens-psf-v1.md)：有限polygon pupilのCPU Fraunhofer DFTからRGB kernelを作り、公開Color Passで全HDR輝点へ畳み込む。水面のきらめき、灯り、可視太陽が同じ応答源になる。`HDR − f·bright + f·PSF(bright)`として明るい成分を再配分し、alphaとworld Historyを保持する。Low25／Balanced49／High57 tapsの有限支持で、旧Lensの1Passを置換する。
- [水の光学共通値](../spec/water-optical-term-reuse-v1.md)：明示`ReuseOpticalTerms`でfallback／acceptedのBeer-LambertとFresnelを共有する。[Grid gatherの共通座標](../spec/grid-gather-coordinate-reuse-v1.md)：明示`ReuseGatherCoordinates`で候補base indexを一度宣言する。両者の公開既定false・旧生成経路を保持し、同値な候補順・数値検査・失敗旧owner保持を維持する。CSEが既に共有していればGPU短縮は保証されず、採用効果は同Productの実測で判断する。
- [屈折だけのBaked height](../spec/seabed-refraction-boundary-v1.md#屈折だけの明示baked-height候補)：同Atlasの空き128²領域へRG16高さを格納する。fallbackの高さ補正だけを1sampleへ置換し、domain境界はExactとblend、causticとradiance勾配はExactを維持する。追加Pass／Resource／History／Texture bytesは0。7.81cm cellの平均・補間により石の形状誤差があるため明示opt-inに限定する。

既存32Native／4096node／8Shader resource、24Pass／4History、Graph96資源、numeric／owned保存上限を固定する。細波は追加Pass／History／textureを持たず、PSFは既存Lens Passの置換、光学・gather共有も既存Pass内の宣言変更である。通常の画像readbackを制作へ戻さない。

`run.ps1`は全選択を明示し、requested条件を`run-conditions.json`へ保存してProcess envをfinallyで復元する。実装側の未指定既定とwrapper既定は次のとおり。

|選択|実装側の未指定／公開既定|wrapper既定|
|---|---|---|
|FineWaveQuality|Coherent|Coherent|
|LensMode／LensQuality|Legacy／Balanced|Psf／Low|
|OpticalReuse／GridCoordinateReuse|false／false（旧経路）|Legacy／Legacy|
|CameraMotion／ReferenceView|Moving／Scene|Moving／Scene|
|RefractionHeight|Exact|Exact（Bakedは検証候補）|

Legacy Lens、Low／Balanced／High、Legacy／Coherent細波、Static／Moving Camera、Scene／Clearwater構図、Legacy／Shared光学・gatherを個別に選べる。候補のCompile・検査・受理・実行を通してpresetを固定し、構造変更は候補全体として交換する。旧エンジンAPIのdefault null／falseを新recipeへ暗黙移行しない。

## 参照条件と有限caustic帯域

[比較条件の原本](../artifacts/ocean-time-glare/comparison-conditions.md)。ClearwaterはSurface専用で、Sun elevation31°／azimuth6°（0=-Z、正=+X）、眼高1.55m、yaw0／pitch-.72rad、vertical FOV64°を使う。Cameraだけを沖へ移し、中心rayとmean-water Y=0の交点で、同三角補間のGround水深1.6mを32回の有界bisection・誤差1e-5m以内へ合わせる。地形・53石の位置／mesh／素材と旧Geometryは保持する。この水深は石top、瞬間波高、Snell終点を含まない。Movingでは初期条件から従来のCamera運動が加わり、中心水深は一定ではない。

Static CameraはCamera運動だけを止め、波・泡・runup・causticのclockを更新する。時間品質比較ではFixedTimeを指定せず、同AnimationStepとCapture時刻へそろえる。固定時刻の画面と、静止Cameraで波が動く動画、時間更新＋移動Cameraの動画を分ける。

Clearwaterの水深1.6mは通常Sceneのcaustic source深度0超〜1.5m帯の外にある。この参照presetだけsourceを`.9〜2.2m`へ宣言し、nominal平坦rayを`1.55m`へ中心化する。receiver側は深度`1.0〜1.15m`でfade-in、`1.85〜2.2m`でfade-outする。通常Sceneの`.75m` nominalと旧帯域は保持する。source深度制限は投影先receiverまでの深度を直接保証せず、Packの各軸8cell＝1mの残差guard、4m ray／4march／6refinement、miss／帯域外のzero massを維持する。全時刻・全波・全receiverの包絡proofではない。現sourceはFFT height／slopeとfiltered解析細波を使い、実Geometryのchoppy変位・岸taper／runupへの完全な一致は後続。

## 確認範囲とSource／Product

Windows CoreCLRの親Live Buildは警告0／error0。限定確認は細波CPU／完全IR54、Grid125、Lens83、水光学94の計356項目passed。独立height有限差分／包絡、旧recipe保持、全値同GPU対照、拒否・旧版保持・通常転送0・回収の該当確認を各fixtureへ記録した。件数を一般画質・全Target・最終1080p Sceneの認証へ読み替えない。

Baked heightのCPU／IR44項目を追加し、計400項目。Exactの従来Atlas領域・完全IR／生成Source保持、Baked予約rectだけの変更、全marker／色空間／形式／範囲拒否、checked条件境界を確認した。[列挙点誤差](../artifacts/ocean-time-glare/height-run-v2/report.json)はcell edge／subcellのRMS2.74mm・最大60.62mm、石のtriangle edgeのRMS9.58mm・最大60.87mm。平均biasは後者約−4.19mm。これは列挙点の統計で、画面誤差や世界全域の上限ではない。標準はExactのまま保持する。初回fixtureのidentityが64hex BuildHashを満たさなかった失敗原本も保持し、fixtureをSHA256へ修正した。

原本は`artifacts/ocean-time-glare/`の`finewave-run`／`grid-run`／`lens-run`／`optical-run`とBuild log。初期baselineのゲームSource17file、新候補18file（12 C#＋6manifest）、Product19fileを区別して保持する。候補は追加の参照帯域調整を含む版を個別に凍結し、実runのSource hashへ照合する。[Product PDBのSource checksum](../artifacts/ocean-time-glare/built-source-checksums.json)はknown root overlayの製品境界で、純mainの認証ではない。並行変更やBuild後のSource差分は実Productと混ぜない。

## 性能・動画結果（親工程の追記欄）

同Product-v1／candidate-source-v2のShallows・FixedTime6秒・1080p producer／1440×810 scaled共有Presentを各120回。warm sequence20〜120の101件を比較した。全24Pass／4History、通常画像転送0と全process／Native／NT／export回収を確認。producerの定常native確保は旧3run874,649,824bytes、新細波＋PSF858,060,832bytesで16,588,992bytes（約15.82MiB）減った。既存24Passや数値予算の上限を変更せず、実確保の減少を観測した。明示Captureは最終固定画面だけで、warm GPU Query計測と区別する。

|条件|全GPU中央値／p95 ms|WaterColor ms|density ms|Lens ms|
|---|---|---|---|---|
|旧細波・旧Lens・旧計算|19.917／20.714|1.366|.671|.607|
|光学＋gather共有のみ|20.067／21.761|1.364|.672|.604|
|旧計算へ復帰|19.979／20.803|1.369|.675|.609|
|Coherent細波＋PSF Low|19.994／20.793|1.357|.671|.705|

共有opt-inは速度改善を確認できず、wrapperをLegacyへ戻した。同101件の旧／共有／旧復帰の最終Capture RGBAは全画素一致。新細波＋PSFは意図した画質変更で、同値な軽量化ではない。Lens単独の差は約+.097msだが、全GPUの小さい差から一般高速化／悪化率を断定しない。原本は[comparison-perf.json](../artifacts/ocean-time-glare/comparison-perf.json)。初回候補準備は旧74.48秒／共有86.64秒で、Cook初期費用は未解消。4run時は同じhidden参照browserを開いており、外部GPU活動を完全に隔離した測定ではない。以後のheight比較は参照tabを閉じ、別の同条件pairとして記録する。

複数presetを同時に変更した差を単一APIの改善率にしない。10.75のGPU時間・VRAM・候補準備数値は本工程へ合算しない。最後のheight比較、静止／移動動画と条件receiptは以下へ記録した。

### 屈折heightの同条件pair

final-source18file／Product-v1を固定し、参照browserを閉じた後のShallows・FixedTime6秒各120回。Coherent細波／PSF Low／再利用Legacyを共通に保ち、Exact→Bakedだけを変更した。[comparison-height.json](../artifacts/ocean-time-glare/comparison-height.json)で全GPU中央値20.043→19.635ms（約2.04%減）、WaterColor1.367→1.070ms（約21.72%減）。全GPU p95は20.665→20.640msでほぼ不変、最大は21.151→24.491msへ増えた。host Draw中央値23.243→22.769ms、producerの定常確保858,060,832bytesは一致。通常画像転送0、24Pass／4History、共有120Presentと全回収を確認した。

近似の速度効果は限定的で、前述の石の高さ差があるため標準Exactを維持した。Bakedを採用済みの画質改善、全体のばらつき解消、60FPS達成として扱わない。静止／移動の品質動画もExactで記録する。

### 参照条件をそろえた静止／移動比較

[実GPU比較GIF](../artifacts/ocean-time-glare/video-comparison.gif)／[最終RGB PNG](../artifacts/ocean-time-glare/video-comparison.png)／[録画台帳](../artifacts/ocean-time-glare/video-comparison-receipt.json)。左が旧細波＋旧Lens、右がCoherent細波＋PSF Low。上がStatic Camera、下がMoving Camera。両列でExact屈折／再利用Legacyと完全Scene／Sun／Camera条件を保った。太陽の角度・構図・平均水深は参照へ合わせ、Tidalの斜面・石・素材・波の振幅・露光は再現Sceneと混同しない。

同final-source18file／Product-v1、各240Frame・AnimationStep1/60・FixedTimeなし・NoProfile・CaptureEvery4。各runの実1080p PNG60枚、sequence4〜240をそろえ、平均15 captured fpsの4秒GIFへ縮小した。合計960Frame／240 Captureで、波やCameraの疑似Frame・補間はない。共有Swapchainは1440×810へscaled Present。GIFの256色・縮小は細部と色を失うので原本PNGも保持する。診断Captureのwall時間とGIFの再生速度を60FPS測定へ流用しない。

StaticはCamera変更0／parameter更新960、MovingはCamera変更239。全4Historyのepochを[1,1,1,1]に保ち、最終Frameは[241,241,241,241]。通常画像転送0、明示Captureだけを別計上し、各240Present／closed／全producer・consumer・discovery・NT・export・process回収とALC0を確認した。[comparison-video.json](../artifacts/ocean-time-glare/comparison-video.json)は完了検査の原本で、性能pairを作らない。

[CPU-only Source inspection](../artifacts/ocean-time-glare/reference-inspection.json)も同Source hashへ一致し、中心Ground深度1.6000011m、mean-water交点XZ約(-3.3,-7.476706)、initial Eye(-3.3,1.55,-5.709454)を確認した。これは平均平面・terrainの初期条件で、瞬間波高・石のtop・移動後の深度とは異なる。

実PNGの目視では新構成の輝点が細かく分かれ、反射の輪郭が変わった。一方、前景causticsは太くぼけた明暗で、参照の細い焦線は弱い。砂・石の細部／色の多様性、細波の方向の帯、石の水面側silhouetteの大きな歪み・分離片のような箇所は残る。屈折形状かalias／donor境界かは別診断を要する。raw連続luma差は波・Camera・geometryの変化を含むため、flicker／ghosting改善の数値認証にはしない。15fps Captureは60fps時の高周波時間品質も保証しない。

### 最終製品と追跡

[completion.json](../artifacts/ocean-time-glare/completion.json)／[provenance-final.json](../artifacts/ocean-time-glare/provenance-final.json)に結果を集約する。最終Scene18fileと現Sourceが全byte一致、製品19file、5PDBの現Source338文書と今回のCore7文書のBuild checksum一致・実行後Source差分0を確認。非出力generator仮想文書は変更済みSourceへ数えない。Catalog v77／21契約／ColorPlan27・全7Target32,544bytesを記録する。純main／全回帰／他Targetの認証ではない。成功済みsuiteや旧工程を一括再実行していない。

## 残務

8解析波は有限のappearance spectrumであり、参照の広帯域FFT微細波・全方向の統計・浅瀬solverの完成ではない。実Camera shutter／完全投影footprint、anisotropic反射、water専用reactiveとmoving first-personの残像・screen donor切替、caustic source形状の一致・全時刻包絡／LOD／splat時間品質を別に進める。

PSFは有限tapと3波長の近似で、広い100tap超filter、画面画像のFFT畳込み、完全な連続PSF／レンズ収差／off-axis・未描画offscreen光源は未対応。全Clearwater映像品質、完全owned8MiB保存、長期安定60、一般Scene／LLM制作評価、NativeAOT／SDK／他Targetは未完了。
