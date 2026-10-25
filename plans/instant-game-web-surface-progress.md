# G7 高度な材質・影のWeb接続

2026-10-21。`browser-surface`／schema34を通常binary SDKへ接続し、Sourceなし・空cacheからCoreCLR／NativeAOT／LLVM WASMを生成・Build、実Windowsと実Chromeの主要経路まで確認した。[契約](../spec/browser-surface-sdk-v1.md)／[完了記録](../artifacts/instant-game-web-surface-20261021/completion.json)。G7全体と49カテゴリは継続する。

## 実装

公開Shader Graphのopaque Surface・Data法線map・金属度／粗さ・発光、方向光＋Point補助光、実メッシュから生成する1024²の方向光shadowを、既存GBuffer／照明／Tone経路へ接続した。影は補間比較と3×3 PCFを使い、方向光だけを遮り、補助光と発光を残す。SurfaceRecipeをSDK Cook工具からもCompileし、共通のSurface／照明IRと影宣言をWindows Vulkan・WebGPUへ渡す。

RenderWebSceneの新overloadはplan／shadowSceneIdを明示し、既存Scene documentの所有コピーとtarget検査を再利用する。初期packetを保持し、全候補の検査成功時だけFrameJson／Revisionを更新する。Camera／instance値／CastShadowは再Cookなしで更新し、mesh／texture／program bindingの変更と不正Cameraは採用前に拒否する。従来constructorも維持する。

Windowsは完全な所有DPV、WebはCook済みWGSL＋manifestを読む。gameのCompileは9所有C#・7公開DLL、engine ProjectReferenceは0。Webの非同期drawを直列化し、gameのPlanとCook済みPlanを初期化前に照合する。WindowsもSurface／照明IRを照合する。実WASM Plan一致と、Surface IR変更／Light変更／影宣言削除の3拒否をplan-products.jsonで確認した。

## 最終SDKと空cache

通常入口 eng/engine.ps1 sdk build の最終出力は artifacts/instant-game-web-surface-20261021/EngineSdk-v2。33profile／922payload・680,317,485byte、参照source 2,272file。manifest SHA256は36aafcc6ccc531878d54757c38beecf8d7396d99ed3f0f3b125879ee76380f54。SDKを直接修正していない。

checkout外の C:/Users/tiger/AppData/Local/Temp/ws7-358c0540 へpayloadだけのSをコピーし、src／sourcesなしでSurfaceGameを3個独立生成した。Runtime別の空NuGet／HTTP／scratch／plugin／CLI homeと新規EM_CACHEを使用。NuGetは各Runtime唯一のprivate packageFolderで、CoreCLR4／NativeAOT9／WASM4packageすべて同梱local feed由来。WASMはprivate cacheの固定LLVM compilerで、headers／標準libraryも新cacheへ実生成してcompile／linkした。固定.NET・MSVC・Node・Emscripten本体は既存外部工具を使い、未導入OSからのsetupとは区別する。

|対象|結果|
|---|---|
|CoreCLR|Sourceなし生成／Build、共通Host31＋Surface12条件passed、実Window180Present|
|Windows NativeAOT|別空cacheから生成／Build、native exeで31＋12条件passed、実Window180Present|
|LLVM WASM|別空cache／空EM_CACHEから生成・compile／link、実WASMの31＋12条件passed|
|実Chrome|最終SDKのsiteで21条件passed、近遠／視点移動・材質／影・入力／保存／音声・解放を確認|

Hostのtrace・40byte保存・8192byte PCMを含む生JSONは3Runtimeで全byte一致し、SHA256はa51e220e38ffc9ba7c5829c9659b0563758e6b9e8c5de574d509e464677e9bd5。Sceneも数値差0。WASMの法線行列には0／-0表記差があり、比較80経路を記録したため、生Scene JSONの同byte一致とは扱わない。各packet自身のhashは検査済み。consumer-v2/scene-comparison.jsonを保持する。

旧32templateの294生成fileは全byte一致、新descriptor不正8件をgame file0で拒否した。最終SDK自身の生成器を用いたgenerator-compat-v2/report.jsonを採用した。

検証終了後は標準lifecycleでS／G／Bをconsumer-v2/consumer-runtime-ws7-358c0540へ保持し、外部Tempのcache／bin／objを削除した。実行先はruntime-report.jsonで解決する。SourceなしのBuild証拠は元のreport.jsonと各command logに残す。

## 実描画・入力・回収

両Windowsは各180Present・Camera18姿勢／移動16frame。近景／遠景／mouse移動／最終／影OFF／matteのPNG6組、Scene JSON6組、shadow depth1組の計13組が全byte一致。通常画像readback／CPU画像転送0、renderer223/223・presenter23/23・NT handle9/9を回収した。影は3casterの実mapと、全CastShadowをOFFにしたclear1を直接読んだ。

実Chromeは最終WASMから4Object IDの実pixelを確認。影mapは23,454pixelに深度を書き、最小値0.21618858。OFFでは全pixelが1になり、影ON／OFFと金属／matteの両方で表示画像が変わった。同じ停止中の作者tick／Cameraで比較した。near／far／mouse-move／shadow-on／no-shadow／matteの実PNG6枚を保持した。

実ブラウザーのtrusted Space2回とcanvas click1回で発射数3→保存→4→復元3を確認。音声はAudioContext running／nonzero PCM、終了時はclosed・scheduled0。GPUの終了はresources0／logical bytes0・errorsなし、cleanupErrorsも空だった。

Windows自動確認のmouse／keyはInputActionMap sample、ブラウザーの視点移動はDOM PointerEventによる自動入力である。trusted key／clickと人のphysical RMB dragは区別する。右dragとWASD／QEは共通の公開入力経路に結線し、試遊画面で使用できる。

## GPU時間・容量・画質の範囲

通常の画像readbackは0。Webの数値guardは別の16byte receiptで、自己検証の集計時点では合計1,632byte。明示診断はObjectId面1回、shadow面2回で8,388,608byte、PNG6枚であり、通常表示と分ける。

Windowsは1920×1080・各180frameから最初10frameを除いた既存producer QueryのGPU span中央値がCoreCLR 1.665760／NativeAOT 1.319904ms。engine管理native割当の最大観測は両223,102,784byte。Webは1825×879、4warmup＋12測定でtimestamp対象stage合計の中央値1.048576ms、観測時logical GPU 198,728,688byte。CPU／同期・Present／compositor・driver全VRAMを含む値ではなく、Runtime間の性能優劣や安定60FPSを認証しない。raw Queryとperformance.jsonを保持する。

近遠で3物体と床・影が見え、移動後の構図と金属／matteの差を確認した。箱の上下移動は作者tick由来の明示アニメーション。等倍近景では物体面に細い帯状の濃淡が残り、原因は未切分け。今回の機能接続確認と写実的な画質受入を分け、写実品質は未受理とする。

## 修正と容量整理

初回Cookの名前競合・非対応binding・Forward shadow route・照明宣言・snapshot寸法・effects閉包を修正した。v1のWindowsは小規模capture用64MiBのまま1080pを拒否した。重複影宣言を除き、既存256MiB上限を変えず、LogicalBytesから1080pの必要量を計算して宣言した。既定材質と既定GBufferのIR不一致も、同じSurface製品へ揃えて修正した。失敗logと小さなDPV／manifestをfailuresに保持し、不採用を成功へ混ぜない。

Temp2回の整理と、旧SDK-v1・未編集を確認した旧consumer・private obj／Cook／EM_CACHE等の削除は計7,880,114,318byte／30,098file（約7.34GiBの論理量）。最新SDK-v2、Source、最終S／G／B、成功証拠と小さな失敗証拠を残した。追加削除30対象は絶対path・workspace境界・reparse不在・使用中でないことを検査した。cleanup.jsonの旧集計欄nullは、保持した対象別台帳からcleanup-summary.jsonへ再集計した。物理回復量と論理量は同一視せず、観測C:空きは198,270,382,080byte。共有工具と必要なNuGet cacheは維持する。

## 起動と残務

```powershell
pwsh -File eng/play-web-surface.ps1
pwsh -File eng/play-web-surface.ps1 -Runtime CoreCLR
pwsh -File eng/play-web-surface.ps1 -Runtime NativeAOT
```

既に同じSDKのlocalhost previewがある場合は再利用する。Webは近景／遠景・影／材質切替、右drag視点・WASD／QE移動を利用できる。保存はHostの40byte checkpointで、描画modeは含まない。

opaque Surfaceと1方向光shadow producerの限定接続。一般透明材質、cascadeの本templateでの受入、全Scene／全template移行、実行時再Cook／Hot Reload、Light／LOD等と49カテゴリは継続する。
