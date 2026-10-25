# ポン出しG4 — 2D Collider／Trigger／Character Controller

2026-10-19。P0-18を「限定対応」へ更新。[公開契約](../spec/physics2d-scene-v1.md)／[独立DLL例](../examples/Physics2DStarter/README.md)。全49カテゴリの実装目標は継続する。次はP1-27 Tilemap、続いてCamera／Tween／Sprite／Flipbook／2DのG4 SDK接続へ進む。

## 今回の公開経路

`Physics2DScene`が既存の`MutableControllerSession` v15と固定小数点Physicsを所有する。Circle／Box／Capsule、XY姿勢・平面内回転、Layer／Mask・非blocking Trigger、1個の直立Characterと平行移動床を公開した。新Solver・積分器や既存物理の制限変更はない。作者には2Dの値型とUUID／lifetime付きhandleを渡し、Z=0違反は候補を拒否する。

1/64秒tickの移動・jump／landing・carry、壁の停止、既存Controller settingsを再利用。Ray／Overlap／ShapeCastの2D adapter、Spriteへの一方向姿勢同期、全sessionを包むPHYS2D01保存を追加。保存にはpending input／targetとTrigger履歴を含める。復元成功時はhandleを再取得し、不正候補・物理Step失敗は直前のownerを維持する。共通`GameplayEventAdapters.Physics2D`で既存Logicが読めるTrigger事実へ接続する。

範囲は1Character／合計64ColliderのStatic／translation Kinematic Scene。動的2D剛体、複数Character、Polygon／Edge／Mesh、回転床、実行中の生成・削除は未対応。Characterなしの2D Sceneも未対応。大きい段差や自由なCharacter Kit、厳密なBoxcast面Normalは今回の合格対象に含めない。

## 製品・Build

最終DLLは`artifacts/instant-game-physics2d-20261019/runtime-v4`の15file。Flipbookの`runtime-v1`を基準に`Engine.Gameplay.Scene.dll`だけを変更し、Physics／Physics.Sessionを含む他14DLLは全byte一致。限定BuildはSceneだけ4回、9.72／7.27／6.75／26.09秒、各警告0・error0。Engineの全閉包やSDK exportは再実行していない。Shaderと既定Materialは既存G3 SDKを再利用。

[集約receipt](../artifacts/instant-game-physics2d-20261019/completion.json)は15製品、14 code／project／wrapperのhash、直接Build log、最終両runtime report、保存12組、実PNG22枚を照合する。再生成は`eng/record-physics2d-completion.ps1`。実行済みゲームのproductはEngineのProjectReference0。新しいSDK template・Sourceなし配布検証とWebは未実施。

## 直接検証

|対象|最終run|結果|
|---|---|---|
|CPU CoreCLR|`cpu-coreclr-v2`|40条件、2Compile・9assembly、ProjectReference0|
|CPU NativeAOT|`cpu-native-v1`|同じ40条件・保存とtrace同byte|
|実window CoreCLR|`window-coreclr-v4`|180Present、4Compile・11engine＋Silk2、ProjectReference0|
|実window NativeAOT|`window-native-v1`|同じ180Presentと条件、保存・trace同byte|
|旧compiled Flipbook|`legacy-flipbook-v1`|既存52条件が新15DLLでpassed|

CPUは移動床に立った初期接地・carry、jump→landing、Trigger Enter／Stay／Exit、wall block、Layer／Sourceとtrigger filtering、Ray／Circlecast／回転Boxcast、query時不変を確認。pending input／targetの保存→再開と12tick継続、他owner／古いhandle／異thread拒否、失敗したRestoreの保持、正しい3D保存でもZ入力があれば拒否する経路を確認した。天井に押し込むplatform targetのStepを拒否した後もtick0・pending input／target・履歴が同byteで残り、targetを訂正してtick1へ進める。

各windowはPause2回、Save1／Load1・完全一致、破損保存拒否1、jump1／landing1、carry5、wall hit16、Trigger入1／継続34／出1を確認。共通Gameplay Eventも36件で同じ列。4診断画像では実GPUのCharacter中心色を実Physics位置に投影して検査し、全frameで各Spriteのtranslationが同じbody位置に一致することを確認した。F10は実GameWindow入力adapterを通して終了した。

各runの通常最終画像readback／CPU転送0。renderer1522/1522、presenter23/23、NT handle9/9、Font2328/2328を回収し、live数・bytesは終了後0。これはTexture／vertex uploadが0という意味ではない。

CPUのscene／pending／continued／trace4組と、windowのPhysics／Sprite／Atlas／Camera／trace／保存Physics・Sprite・Camera8組、合計12組が両runtimeで全byte一致。実PNGは11組も全byte一致。GPU時間や60FPSは測定・認証していない。

## 近景・全景・Camera移動

両runtimeの最終native1920×1080画像で近景`near`、全景`far`、右drag／wheel／回転後の`travel`を閲覧した。近景はCharacterの輪郭・floorとの接地、wall直前の位置を確認。全景は7body、移動床・Trigger・Circle／Capsule・floor全幅を確認できる。近景と移動は実Camera変更で、遠景画像の拡大ではない。32pixel/mの検証用Artworkであり、写実目標ではない。

同じSource／15DLL／Scene／Shader／照明（ambient1・direct0）・色処理・1920×1080 producerを使用。近景frame140はtick132、全景150はtick142、移動164はtick156で、Camera以外に時間・移動床位置・HUDも異なる。Characterは停止後で同じ壁際にいるが、同時刻の画像比較とは主張しない。History付き海Sceneの検証でもない。Nearは高さ3m、Farは7m、移動はPan／zoom／回転で中間距離を通る。全景で形を隠していた左上HUDは右下へ移動した。Near／TravelはCamera範囲のため全bodyを含む構図ではない。

[近景CoreCLR](../artifacts/instant-game-physics2d-20261019/window-coreclr-v4/gpu/near.png)／[全景CoreCLR](../artifacts/instant-game-physics2d-20261019/window-coreclr-v4/gpu/far.png)／[移動CoreCLR](../artifacts/instant-game-physics2d-20261019/window-coreclr-v4/gpu/travel.png)。[近景NativeAOT](../artifacts/instant-game-physics2d-20261019/window-native-v1/gpu/near.png)／[全景NativeAOT](../artifacts/instant-game-physics2d-20261019/window-native-v1/gpu/far.png)／[移動NativeAOT](../artifacts/instant-game-physics2d-20261019/window-native-v1/gpu/travel.png)。

## 失敗と残務

- 初回probeは未使用ローカル関数、次はFix64の小数点前0欠落で失敗し、Sampleを修正。run原本を保持した。
- 回転Boxcastで接触点Zが押し出し端を取ることを検出。Pointだけを同じ2D境界へ写し、状態・移動・NormalのZ=0検査は維持した。
- 回転BoxcastのNormalを壁の軸Normalと等しいとする初期assertは誤り。既存backendは近接帯witness方向を返し、今回も約(−.832,−.555)。fraction約.60000086と元3D queryの全く同じ結果を確認し、正確な面Normalと偽らず契約へ残した。Solverを改変して合格にしていない。
- 初回windowは矢印の入力名が`key-27`等だったため移動しなかった。GameWindowの`left`／`right`へ訂正した。Static floorとTriggerが重なる事実も初期列に現れたため、SampleのLayer／Maskを明示してActorだけを対象にした。これはcallback側で余分な事実を捨てる処置ではない。
- 全景のHUD重なりを訂正し、最終CoreCLR／NativeAOTでnative画像を再確認した。旧runは保存している。
- 新SDK・Web、動的2D／複数Character・構造編集・任意Polygon、厳密なBoxcast面Normal、大きい段差とController Kit、完全game checkpoint、自然画質・速度は未完。全49カテゴリを完了扱いにしない。
