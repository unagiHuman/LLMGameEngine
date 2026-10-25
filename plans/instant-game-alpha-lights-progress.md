# G7 透明材質のScene Light table

2026-10-22。Directional／Point／Spotを透明材質へ明示的に渡し、通常SDKへ統合。今回の主要経路を確認した。成果物は `artifacts/instant-game-alpha-lights-20261022`、公開契約は[こちら](../spec/straight-alpha-lights-v1.md)。

## 実装と配布

- 既存のBuildBoundStraightAlphaSurface／DirectLightingとMaterialProgramBinding.Lightingを接続。owned Scene schema6／Web packet9、group2 binding6の1040byte uniform、Scene予算とGPU寿命管理を追加。材質のID順Light tableとShadow producerのLight ID・方向・CastShadow／ordinalを照合する。
- エンジンは限定Buildで警告0・error0。最終の通常SDKはEngineSdk-v2、33profile／995payload・879158625byte・参照2298file。manifest SHA256は799fe7835a23894a570f551e6fb29f5846499d77b345fe0475bbe47321edb9ae。エンジン24sourceと両Web profileの配布module一致、旧33template303file同byte。
- SourceなしSDKはconsumer-v2/consumer-runtime-ws7-062729dd/S。同じG内の9game C#／7engine DLL・ProjectReference0からCoreCLR／NativeAOT／実LLVM WASMを生成・Buildした。runtime別3空NuGet／CLI cacheと空EM_CACHEを使用し、packageはSDK内feed限定。生成・Buildの原本はconsumer-v2のreport／runtime-report／binlog／logに保存。

## 動作確認

- 各RuntimeはHost31＋Scene52＝83条件。40byte保存・8192byte PCMを含むHost JSONは3形式全byte一致、Core／NativeのScene JSONも同byte。WASM Sceneの最大数値差0、0／-0等によるraw JSON差は保持した。検証JSONはCore／Native716244byte、WASM716496byteで既存1MiB ABI内。
- 両Windows各180Present・19Camera／16移動。近景／遠景／反転／mouse経路と3種照明の個別停止を確認。通常画像転送0、renderer308/308・presenter23/23・handle9/9。14PNG組が全byte一致。透明／加算／照明／影の切替でopaque Depth／IDを保持し、復帰／不正Frame拒否後のPNGも一致。
- 実Chrome headless37条件＋C#Scene52条件。1207×579、Intel gen-12lp／fallback=false。Directional51133／Point60090／Spot20045pixelが変化し、透明のShadow受信15340／Uniform60150／normal Texture59964pixelを確認。不正gain候補を実GPUで拒否し、受理HDR全float値とowner数を保持。opaque Depth698853pixel全一致、4opaque IDを維持。
- DOMの右drag／W移動、保存復元、nonzero PCM／AudioContext runningと終了closedを確認。通常画像転送0、終了GPU資源／byteは0。CUAはCreateProcessSecurityEnvironment 0x800705AAで起動できず、物理device入力の追加確認は未実施。音声autoplay overrideは隔離した試験profileだけに使用した。
- 最終配布Webコードで新契約28条件、旧unbound11条件・旧Texture／Shadow17条件を確認。候補metadataのhashを再生成した上でABIの拒否を検査している。

## 代表計測と見た目

Windowsは1920×1080、10warmup後170標本。記録されたgeometry／lightingと5post passの合計中央値はCore2.587584／Native2.685952ms、alphaは1.3488／1.349568ms。主renderer割当287482848byte。共有Shadow producerはこの合計で個別計時しておらず、全GPU frameや表示FPSの値ではない。

Chromeは4warmup後12標本、stageSum中央値15.794176ms・p95 18.808832ms。GPU論理121670096byte、peak229357796byteで既存256MiB予算内。adapter／解像度／精度／計時範囲が異なるためWindowsとの速度順位は主張しない。近遠と移動画像を目視し、透明面の照明・opaque影受信を確認。床／箱の細い帯状濃淡は残り、写実品質／全frame60FPSは未受理・未認証。

## 修正と整理

最初のSDK候補に互換修正前のbrowser-scene moduleが残ったため不採用とし、固定sourceから通常SDKを再出力した。旧IRが空resourcesを省略するケースを許容するよう修正。試作のDispose待機不足、検査用metadataのsealを修正した。最初の実WASMは重複した検証JSONが1MiBを超えHOST_ABI_BOUNDSになった。上限を保持し、共有Mesh／Frameを一度だけ出し、Light variantのmaterialを公開C# packetから抽出・再構成するよう修正。新しい3空cacheで全形式を再確認した。失敗WASM／game source・不採用module／manifest・失敗logを保存している。

専用build／tool／obj／Chrome profile・不採用SDK／重複した失敗SDK・Tempを整理。workspace8480file・2136711584byte、Temp6855013552byte、計8991725136byte（約8.99GB論理）。最終SDK・SourceなしS/G/B・実PNG／JSON／trace／log・失敗WASM原本を保持。共有tool／engine cacheは削除していない。

## 起動と継続

`pwsh -File eng/play-alpha-lights.ps1`、Windowsは`-Runtime CoreCLR`／`NativeAOT`。現在のローカル試遊は http://127.0.0.1:8801/ 。ブラウザーの「透明面の照明」で各Lightを停止し、右drag・WASD／QEで移動できる。

次は透明材質のcascade影対応。透明Shadow生成、Cube／環境光、屈折／OIT、交差Mesh、History／変形、Web材質照明の毎frame転送と[49カテゴリ](instant-game-capability-roadmap.md)は継続。Webの現在の照明変更は検査済みSceneの明示再公開を使う。
