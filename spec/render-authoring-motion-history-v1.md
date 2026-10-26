# 共通Motion／View History v1

2026-10-11、`codex/webgpu`。[公開C#例](../assets/showcase/render-authoring-motion-history/SceneRecipe.cs)をWindows CoreCLR／VulkanとWebGPU `render-authoring-webgpu-v1`で使う。既存Windows描画実装・通常開発環境を維持する。[操作](../assets/showcase/render-authoring-motion-history/README.md)／[実行結果](../plans/render-authoring-motion-history-progress.md)へ。

## 制作する

`RenderAuthoringBuilder.History`でColor Historyを宣言し、`HistoryResetScope(history, RenderAuthoringHistoryResetScope.View)`を設定する。`RenderAuthoringSample.Motion()`と`RenderAuthoringSample.History(history)`を同じpost Shader／Computeへ束縛し、`RenderMotionShader.Sample`の`PreviousUv`で前回のColorを読む。`Valid`がfalseなら現在Colorへ戻す。`StoreHistory`で成功した出力を次frameへ保存する。

例は通常CPU Meshのrigid Motionを使い、現在Color25%＋前回Color75%を表示する。独立した`NumericHistory`はShared scopeの1×1カウンター、初期値3・毎成功frameにstepを加算する。`NumericHistoryInput`のstep変更と`HistoryClock`のclock変更ではHistoryを初期化しない。数値状態のproducerにView Historyを読み込む宣言は禁止し、数値input併用時のColor HistoryはView scopeを要求する。

これは作者が選ぶ単純な時間blend。Motion.Validは物体／Camera対応であり、前frameの遮蔽・露出面を判定するdisocclusionやTAAの品質保証を追加しない。生成Geometryのrigid Motionは引き続き無効。

## 初期化の範囲

|成功frameで検出する変更|Motion|History|
|---|---|---|
|初回／新owner／Scene・Plan交換／resize|無効、新baseline|全て初期値|
|明示cut／projection mode／appearance変更|無効、新baseline|ViewがあればViewのみ、Shared数値状態を継続|
|Run／Build／Asset／RenderEpoch変更|無効、新baseline|全て初期化|
|SimEpoch変更／tick巻き戻し|無効、新baseline|全て初期化|
|通常Camera／pose移動／同tick／適用済jitter|対応物体を有効にする|継続|
|HistoryClock／NumericHistoryInput値変更|継続|継続|

Bindingの不連続は同frameのcutより優先する。共通C#は既存`ForwardFrameInput.TemporalResetReason`とpacket4 exportの`resetReason`を使用する。Browserの`resetViewHistory(reason='camera-cut')`はViewのみ、`resetHistory(reason='explicit')`は全Historyの明示初期化を予約する。View宣言がない場合のView-only要求は拒否する。

## WebGPUの成功時採用

Motionを使うownerはHistoryごとにaccepted／candidateの2bufferとimmutable initialの1bufferを所有する。初期化対象の読取だけinitialへ切り替え、成功したproducerをcandidateへ保存する。GPU finite guard、queue完了、History copyとcommit scopeが全て成功してから、History front・世代・frame数・前Camera／poseを一括採用する。

通常postへのNaN、候補交換失敗ではaccepted History・Color／Depth／diagnostic buffers・世代・前成功Motionを維持する。明示初期化の予約は失敗後も保持し、次の成功で消費する。appearanceのUniform変更もMotion ownerでは直ちにaccepted Historyを書き換えない。`inspectHistory()`のreceiptは採用済み状態だけを返す。各HistoryのgenerationはそのHistoryが成功時に初期化された回数、owner generationは成功したHistory初期化batchの世代であり、0HistoryのMotion cut数を表さない。

追加initial bytesを既存256MiB候補owner予算へ算入する。宣言Pass／Buffer／History上限、保存schema、packet4、Motion table ABIは維持する。通常画像CPU転送は0、guardの16byte receiptと明示診断readbackを区別する。

Windowsは既存scope・Fence・History経路を利用する。今回のWindows失敗保持確認はCPU事前拒否であり、通常post Color NaNのrollback保証を追加しない。非Motion Browser Historyの既存実行経路も維持する。

## 今回の範囲

代表のopaque CPU Mesh、Nearest／Clamp View Color読取、Shared数値状態を確認する。生成Geometryの前頂点対応、前Depth／Identityによるdisocclusion、品質用Temporal resolve、Transparent、NativeAOT GPU／SDK／一般Gameplay WASM／他Target、1080p長期性能は後続。[実行結果](../plans/render-authoring-motion-history-progress.md)で実装・通常確認・正式受入を分けて記録する。
