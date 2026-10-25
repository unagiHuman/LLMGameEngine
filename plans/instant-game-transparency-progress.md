# G7 Sceneの半透明・加算合成

2026-10-21。P1-38の初回範囲として、標準HDR Forwardの3D透明を共通Scene API／Windows／Webへ接続した。[契約](../spec/scene-transparency-v1.md)、[公開C#例](../assets/showcase/scene-transparency/README.md)。記録は `artifacts/instant-game-transparency-20261021/`。

## 実装範囲

- `ForwardMaterialBlend.AlphaBlend`／`AlphaAdditive`、`RenderSceneBuilder.AddTransparentMaterial`。factor×texture alpha、任意のaffine World、複数Mesh／instanceを扱う。sRGB alpha textureを登録でき、Opaque材質のalpha=1契約は維持する。
- `RenderSceneTransparency.Sort`。変換したlocal AABB中心のclip W／orthographic clip Zで奥から手前へ並べる。透明と加算を同じqueueにし、同深度は安定Object ID。入力配列を変更しない。
- Vulkanは不透明物の後にqueueを描き、Depth testを保持してDepth／ID／宛先alphaへ書かない。Web packet7へ同じC#順序を転送し、`WebGpuForwardHost`で合成する。GPU IDは背後の不透明物を指す。
- 旧Opaque／Additive／作者順Premultiplied、旧packet2〜6と既存Surface Shader生成は維持。新しいalpha出力Shaderを固定Slang製品として配布した。
- 初回Windowsはdefault HDR Forward・Nearest sampler。Linearの正しいdecode-before-filter接続、custom Material／Deferred／GBuffer／Motion／Layerは未接続で明示拒否する。交差面・自己重なりのOIT／屈折／透過影も後続。

## SDKと実行結果

通常入口 `eng/engine.ps1 sdk build --output ...` の **EngineSdk-v3** は33profile／976payload・878,444,346bytes、AI参照2284file。既存browser-sceneを使い、公開C#例をゲーム側へ置く方式で、追加template／profileは作っていない。

SDK manifest SHA256は `b351c083ac85ce7fddd5f21a0bc682195020c28c1d5fab71d081210855efe5e7`。

最終試遊用の場所は **`consumer-v6/report.json`**、移設先は同dirの `runtime-report.json`。配布物照合後にSDK-v3から全3Runtimeを空cacheで生成・Buildした。先行SDK2／consumer1〜5／deliveryとその画像は履歴として保持する。SDKと生成gameはcheckout外Tempで確認し、稼働に必要なS／G／Bを記録側へ移してTempを削除した。

|確認|結果|
|---|---|
|Sourceなし・個別空NuGet／CLI cache・空EM_CACHE|CoreCLR／NativeAOT／実LLVM WASMを生成・Build・実行。各Host31＋Scene20条件。game Compile8／engine DLL7／engine ProjectReference0|
|共通出力|Host JSON全byte一致。40byte保存・8192byte PCMを含む。SceneはCoreCLR／NativeAOT同byte、WASM最大数値差0・符号付き0表記差126箇所を保持|
|既存境界|配布DLLで既存SceneBuilder限定28条件、実C# packetを使うWeb境界9条件passed|
|両Windows|各180Present、Camera19観測・移動16frame。近遠／反対側／mouse経路。通常画像転送0、renderer173/173・presenter23/23・handle9/9、全live0|
|実GPU固定条件|透明／加算OFFで画素変化。復帰後・不正camera後はnear PNGと同byte。Depth／ID hashを保持、IDは0〜4のみ。両runtimeの9PNG全組同byte|
|Windows診断の範囲|Consoleの固定asset bindingを可変材質へ流用せず、同一入力の独立1920×1080診断rendererでDepth／IDを取得。各ownerのDispose後live0を検査。Present側PNGと同じScene／Camera／tick／材質|
|実Chrome|26条件passed。半透明2＋加算1／不透明4draw、近遠・反対側・DOM右drag／WASD。順序6→5→7が反対側で7→5→6。alpha0でもID集計保持。復帰／不正alpha後のPNGはnearと同byte|
|実入力／終了|CUA trusted key4／pointer1。実W入力でcamera移動、Spaceで発射3→4→保存復元3。nonzero PCM／Audio running、終了GPU resource0・logical byte0／audio closed・cleanup error0|

最終記録は `windows-final/`、`browser-final/`、`packet-checks-delivered.json`。ChromeのPNGは1825×1027。既存Canvas寸法の丸めにより、ID診断のattachmentは1825×1026である。異なる寸法の画素を同一の母集団として比較していない。

## 性能・見た目

両Windowsの各180標本・warmup10除外、7つの実GPU pass時間の和の中央値はCoreCLR **1.340512ms**／NativeAOT **1.332864ms**。Forward pass単体は **0.166912／0.166912ms**。1920×1080・7geometry draw、観測native allocation最大257,309,696bytes。独立診断ownerとの同時最大は521,254,912bytes。Chrome logical37,506,872bytes／診断を含むpeak45,123,896bytes。WebのGPU timestampはこのdefault Hostでは未記録。queue間隙／Present／compositor・driver VRAM・全frame60FPSの認証ではない。

実近景・遠景・移動画像を目視し、今回の非交差パネルの重なりと対象の表示を確認した。低分割の輪郭、Nearestの粗いalpha境界、平板な色付きパネルは機能例の品質制限。写実的なガラス・自然な接触光・影・安定60FPSは未受理／未認証。

## 修正と整理

途中の入力変更によるSDK停止、検証側のID順仮定、約1.2万文字の継承PATHによるcmd.exeの工具探索失敗、Linear samplerの既存拒否、Console用診断bindingの材質変更拒否、SDK2へのWeb拒否検査の取り込み漏れを原本へ保持した。最終SDK3はSource／配布module一致と9境界条件を確認した。検証用の子プロセスだけ工具PATHを限定し、材質・色空間・Reloadの契約は緩めていない。

不要な試作SDK・失敗consumerの配布物／製品と今回専用cacheを `cleanup.json`／`cleanup-final.json` へ記録して整理した。workspace内17,097file・6,958,923,672論理bytesを削除した。checkout外の専用cache／Temp削除は各 `temp-cleanup-*.json` へ別記し、net空き容量の増加量とは区別する。最終SDK／game／製品・PNG／JSON／生GPU記録・失敗ログ／小さいSourceを保持する。共有の必要な工具・package・engine cacheは削除しない。

## 起動と次工程

```powershell
pwsh -File eng/play-transparency.ps1
pwsh -File eng/play-transparency.ps1 -Runtime CoreCLR
pwsh -File eng/play-transparency.ps1 -Runtime NativeAOT
```

Webは近景／遠景／反対側・透明／加算button。WindowsはTで透明、Gで加算。右dragとWASD／QEで視点を動かす。

次の描画拡張はalpha Material IR／Linear sampler・既存Deferredへの接続、動く影光源／cascade、LOD hysteresis／crossfade・自動簡略化。watcher／EnC・全game checkpoint・全template Web移行と残る49カテゴリは継続する。
