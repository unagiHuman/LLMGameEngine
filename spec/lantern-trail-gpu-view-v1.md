# Lantern Trail：通常表示とCaptureの分離

PR #5 (`16ceb55`) のゲームを既存Showcase共有GPUホストへ接続する。`TrailGame.cs`、`TrailScene.cs`、`TrailLook.cs`は変更しない。Windows CoreCLRの開発用ホストを対象とし、独立配布・Web・長時間性能の認証は後続とする。

## 実行と所有権

`LogicInputBatch → LogicSnapshot → TrailScene.Bind → ForwardRenderer.DrawSharedGpuFrame → SharedGpuPresenter.Present`を通常経路とする。GPU画像のexport/import、3slot、同一GPU、Ready/Released semaphore、正確なRelease acknowledgement、Present退役Fenceは既存実装を使う。各フレームは返信後に再利用する同期方式。別の汎用エンジンやPresent実装は追加しない。

`GraphicsShowcaseConsumer.cs`は既存`GraphicsShowcase.cs`からConsumer／Window／wire型を抽出した共有ソース。元のShowcaseとLive Showcaseも同じソースを使う。ゲーム接続時だけキーボードのheld／pressed状態とタイトルを渡す。既定ShowcaseのSpace/C/Esc操作は維持する。Lantern TrailではWASD／矢印・Shift、Space、1/2、Enter、Backspace、P、I、Escを制作ホスト側で処理し、フォーカス喪失でキーを解除して停止する。

通常表示は1920×1080で描画し、既存1440×810のWindowへGPUで縮小する。RGBA取得、BGRA変換、GDI描画は通常経路にない。`LastReadbackObservation`のCopies／HostMappedBytesと、ConsumerのImageReadbackBytes／CpuImageTransferBytesを確認する。明示的なCapture要求だけが画像を読む。Consumerの診断Captureは通常転送の観測と別集計であり、Capture画像が0byteという意味ではない。

既存packageの256px保存上限は保持する。採用済みIR／Material programを256×144へexportし、既存`CreateGpuPresentationRenderer`が1920×1080を選ぶ。offscreen制作Sessionは512×288。各解像度とDLL／Source hashをCapture receiptに残す。正式な配布profileへの統一は別工程。

## 見た目のトランザクション

Previewは私有Sessionに共通Planを適用し、GPU表示候補のDrawを読み戻しなしで確認する。表示側のハンドル採用と再接続成功を確認してから、Session／Shown／revisionを更新し、旧GPUを回収する。表示側のimport拒否では旧接続・旧Session・ゲームSaveを維持し、候補だけを回収する。AcceptはShownを採用、Revertは採用済み設定から候補を作る。いずれもゲームルールを変更しない。

IPC切断／timeoutはimport拒否と区別して再起動が必要な障害とする。Consumerが終了したことを確認してから共有画像を破棄する。終了未確認の場合は所有物を保持する。正常終了ではPresentをdrainし、Consumerとproducerのnative資源・NT handleの回収を記録する。

## ローカル制作要求の版

返信`current.revision`はホスト存続中の見た目の版。成功したPreview／Accept／Revert（キーボード操作を含む）で単調に増える。Session内部の局所revisionとは分離する。ゲームTickとは独立し、pause／resume自体はこの見た目の版を進めない。

```json
{"sequence":1,"action":"inspect"}
```

返信の`current.revision`を読み、変更要求へ`expectedRevision`として入れる。

```json
{"sequence":2,"action":"preview","expectedRevision":2,"look":{"id":"night","sun":{"x":-4,"y":6,"z":2},"lightColor":{"x":0.4,"y":0.6,"z":1},"intensity":1.4,"ambient":0.08,"floor":{"x":0.08,"y":0.18,"z":0.23,"w":1},"stone":{"x":0.2,"y":0.25,"z":0.34,"w":1},"tint":{"x":0.85,"y":0.95,"z":1.15,"w":1}}}
```

数値2は例であり、毎回実際の返信を使う。`look`は返信の`current.appearance.shown`をコピーして変更できる。`preview/accept/revert/pause/resume`はexpectedRevision必須。欠落は`EXPECTED_REVISION_REQUIRED`、不一致は`STALE_REVISION`で拒否し、再inspectを促す。拒否ではCook・GPU再接続・版・ゲームSaveを変更しない。inspect／captureはexpectedRevision不要。

Sequenceは単調な処理番号。再送は`duplicate/SEQUENCE_ALREADY_SEEN`を返し、再実行しない。拒否済みSequenceも消費するため、再取得後は新しい番号で送る。版の競合検知と二重実行防止を混同しない。64KiB上限と原子的なrequest／response file更新は維持する。これはサンプルのローカル入口であり、複数クライアントを公平に調停する共通RPCではない。

## 確認

レビュー追補：heldと入力イベントを分離し、press／focusを発生順に送る。非アクティブ中は停止を強制し、明示focus復帰後にも自動再開しない。Inspectの`playbackState`はrunning／paused／previewing、`pauseReason`はuser／focus-lost／capture／preview、`appearanceRevision`は従来revisionの明示名、`connectionState`はconnected／preparing／disconnected。停止状態で見た目revisionを進めない。

preparing／capture／長いdrawingはworkerが1秒ごとに10秒leaseを更新する。同一操作の上限5分、通常idle30秒は維持する。GPU処理は所有threadだけで行い、wireのrequest／replyを直列化する。JSON不正・EOF・timeout・Release異常は接続障害であり、通常import拒否へ戻さない。`Boundaries`で実35秒遅延と通信異常の回収順を確認する。詳細は[配布工程の進捗](../plans/lantern-trail-delivery-progress.md)。

`eng/lantern-trail.ps1 -Action Smoke`で対象Buildと実GPU操作・固定画像・候補拒否・revision境界・回収を確認する。測定区間は24frame準備後の120frame、固定64Hzの入力1step／frameとScene binding・GPU draw/share・IPC・Present退役返信を含める。Capture・候補生成・起動は区間外。これは通常フレームの作業時間であり、物理scanout、実時間scheduler、長時間60FPSの認証ではない。元のoffscreen制作確認は`-Action Verify`。

同条件の近景・全景をPR #5と比較し、通常転送0や資源回収を画質合格の代用にしない。近景の影の縞・段差は残務として保持する。結果と保存先は[進捗](../plans/lantern-trail-gpu-view-progress.md)へ記録する。
