# ConsoleのHistory付き描画Plan保存 v1

2026-10-04の「では実装よろ」。長期設計§8.2とUE対応表D6の色History基盤を、通常の制作・保存・再開へ接続する。TAA/TSRやGPU History checkpointの完成ではない。

## 保存と復元

`render pipeline build --color-plan <schema3.json>`でHistory付きDPV2を作成し、`project open --pipeline <pipeline.dpv2>`でConsoleへ交換できる。Visual assetのencoding1、DPV2上限512KiB、asset上限1MiB、wire上限4MiBは維持する。所有Cook/Textureと宣言をSnapshot/journalへ保存し、authoring folderや元payload fileを再開時に要求しない。

保存するのはHistoryのid、色空間、initial RGBA、Store元、Pass/Shader/Texture接続、Uniformである。GPU read/write bufferのpixels・native handle・Frames/Generationは保存しない。別Runner、Reload、新Renderer、表示接続の再作成はinitialからcoldで開始する。一回目の描画後はValid=true/Frames=1となり、継続描画で再蓄積する。GPU cacheはSimulationへ戻さない。

完全SnapshotのGame、入力記録、Scene、branch、code/sim/render epoch、Visual payloadは復元前後で照合する。Color/Depth/Object ID/Shadowはそれぞれ返された現frameのhashと一致しなければ拒否する。History付きの旧warm Rendererと新cold RendererのColor一致は保証しない。Historyなしの既存画像一致契約は維持する。明示的な同じ初期値・同じ入力・同じ描画列の再実行と、温まったGPU状態のcheckpoint復元は別である。

## 診断で余計なHistoryを進めない

`CapturePipelineDevelopment`/`CapturePipelineDevelopmentPreview`は直前の描画入力を保持する。Tick、SimEpoch、RenderEpoch、RunId、BuildHash、asset identityと、Camera、Instances、Ui、Profile、Shadow/Instancing flagsを検査する。資源は既存の同一asset検査を通す。fullとpreviewのcanonical/hashは別envelopeなので、描画入力が一致する限り再利用し、返答を現在の検証済みbindingへ結び直す。

Preview後のfullは保持されたGPU画像をcopy-only Graphで取得する。draw/dispatch/Store/swapを行わず、ColorはPreviewと同一、Depth/Object ID/Shadowもその描画のattachmentである。以後の同入力fullはprivate診断cacheを使う。Pause、Capture、Selection、Source、拒否後の同期でHistoryを進めない。公開capture配列/Graphはコピーし、呼出側からprivate cacheを変更できない。

Uniform更新、明示Reset、直接のPipeline描画は再利用cacheを無効化する。変更された描画入力は同Tickでも新frameを描く。Directの`CapturePipeline`/`DrawPipeline`は従来どおり呼出しごとに進める。一般Camera cutは`ResetColorHistory(reason)`を呼ぶ。Consoleのbranch変更、SimEpoch変更、Tick後退は自動Resetする。連続Camera移動ではResetしない。

## Viewと失敗

小さい完全診断Rendererと1920×1080 GPU表示Rendererは独立のHistoryを持つ。GPU表示は実際のdrawごとに進み、通常画像readback/CPU画像転送は行わない。診断画像は表示Historyのcheckpointではない。画像比較を行うときはView、extent、初期条件、描画frame列を揃える。

RendererObservationの`colorPlan.histories`で所有宣言を公開し、`temporalHistory`にenabled、plan-only-reset-on-renderer-create、view=diagnostic、crossRunnerColorIdentity、各cacheのFrames/Generation/ResetReason/extentを載せる。Snapshotの状態とは分離した実行診断である。CLI capabilitiesのconsoleColorHistory=true/historySnapshotPixels=falseで発見できる。

asset候補は別Rendererで描き、finite結果、Frame binding、実返信予算を検査してから交換する。失敗した候補を正常回収し、旧Rendererのwarm cache・完全State/frameを保持する。Preview同期はcopy-onlyなので候補前の診断でHistoryを進めない。

通常captureの返信予算拒否時、Historyをまだ進めていなければ既存の旧State/frame保持へ戻せる。進めた後の拒否は`DEV_PIPELINE_TEMPORAL_RESTART_REQUIRED`として不確定なnative変更を伴う既存Runner終了経路へ流し、旧GPU cacheへrollbackしたと称さない。device/fence failureもrestart-required契約を使う。最後の完全checkpointからPlanをcold復元できる。

## 確認と範囲

確認は`eng/verify-render-history.ps1 -OutputDirectory <new> -Gpu`と`eng/verify-development-color-pipeline.ps1 -OutputDirectory <new> -ColorPlan <history.json> -AlternateColorPlan <alternate.json> -FailureColorPlan <nonfinite.json> -Gpu -SdkV2`。後者は所有closureをdetachし、Console exchange、Preview/full非advance、別PID cold復元、branch Reset、拒否時旧warm保持、1080p実Present/通常転送0、資源回収を確認する。結果は[進捗](../plans/development-history-progress.md)を参照する。

一般Buffer/Image/Material/View、motion vectors/reprojection/disocclusion、GPU history pixel checkpoint、Neural Console併用、他Target、長期性能・60FPS、正式保存点は別工程。
