# Live比較SessionのUI入口とclock・History世代 v1

既存の[Live制作Session](live-authoring-session-v1.md)へ、同じ命令検査を使うUI入口と、Capture開始／実Draw完了のHistory記録を追加する。対象はWindows CoreCLRのGraphicsShowcase Live host。Session再起動後の永続復元、一般Simulationのrollback、GPU資源の保存はこの版に含めない。

## 同じ命令処理と読み取り状態

`LiveComparisonSession.ProcessRequest(request, elapsed, camera, revision, source, resetHistory, resetModule, inspectHistory = null)`は、CLIの`TryProcess`と同じ`Execute`を使う。戻り値は命令の受理／拒否を表す。Captureの完了は後から`LastReply.Status = completed`で通知する。UIはreplyファイルを読み直さず、getterで通知を受ける。

revision、名前、clock、容量、busy、重複ID、比較条件の拒否はreplyへ保存する。request処理中のIO／権限エラーは`LIVE_SESSION_REQUEST_IO`のrejected replyへ変換する。reply自体を保存できない場合は`LIVE_SESSION_REPLY_IO`のIOExceptionを上位へ伝える。`LastReply`は保存前に更新し、保存エラーを受理済み状態の取消と取り違えない。

`LastAcceptedCommand`は受理した`Execute`の命令を保持する。Capture完了や拒否で上書きしない。CLI命令が受理された時、hostはこの値を使ってconsumerのPause／Camera状態も同期できる。

| getter | 内容・上限 |
| --- | --- |
| `LastReply` | 最新の命令ID・状態・revision・Code・Path。文字列と数値のみ |
| `RequestCount` | 受理済み命令IDの数。256まで |
| `Images` | label順の`LiveSessionImage[]`。8まで。Cameraと世代snapshotの全配列をコピー |
| `Bookmarks` | Name順の`LiveSessionBookmark[]`。16まで。PoseのEye／Direction／ViewProjectionをコピー |

getterの結果を変更してもSession内の値は変わらない。image receiptの投入時もCameraとsnapshotをコピーする。Module／Graph／callback／Renderer／GPU owner／native buffer handleは保持しない。画像pixelはgetterへ含めず、保存PNGのPath／SHAを返す。

clockはfiniteの0〜86400秒。再生時刻は`StartTime + i * StepSeconds`、i=0..WarmupFrames。Stepは0より大きく0.1秒以下、WarmupFramesは0..240。時刻を受け取る、進める、receiptを検査する各入口でこの契約を確認する。

## Captureの世代snapshot

`LiveSessionCapture.GenerationSnapshot`はnullable。新しく観測するCaptureでは、次のDTOのみを保存する。

```csharp
LiveSessionHistoryGeneration(
    string Id, string Resource, string Source, ShaderSemantic Space,
    long Generation, long Frames)

LiveSessionHistoryClock(
    float Time, long? Sequence, LiveSessionHistoryGeneration[] Histories)

LiveSessionGenerationSnapshot(
    string ClockPolicy, LiveSessionHistoryClock Cold,
    LiveSessionHistoryClock? Completed)
```

`ColorHistoryState`からId／Resource／Source／Space／Generation／Framesだけをコピーする。ReadBuffer／WriteBuffer、Valid、Initial、画像の内容、native資源は保存しない。historyはId順に整列し、24個まで。空配列も有効。Id／Resource／Sourceは空白だけ・control文字・256文字超過を拒否する。Id／Resourceの重複、未知のSpace、負のGeneration、不正なFramesを拒否する。

生成JSONのSpaceは`None`／`LinearColor`などのenum名を文字列で公開する。従来のSession recordにはenum fieldがなく、既存fieldのencodingは変えない。

`ClockPolicy`は`start-plus-index-times-step-v1`。現在の`HistoryPolicy`は`all-cold-clock-replay`。TimeはhostがそのFrameへ渡す制作clockであり、GPU内部clockをreadbackした値ではない。

| 時点 | clock・sequence | History |
| --- | --- | --- |
| Cold | Time=StartTime、Sequence=null | 全Frames=0 |
| 最終Draw完了 | Time=Capture.Time、Sequence=その実Drawのsequence | 全Frames=WarmupFrames+1 |

`Execute`のoptional `Func<ColorHistoryState[]> inspectHistory`は、Captureで`resetHistory("session-replay")`と任意の`resetModule(StartTime)`を呼んだ後にだけ実行する。cold snapshotをコピーしてReplayへ保存し、callback自体は保存しない。開始前の古いHistory観測をcoldとして使用しない。

`CaptureForFrame`のtokenではCompleted=null。hostは最後のGPU Drawが完了し、次Drawをsubmitする前に`InspectColorHistory`を行い、`AttachCaptureGenerations(capture, histories, sequence)`の返却tokenを対応するPresent／PNG完了まで運ぶ。Sessionがbusyの間は各Drawをdrainするため、次のDrawのcounterを誤って取り込まない。通常frameでのHistory検査や毎frame snapshotは追加しない。

Attachは新たなコピーを返す。cold／completedのlayout（Id／Resource／Source／Space）と、そのCapture内のGenerationを一致させる。途中reset、History追加／削除、観測が最終Drawより前／後にずれたFrames、非正sequence、不正clock、未知policy、未完了snapshotは拒否する。`Complete`でもsequenceとsnapshotを再検査してからlabelを確定する。Attachの失敗時に不正receiptを保存しない。

Attachが`RenderContractException`で拒否した場合、hostはCodeを対応するPendingPresentationへ保持し、実PresentのACK後に`Complete(capture, sequence, capturePath, generationFailure: code)`へ渡す。CompleteはそのCaptureをrejected replyへ変換し、以前のlabelを保持して、一時CameraとReplayBusyを解放する。世代不一致でLive host全体を終了させない。通常frameへの検査追加はなく、失敗後もSession命令を受理できる。

## A/Bの受理条件と旧receipt

従来のCamera、解像度、StartTime、StepSeconds、WarmupFrames、最終Time、ModuleReset、HistoryPolicy、PNG SHA検査を維持する。新しいsnapshotがある双方では、clock policyとhistory layoutが一致し、各Captureのcoldが0frames、completedがWarmupFrames+1framesでなければならない。

**A/Bの実Generation番号の一致は要求しない。** A/Bはそれぞれresetして開始するため番号が異なる。検査するのは、各Capture中に同じgenerationを使い、同じlayoutとclock列からcold→最終Drawを観測したこと。

片方だけGenerationSnapshotがあるペアは`LIVE_SESSION_COMPARISON_HISTORY_SCOPE`で拒否する。双方nullは旧比較条件の互換経路として受理する。古いJSONにfieldがない場合もnullとして読み、新しい旧scopeのJSONでは`generationSnapshot:null`を明示する。旧経路には世代／最終Draw counterの観測証拠がないことを比較HTMLに記載する。新しい観測と同等の保証として扱わない。

`ModuleReset=false`はGPU History resetと制作clock列だけの比較。trueは`IRenderLivePreviewReplay.ResetPreview`を呼んだことを示す。hookが任意CPU内部状態を正しく初期化したか、一般ゲームSimulationをrollbackできたかは認証しない。hook／inspection callback自体が失敗した場合のGPU History復元も保証しない。

## 限定確認

`LiveSessionGenerationChecks.Run(output)`は新しい出力先だけを使い、命令受理／拒否、cold／completed／A/B条件、24History上限、非finite clock、不正snapshot、deep copy、生成JSONの新旧receipt読み取りをCPUで確認する。PNGは小さい合成fixtureであり、描画品質やGPU動作の証拠にしない。`checks.json`へstatus／count／checks／scopeを保存し、exit 0／1で結果を返す。

旧23確認の再実行や合算はしない。native比較UI、実Captureのsequence／clock／History記録、共有Presentと資源回収は別の限定実機確認で扱う。海の参考画質、GPU高速化、60FPSの達成判断とは分ける。
