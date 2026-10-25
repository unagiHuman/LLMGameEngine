# G7 透明材質のcascade影受信

2026-10-22。既存cascadeを透明材質へ接続し、通常SDKからSourceなし・空cacheで3形式を生成・Buildした。Windows／実ブラウザーで近景・遠景・マウス入力経路のCamera移動・Shadow受信・拒否保持・GPU解放まで確認した。成果物は artifacts/instant-game-alpha-cascades-20261022、[公開契約](../spec/straight-alpha-cascades-v1.md)。

## 実装と配布

- 共通Surfaceのcascade制限とWeb alphaの384byte uniform検査を拡張。既存の生成・選択・PCF／境界補間・所有規則をSortedAlphaLayerへ接続した。owned Scene schema6／Web packet9／plan schema11と、材質のLight ordinalを維持する。
- 選択Cameraを明示的に固定し、表示Cameraは独立に移動する。既存APIの1〜4段のうち、今回は1024／512／256の3段・Interpolatedを実GPUで確認。自動Camera追従refit／Web毎frameのShadow値転送は追加していない。refitなしの選択Camera変更は、受理済みSceneとGPU状態を保持して拒否する。
- 限定Buildは警告0・error0。通常SDKはEngineSdk、33profile／995payload・879158845byte・参照2300file。manifest SHA256は0232b1167e745a561786e9f939a9581ebda6c0e31364d7fb8acb84b07a15decc。エンジン24source・両Web profileの配布module・preview adapter一致、旧33template303file同byte。
- SourceなしSDKはconsumer-v2/consumer-runtime-ws7-38c842a3/S。9game C#／7engine DLL・ProjectReference0からCoreCLR／NativeAOT／実LLVM WASMを生成・Build。runtime別3空NuGet／CLI cacheと空EM_CACHEを使い、packageはSDK内feed限定。report／runtime-report／binlog／logに原本を保存した。

## 動作確認

- 各RuntimeはHost31＋Scene64＝95条件。40byte保存・8192byte PCMを含むHost JSONは3形式全byte一致、Core／NativeのScene JSONも同byte。実WASMのScene数値差0、raw JSONの0／-0差を保持。Scene検証JSONはCore／Native735154byte、WASM735448byteで既存1MiB ABI内。
- 両Windows各180Present・19Camera／16移動。近景／遠景／反転／mouse経路と2境界への透明面移動、3種照明の切替を確認。通常画像転送0、renderer324/324・presenter23/23・handle9/9。16PNG組が全byte一致、全16Depth／ID組も一致。透明／加算／影／照明／境界の11切替でopaque Depth／IDを保持した。
- 配布Native診断は256×144。各段の透明receiver179／288／187pixel、復帰HDR全値一致・GPU0を両runtimeで確認。
- 実Chrome headless48条件＋C#Scene64条件。1144×544、Intel gen-12lp／fallback=false。3mapの深度pixel数1027302／176096／17344、各段の透明receiver2640／4348／2785pixel、2境界移動23920／26746pixel。影復帰HDR全値一致と、不正選択Camera拒否を確認した。
- Texture／Uniform／Light tableも継続確認。Directional43933／Point51763／Spot16485pixel、Shadow7270／Uniform51822／normal Texture51661pixelが変化。不正gain候補を実GPUで拒否し、受理HDR全float値とowner数を保持。opaque Depth622336pixel全一致、4opaque IDを維持。
- DOM右drag／W移動、保存復元、nonzero PCM／AudioContext runningと終了closed、通常画像転送0・終了GPU資源／byte0を確認。CUAはCreateProcessSecurityEnvironment 0x800705AAで起動できず、物理device入力の追加確認は未実施。音声autoplay overrideは隔離した試験profile限定。
- 最終配布Webコードで新契約32条件、旧Light table28・Texture／Shadow17・unbound11条件を確認。候補metadataのhashを再生成した上でABIの拒否を検査した。

## 境界補間の追加GPU証拠

実Chromeの512×288診断では、3段のreceiver727／1184／757pixelを確認。材質のShadow UBOの選択区間だけを診断用に一時変更し、projection・texture・opaque lightingを固定して隣接map各単独と境界中央の50%混合を比較した。2境界の有効336／2002pixelで最大絶対差0.000244140625／0.0003662109375。元の全byteを戻すとHDR全値一致・終了GPU0。製品の通常描画APIにはこの診断操作を追加していない。prototype/browserの原本と公開契約に手順・精度範囲を残した。

## 代表計測と見た目

Windowsは1920×1080、10warmup後170標本。記録されたgeometry／lightingと5post passの合計中央値Core2.917088／Native2.964128ms、alpha1.4584／1.544ms。主renderer割当288795104byte。共有Shadow producerはこの合計で個別計時していない。Depth／ID撮影時は独立診断rendererも同居し、609108896byteを記録した。

Chromeは4warmup後12標本、stageSum中央値3.866624ms・p95 5.505024ms。GPU論理126512004byte、peak240571952byteで既存256MiB予算内。計時範囲・解像度・精度はWindowsと異なり、速度順位や全GPU frame／60FPSは認証していない。

近景・遠景・移動後・境界の実PNGを目視した。透明面への影と異なる段の使用を確認したが、床／箱の縞状の自己影は残る。写実品質は未受理。visual-review.jsonに確認画像と判断を保存した。

## 修正と整理

最初のSourceなしgameの診断用匿名JsonSerializer.SerializeがSDKのAOT互換検査でIL2026／IL3050になった。Utf8JsonWriterへ修正し、新しい3空cacheから全形式を再生成・Buildして確認した。エンジンSDKは変更していない。失敗game source・log／binlogを保存。先行試験の単一map拒否fixtureも、有効なSun projectionを使うよう修正し、失敗logを保持した。

今回専用のbuild／tool／obj／Chrome profile・失敗版の重複SDK／製品・Tempを整理。workspace3697file・1070331098byte、Temp4655387120byte、計5725718218byte（約5.73GB論理）。最終SDK・SourceなしS/G/B・実PNG／JSON／trace／log・失敗game sourceを保持。共有tool／engine cacheは削除していない。

## 起動と継続

`pwsh -File eng/play-alpha-cascades.ps1`、Windowsは`-Runtime CoreCLR`／`NativeAOT`。ローカル試遊は http://127.0.0.1:8803/ 。「透明面の位置」で2境界へ移動し、右drag・WASD／QEでCameraを動かせる。

次はCamera追従cascade refit／WebのShadow値更新。透明Shadow生成、Cube／環境光、屈折／OIT、交差Mesh、History／変形、材質照明の毎frame転送と[49カテゴリ](instant-game-capability-roadmap.md)は継続する。
