# 動く実波面と閉泡の部分水没

2026-10-11。**水上Cameraで見える閉泡の部分水没を実装し、代表GPUと海岸Sceneで確認した。** [前工程のCPU閉泡Motion](ocean-foam-motion-progress.md)に続く、[同frame波面と閉泡の契約](../spec/ocean-foam-submersion-v1.md)／[公開Deferred Layer Depth・Identity](../spec/deferred-layer-identity-v1.md)。

## 目的と今回の範囲

既存の主Deferredは現在の変形水面・CPU閉泡・地面を描き、背景Layerは水Object1だけを除いた同じSceneを描く。この二つの実Depthにより、水が泡より手前にある部分と、空気側へ露出する泡を区別する。CPUの平均水位、近似packet高さ、fold後のworldXZを単一高さへ逆変換する方法は使わない。

今回の不足は、背景の泡donorを静的海底のreferenceと比較して拒否することと、薄いFilmのcoverage合成から未加工の白泡を戻してしまうことだった。水上Cameraから見える同frameのsurfaceへ、現在の泡の表面identityと既存光路を接続する。CPU泡の出生・形状は作者のWash／terrainに従うままで、波面との接触solverを新設する工程ではない。

## 公開APIと実装

`RenderDeferredLayerOutputs.Identity`は、同じLayerが既に所有するDepthとR32Uint ObjectIdを借りる。公開`RenderShaderBuilder.Identity`の`identityDepth2D`を、既存`SampleDepth`と`RenderMotionShader.SurfaceIdentity`から読む。一つの宣言resourceに二枚のnative sampled imageを結び、追加のframebuffer／GPU image／Motion table／Historyを作らない。Device descriptor数は二枚として検査する。

exact ObjectIdはFloat1へ丸めず、`(low16,high16,0,valid)`で保持する。水のopt-inはIdentityのownerと背景Depthのresourceを照合し、同じLayer以外の組合せを拒否する。Shader IR31／`surface-identity-depth-v1`、ColorPlan schema30は使用時だけ宣言する。Pass／Resource表、reflection、JSON保存復元も同じpairを扱う。SceneとObjectIdはcallerが供給する。

`WaterSurfaceAppearance.ReadRefractionDonorIdentity`は、既存Colorの背景Depth宣言をpairへ交換する。`DonorIdentity`はaccepted Depthと同じ`DonorTexelUv`、`SameUvIdentity`は水画素自身の背景texelを表す。この二つを同じ用途の証拠として混同しない。

ゲームのSurfaceMatched policyは、現在donorが有効で、宣言した閉泡のObjectIdにexact一致する場合だけ、静的海底との**追加比較倍率**を1にする。元のair-side facing、water-front、monotonic Depth、donor Depth／ViewDepth、Snell方向とのray誤差、画面端confidenceは維持する。非泡は従来の海底／石側面policyを保持する。元のsurface-matchと有限値guardはeagerに評価し、泡の分岐で不正を隠さない。

Signal.zは既に現在の水面から現在donorのWorld位置までの距離を持ち、ColorがRGB Beer–Lambert吸収・散乱へ使用する。固定した泡色や別の吸収を重ねず、accepted／fallbackを光学色でconfidence合成する。今回この光路計算自体は変更しない。

## 薄膜coverageと互換選択

新しい`SurfaceCoverageFromDonor`は既存coverage callbackの明示代替で、同refraction contextとSignal.wを受ける。従来の`SurfaceCoverage`／`FromPosition`／`FromFoam`との併用を拒否し、既存の有限[0,1] guardを再利用する。inactiveや診断でもcallbackをeagerに評価し、最終的な適用は既存active maskが制限する。

Tidal Coveではsame-UV背景が閉泡にexact一致する場合だけcoverageを1にする。これにより、薄いFilmの`lerp(background,water,coverage)`から未吸収の白泡が再流入する経路を塞ぐ。非泡は従来の`max(Film,foam)`を維持する。元callbackもeagerに評価し、有限値と[0,1]範囲の失敗を選択分岐で隠さない。これは屈折confidenceを緩めたり、露出した泡を強制的に水没させたりする入口ではない。

`run.ps1 -FoamSubmersion Auto/Raster/Legacy`／`TIDAL_FOAM_SUBMERSION`を追加した。Autoは閉泡ありでRaster、なしでLegacyへ解決する。明示Rasterで閉泡がない構成は具体的に拒否する。新policyはSurfaceMatchedだけに適用し、他の境界比較の意味を変えない。Legacyは元の海底policyとcoverageへ戻す明示比較である。

旧3引数のLayer outputs ctor、`ReadRefractionDonorIdentity=false`、新coverage callbackがnullの経路を維持する。手動outputsでIdentityを明示しない場合は新APIへのアクセスを拒否し、Depthから無関係なIdentityを推測しない。

## 製品と限定CPU確認

中間[build-v1 receipt](../artifacts/ocean-foam-submersion/build-v1/receipt.json)は受理済みMotion-v6のRendering105／Vulkan236入力へ新helper各1本を追加した限定閉包で、Rendering106／Vulkan237、計343C#を凍結した。今回の変更入力は31、Rendering／Vulkanの二assemblyをBuildし、Core／Live／host等の他21runtimeファイルを再利用した。Rendering3.98秒／Vulkan7.37秒、警告0／error0。root全体、SDK／NativeAOT／他TargetのBuildではない。

GPU測定[build-v4 receipt](../artifacts/ocean-foam-submersion/build-v4/receipt.json)は同じRendering106／Vulkan237、計343入力のうち32変更を凍結した。`DeferredPipelineGpu.cs`を対象変更へ加え、Rendering3.80秒／Vulkan7.17秒、警告0／error0。他21runtimeファイルを再利用する。初回build-v1の時間と31変更を、この製品へ付け替えない。

最終[build-v5 receipt](../artifacts/ocean-foam-submersion/build-v5/receipt.json)は、後発レビューで旧3引数Layer outputsのログ表示を修正した。record自動`PrintMembers`が未設定Identityのthrow getterを読むため、private `PrintMembers`で元の3項目を出し、設定済みIdentityだけ追記する。v4との差分はこの1methodだけ、他342Sourceは完全一致。Rendering3.70秒／Vulkan7.48秒・警告0／error0。[限定CPU](../artifacts/ocean-foam-submersion/string-v5.json)で旧表示文字列、ctor／deconstruct／clone equalityを確認した。Shader／Plan／Drawを変えず、成功済みGPU36と600frameを再実行していない。以下の実GPU値はv4、最終current Source／runtimeの照合はv5として区別する。

| 限定確認 | 状態と証拠 |
|---|---|
| [旧CPU互換](../artifacts/ocean-foam-submersion/compat-old-v1/report.json) | 4確認passed。旧Layer ctorと3構成のSource生成 |
| [新CPU互換](../artifacts/ocean-foam-submersion/compat-new-v1/report.json) | 12確認passed。既定false、旧outputs、Stage／Capability拒否、exact IDの型とschema、coverage排他、Catalog v86／Plan30を追加 |
| 3witness比較 | default／surface-confidence／foam-coverageのIR、生成function Source、wrapped Color Source、Uniformの各hashが旧新で全一致 |

このCPU比較は、独立したAuthoredRefractionと既存coverageのC#式へ限定する。新`out donorContext`は比較時に無視し、旧新へ同じparameter名対応の式を渡した。全WaterSurface Build／Cook、Slang Compile、GPU実行や実Scene画質の認証ではない。件数を合算せず、旧suiteの成功を繰り返し実行して今回の成果へ移さない。

## 代表GPU確認と途中履歴

途中候補の失敗を以下へ分けて保持する。修正を入れた事実と、最終GPUが受理されたことは区別する。

| 候補と失敗原本 | 原因と修正対象 |
|---|---|
| [GPU-v1](../artifacts/ocean-foam-submersion/gpu-v1/report.json)／[build診断](../artifacts/ocean-foam-submersion/gpu-v1/build.json) | authoring Cookの`POST_PUSH`。追加Identity descriptorでreflectionの固定push indexがずれたため、pushを名前で取得する方式へ修正 |
| [GPU-v2](../artifacts/ocean-foam-submersion/gpu-v2/report.json) | fixtureがportable packageのcache参照をdisk-only Loadで扱った誤用。有界JSON resolverで参照を解決するfixtureへ修正 |
| [GPU-v3](../artifacts/ocean-foam-submersion/gpu-v3/report.json) | schema30読取の`objectIdResource`、Shadow／Cube fieldのwhitelistと、Layer Geometryのowned復元条件が不足。新pairと旧owned製品を明示条件で復元するよう修正 |
| [GPU-v4](../artifacts/ocean-foam-submersion/gpu-v4/report.json) | postGraphへのObjectId import／barrierが不足。実際にpairを使用するproducerだけを依存と同期へ追加 |
| [GPU-v5](../artifacts/ocean-foam-submersion/gpu-v5/report.json) | fixtureのMotionIdentity未設定。比較対象のidentityを明示するfixtureへ修正 |
| [GPU-v6](../artifacts/ocean-foam-submersion/gpu-v6/report.json) | fixtureが`ReadPipelineTensor`へ作者名を渡した誤用。公開された実resource名で診断するよう修正 |
| [GPU-v7](../artifacts/ocean-foam-submersion/gpu-v7/report.json) | 診断stagingのledgerをread前にsnapshotして比較したfixtureの順序誤り。診断後の状態を同条件で比較するよう修正 |

初回GPU-v1のteardownはcreate49／destroy49／live0、submission0だったが、正常Drawや新機能のGPU受理の証明ではない。各失敗原本を上書きせず保持する。v5～v7はfixtureの前提／名前／診断順序を修正したもので、許容値を緩めて合格へ変更していない。途中確認の件数を最終結果へ合算しない。

v4製品の[GPU-v8](../artifacts/ocean-foam-submersion/gpu-v8/report.json)は97×65の代表fixtureで36確認passed。coldと波面を変更したframeの両方で、主ObjectId保持、同background texelのexact uint32 ID、pair Depthと従来Depthの一致、clear／domain外の無効化、水Objectの背景除外を確認した。波面変更でsubmerged476→102画素、exposed962→1336画素となり、現在の実Depthへ対応して切り替わる。Signalのdonor距離誤差0、泡のBeer–Lambert色の最大誤差5.9604645e-8、露出泡と非泡の期待色誤差0だった。小fixtureのpixel数と誤差をTidal Coveの画質全体へ読み替えない。

同fixtureのowned保存・cold新ownerと、有界JSON resolverから復元したLayer provenance／current Identity／光学出力はexact一致。NaN UVとcoverage1.25の候補は数値guardで拒否し、旧revision／save／screen／native資源を保持、候補と全ownerの回収を確認した。上のCPU旧4／新12は初回v1での独立Source生成比較、GPU36はv4の実行結果として区別する。

## 実Scene表示と費用

測定Engine-v4／game-stage-v2の16C#／`moving-v1`を同Continuous／CoastSun／SurfaceMatchedで動かした。1080p producer、共有1440×810 scaledの600Present、Camera599変更、通常画像readback／CPU画像転送0、24作者Pass／4History世代1、全GPU・共有handle・context回収を確認した。[completion](../artifacts/ocean-foam-submersion/completion.json)／[実泡GIF](../artifacts/ocean-foam-submersion/recording/foam-submersion.gif)／[全景](../artifacts/ocean-foam-submersion/recording/preview.gif)。game Source hashは`428507b50b1a5d0c631a34ee6bb32f8ce7fdb586929222b8916ea50b918b7237`。343凍結Engine入力・25runtime製品・16game入力を照合し、今回32変更Sourceとgameの実行後差分0。Module Inspectへ選択のflagとair-sideの適用範囲を追加した。

新CookはColorの1製品、compiler starts1、disk cache34製品。実Color IRはschema31／1307nodes／32Native／8resourcesで既存上限内。ゲームCompile1.568秒、renderer準備48.900秒、初回Present66.732秒。新pairは既存背景Depth／ObjectIdを借り、追加GPU image／Pass／Historyは0である。

[短期Profile](../artifacts/ocean-foam-submersion/performance-final.json)はwarmup30／Captureを除く522件で、GPU stage中央値25.003120ms／p95 25.8984ms、Draw wall30.43945ms／p95 33.2878ms。tracked allocation884,440,048bytesは前工程と同量。Water Signal5.614ms／Color3.268msが重い。GPU stageは共有copy／Presentを含まず、Capture近傍の費用も残る。前工程は別製品の1runであり、25.023→25.003msを速度改善としない。安定60FPSは未達である。

実画面には露出した厚い泡と水側の色が出るが、広い白灰色の膜、粗い波頭と孔縁、雲の筋状edgeは残る。今回の機能確認を参照画質の受理にしない。GIFは実GPU Captureから作成し、時間補間や生成画像は使っていない。記録cadenceは実壁時計FPSの証明ではない。

## 予算と残る範囲

制作は既存24作者Pass／4Historyを増やさず、32Native／4096nodes／8Shader resources、Deferred256MiB、owned8MiB、Cook32製品／64MiBを維持する。背景Depth／IDは既存attachmentのborrowであり、Shader宣言resource数とnative descriptor数は別に数える。ゲームのpolicyは既存Native一つの拡張とtyped演算で構成し、追加Nativeを作らない。小fixtureのowned99,000bytesを実海岸Sceneの完全owned容量に読み替えない。

初回範囲はWindows CoreCLR／Vulkan Deferred、完了GPU1 owner、水上Cameraから見える最前の変形水面と同View背景donor。screen外や隠れた泡、一般ray／triangle first-hit、複数interface、閉体積の内外、Camera／near planeの部分水没、水面裏側のdeformed exit／全反射は後続である。線形Colorとnearest Depth／Identityの境界品質も別に評価する。既存Underwaterの平均平面処理を、これらの完成と扱わない。

次の見た目制作は、泡の粗い輪郭・細い孔縁と自然な崩れ、水際の時間品質を優先する。Cameraの水面横断と裏側は上の別範囲として残す。CPU snapshot／hash／upload、退役streamの早期回収、重いWater Signal／Color、完全owned8MiB、安定60FPS、全root／SDK／NativeAOT／他Targetも引き続き残務である。
