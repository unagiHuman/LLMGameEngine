# SSGI temporal v1

2026-10-23。SSGIの静止geometry＋移動Camera向け時間蓄積。`ScreenGlobalIlluminationOptions.Temporal=true` を明示した構成だけに追加する。従来のsingle-frame構成と `new-ssgi-game.ps1` は維持する。時間蓄積presetは `new-ssgi-temporal-game.ps1`。

## 履歴と解像度

GIのRGBは引き続き線形HDRの irradiance/pi。現在frameのTrace alphaはhit confidence、時間蓄積結果のalphaは0（背景／cold）または1..32のhistory age。confidenceとageを混用しない。履歴はceil(width/2)×ceil(height/2)のRGBA32Fを2組使う。

- `gi-radiance`：LinearColor。RGBのGIとage。
- `gi-surface`：None。device depth、12+12bit octahedral normal、uint Object IDのlow16／high16を保存する既存のpacked surface。

共通builderとVulkan builderに色Historyのextent指定と `StoreColorHistory(history, buffer, sourceSpace)` を追加した。数値Compute結果を色として保存するには、呼出し側がLinearColor／SrgbColorの意味を明示する。従来の数値 `StoreHistory` から色履歴へ保存する操作は引き続き拒否する。RGBA32F・retained・同一extent・TransferRead・単一storeを検査する。

新しい組合せを使う共通Planはschema12、Vulkan ColorPlanはschema35。既存のPlanは必要がなければ版を上げない。保存するのは宣言と初期値だけで、GPU pixelsはゲームの保存データに入れない。

## 再投影とresolve

現在のWorld位置を前成功frameのViewProjectionへ投影する。Camera移動だけで対応する静止geometryを対象にする。前UVを半解像度のnearest texelへ揃え、色とpacked surfaceを同じ位置から読む。depthはdevice depthで許容差0.00025、normal cosineは量子化誤差を保守的に差し引いて0.9以上、Object IDは全32bitの完全一致を要求する。背景、画面外、behind camera、cut、未完成履歴は再利用しない。

現在の3×3近傍のGI範囲で旧RGBをclampする。近傍も同じObject IDとdevice depth差で選別する。weightは `min(HistoryWeight, age/(age+1))`、既定0.9・上限0.95。採用時はageを最大32まで進め、棄却時は現在のRGBとage1へ戻す。AOによる暗化や、confidenceをRGBへ再乗算する処理は加えない。

半球samplingは描画成功数から作る64 phaseの有界列。ゲームのtickや乱数を消費しない。single-frameを選んだ場合の固定ray列は変更しない。

同一frameのdepth／exact IDを借用する `RenderAuthoringSample.Identity()` を追加した。Webでは既存depthとR32Uint IDの2画像、Windowsでは既存opaque depth／IDを参照する。Motion tableや前object poseを必要としない。LOD crossfadeと実際のMotion consumerの従来の併用拒否は維持する。

## 成功frameと失効

`ScreenGlobalIlluminationTemporalState.Prepare(camera,width,height,revision,reset)` はGPUを触らず、以前の成功frameを基にuniform候補を作る。`Commit` はGPU成功後に呼ぶ。同じreceiptの二重commitや古いreceiptを拒否する。Windowsの `CompletePendingFrames()` はimage readbackを伴わず、提出済みGPU workを完了させる。Webは既存のdraw transactionの成功後にmetadataを進める。

revisionはgeometry、incarnation、材質、Light／Emission、shadow、LODのmesh／coverage等が変わるたび更新する。安全な対応を持たない変更ではSSGI履歴を再利用しない。resize、renderer交換、camera cut、teleport、projection mode変更、rewind、cold復元でもresetする。Geometry変形や移動物体の正しいMotion対応は次段階。明示resetを伴わない動くgeometryを静止として宣言してはならない。

SDKの例は動く箱・照明・LODの変更を保守的な失効へ接続する。従って通常の動くSceneでは現在frameへのfallbackが多くなる。静止時には時間蓄積し、Cameraのみが動いた場合はsurface検査を経て再投影する。WindowsはGでGI、Tで時間蓄積を切替。WebはSSGI／蓄積ボタンを使う。

## 容量と検証

1920×1080の2Historyのread/writeは33,177,600byte。現在のraw／spatial／surface／resolveは合計33,177,600byte。Donor、opaque color、合成、G-buffer、shadow、guard、Copy、reload候補は別に計上する。Webの既存256MiB transaction上限は変更しない。

受入は初回＝現在値、2frame目のweight／clampのCPU照合、固定phase平均に対する誤差低減、移動Camera、cut、geometry／Light／LODの失効、失敗保持、cold復帰、3Runtime／SDKと資源回収を対象にする。Hi-Z、動くgeometryへのMotion再投影、局所reactive mask、画面外GI、Cornell評価拡充、全frame性能の認証は含まない。
