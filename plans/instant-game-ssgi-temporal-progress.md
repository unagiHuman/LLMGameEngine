# SSGI時間蓄積・受入結果

2026-10-23。静止geometry＋移動Camera向けのSSGI時間蓄積を実装し、配布SDK／3Runtime／実GPUで受け入れた。半解像度のLinearColor履歴とpacked surface履歴、再投影・depth／normal／exact ID棄却、3×3 clamp、最大32のageを提供する。[仕様](../spec/scene-ssgi-temporal-v1.md)／[全体計画](ssgi-implementation-plan.md)。

## 配布と試遊

- SDK：33 profile／1015 payload、参照snapshot2322 file。manifest SHA256 `5cd3252a074987b93c4cdc9efee37cb5bb84ee9b9f11241b9535b238ca9c9144`。
- 採用SDK：`artifacts/instant-game-ssgi-temporal-20261023/consumer-v3/consumer-runtime-ws7-2729d7d9/S`。src／sourcesなし。参照snapshotは `accepted-source-audit` に分離。
- SDKの `new-ssgi-temporal-game.ps1 -Name MyGi -OutputDirectory MyGi` で生成し、通常の `build-game.ps1 -Runtime CoreCLR|NativeAOT|Wasm` でBuildする。
- [試遊](http://127.0.0.1:8811/)／[起動script](../eng/play-ssgi-temporal.ps1)。Webは右drag＋WASD／Q/E、SSGI／蓄積ボタン。WindowsはG／TでGI／時間蓄積を切り替える。動く箱・Light・LODの変更は保守的に履歴を棄却し、停止したSceneでは蓄積する。

|対象|結果|
|---|---|
|Sourceなし・3空cache／空EM_CACHE|CoreCLR／NativeAOT／実LLVM WASM各137条件＝Host31＋Scene106。Compile9 file、engine ProjectReference0、DLL7。SDK内local feedのみ|
|Runtime照合|Host JSON・40byte保存・8192byte PCM同byte。WASM Scene数値差0。LOD途中122byteの保存も維持|
|両Windows|各180Present、Camera更新Core52／Native45回・移動16frame。通常画像転送0。renderer336/336・presenter23/23・handle9/9|
|Vulkan temporal|各9条件。298,422pixelで2frame目のclamp／weightをCPU照合、最大誤差7.45e-9。16phase平均に対する二乗誤差は単一frameの0.19662倍。Camera小移動・cut・無効frame保持・cold再開も確認|
|既存GI／LOD|黒Donor0・一定HDR／全ray平均誤差0、完全金属のDiffuse GI0。5段階の共通Depth 11,692pixelでmask不一致0／ID穴0|
|実Chrome|headless／Intel gen-12lp／fallback false。63＋Scene106条件、976×464の実描画。temporal 63,620pixel、CPU誤差1.49e-8、二乗誤差0.19683倍。Camera移動61,982pixelで履歴再利用。65×33→33×17の奇数寸法・GPU拒否保持・GPU0／audio closed|
|trusted入力|実Chrome Input domainのisTrusted経路で11条件。右drag／WASD、LOD境界weight.25、5段階、SSGIと蓄積切替。蓄積OFFの参照状態ではGI復帰canvas完全一致。物理deviceは未確認|
|Native画像|29組中28同byte。従来の戻りCamera補間1組は2,255pixel／最大9階調差、Camera uniform最大5e-6差を保持|
|回帰|RenderColorFeatures 141条件。旧303templateと旧SSGI preset／wrapper全byte保持。Temporal=falseのgraphも前回受理版と同byte、投影SSR本体は変更なし|

[受入集計](../artifacts/instant-game-ssgi-temporal-20261023/completion.json)、[SDK監査](../artifacts/instant-game-ssgi-temporal-20261023/sdk-summary.json)、[画素比較](../artifacts/instant-game-ssgi-temporal-20261023/accepted-windows/pixel-comparison.json)、[GPU記録](../artifacts/instant-game-ssgi-temporal-20261023/performance.json)、[整理記録](../artifacts/instant-game-ssgi-temporal-20261023/cleanup.json)を保持する。

## 接続と失敗保持

色Historyのextent指定と `StoreColorHistory(history,buffer,sourceSpace)` を一般APIへ追加した。数値結果をLinearColor／SrgbColorとして保持する意思を明示し、RGBA32F・retained・同一extent・単一storeを検査する。共通Plan12／ColorPlan35は利用時のみ選び、旧形式は維持する。

同一frameのopaque depth／uint IDを `RenderAuthoringSample.Identity()` から借用する。Motion tableを作らず、crossfade＋実Motionの拒否は緩めない。半解像度2Historyのread／writeは1080pで33,177,600byte、現在の4信号は33,177,600byte。Donor／HDR／G-buffer／guard／reload等は別に計上し、Webの既存256MiB transaction上限は変更しない。

`Prepare` はmetadataを進めず、Windowsは `CompletePendingFrames()`、Webはdraw transaction成功後にcommitする。前成功ViewProjectionとreuse／phaseを既存のscalar HistoryClock metadataへ渡し、通常の照明・材質値と区別する。revision・rewind・cut・resize・renderer交換ではcold開始する。GPU pixelsはゲーム保存へ入れない。

初回のlayer専用ID検査とopaque ID二重宣言、WebのPlan版検査を補正した。Native式の16引数制限／純粋式制限は維持し、行列を4行へまとめた。最終ブラウザーの拒否検査は、次の蓄積frameを描く前の画素／履歴を照合するよう修正した。失敗log・旧宣言と最終Source／製品を保持する。

## 費用と残る範囲

Windowsの1920×1080、180記録からwarmup10を除いたGPU stage和はCore中央値7.096ms／p95 16.563ms／最大132.759ms、Native中央値8.432ms／p95 15.727ms／最大51.554ms。native allocationは各447,061,616byte。Chromeは976×464、warmup4／12測定で中央値25.362ms／p95 51.053ms、測定中logical 130,466,116byte。機器・計測範囲は異なり、OS合成やdisabled構成との全frame比較・60FPSを認証する値ではない。

旧SDK・旧consumer・専用build／Cook中間物・試験profile・所有Tempを整理し、論理12,967,829,778byteを削除した。最新SDK／3形式のSourceと製品・参照snapshot・必要な記録を残し、共有cacheと他task／既存8807・8809試遊は変更していない。

SG1のhalf Color HistoryとSG4の静止World再投影を受入完了。動くgeometryのMotion再投影、局所reactive mask、LOD遷移中の履歴再利用、Hi-Z／費用調整、画面外Probe補完・Cornell評価拡充は継続する。現段階の動くgeometry／Light／LODは履歴破棄で対応する。透明GI／多bounce／Hardware RT・写実品質・全frame60FPSは範囲外。
