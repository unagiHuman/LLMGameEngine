# Live比較Sessionの画面操作 v1

Windows CoreCLRのGraphicsShowcase Live hostで、Game Viewの**Kキー**から比較画面を開く。**Iキー**のShader部品診断と併用できる。比較画面は別owned windowであり、GPU表示の解像度・共有slotを変えない。閉じる／Escはこの画面を隠し、ゲームを終了しない。

```powershell
eng/render-session.ps1 -OutputDirectory artifacts/my-live -Command show
```

上記CLIも同じ画面を開く。通常のCLI Capture／比較は引き続き利用できる。[既存Session契約](live-authoring-session-v1.md)／[clockと世代の契約](live-session-generation-v1.md)を参照する。

| 操作 | 内容 |
| --- | --- |
| Pause／Play | 制作clockを停止／再開し、Game ViewのSpaceによるPauseも同期する。Playは両方を解除 |
| Seek time／Seek | 指定秒へ移動して停止。Historyをcoldへ初期化。途中の時間列は再生しない |
| Bookmark／Save view／Restore view | 名前付きCamera保存・復元。現在の照明・露出を保持 |
| Capture start／Step／Warmup frames | 同一Cameraを固定するcold再生の条件。Start+i×Step、i=0..Warmupの全Warmup+1 frame |
| Capture A／Capture B | A/Bの実PNGとSource・revision・Camera・clock・History世代receiptを保存。完了後はPause |
| Compare A/B | 保存済み条件・世代scope・PNG SHAを照合して比較HTML／JSONを作る |
| View A/B | 成功した比較HTMLを標準browserで開く。操作時だけ保存画像を読む |
| Authored camera／Free camera input | 作者Cameraへ戻す／通常FreeCamera入力を有効にする。GPU HistoryのCamera cutを同期 |

入力はInvariantの数字、名前は既存ASCII契約。Start／Seekは0..86400秒、Stepは0より大きく.1秒以下、Warmupは0..240。UIは解析できない／非finiteな数字を拒否し、範囲・owner revision・容量・busyの検査はCLIと同じ`ProcessRequest`へ送る。受理済み命令256、bookmark16、画像label8の上限を表示する。

クリック時点のrevisionと一意な命令IDを送る。直後から入力とmutationボタンを無効にし、同じIDの完了／拒否を待つ。Captureはacceptedだけで解除せず、completed／rejectedまで保持する。別CLI返信でpendingを解除しない。Capture中のSource採用延期と、失敗時の旧label保持は既存Session契約に従う。

consumerはowned BUTTONの通知を一度送る。SessionがあるGame ViewのSpace／F／RMBも同じPause／Play／Camera命令へ接続する。hostはその命令を上限4のqueueへ受け、共有frameをdrainしたmain laneで検査・実行する。UIの返信をconsumerが受け取り、後続frameでpending解除を確認するまでは、CLI命令をファイルで待機させる。別命令でUI返信を上書きしない。metadata更新は未送信のPause／Camera同期指示を保持し、送信後にだけ消費する。GPU laneへModuleやUI callbackを渡さない。readonly statusには最新返信、保存Camera名、Capture条件・Source・revision・実sequence・cold／完了History generationとframesを表示する。snapshotに含まれない一般Simulation状態を同一と主張しない。

clock表示は開いている画面で最大250msごとに更新する。文字入力中のEDITを上書きせず、metadataは操作・Capture結果・Reload時だけ作る。通常frameのGraph走査・History検査・画像readbackは追加しない。UI clockだけの更新で`live.json`を書き続けない。native statusは最大16,384文字、preview外の詳細は`session/<label>.json`へ保存する。

比較windowへfocusが移る時はRMB操作・cursor clip・held keysを解除する。比較windowの文字入力やSpaceはゲームCameraへ送らない。作成途中の失敗もauxiliary HWNDを回収し、主Game ViewのCloseとは分ける。

この版はLive hostの比較UIとGPU Historyの観測である。全DebugConsole profile、Session再起動後の永続復元、一般Simulationのcheckpoint／rollback、GPU pixel／resource保存、全Targetの認証は後続。

検査用の`ENGINE_SHOWCASE_SESSION_UI_CHECKS=1`はLive自体のowned controlに限る。`session-ui.test.request.json`から入力欄の設定・BM_CLICK・hide/showと状態読取りを行い、実native controlの返信を報告する。通常実行では読まず、他アプリ・任意HWND・外部browserの操作を受けない。検査hookと実操作を区別する。
