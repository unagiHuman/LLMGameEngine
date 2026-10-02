# 開発Consoleの軽量プレビュー

2026-10-03の追加依頼「次よろしく」により、[固定Tick再生](development-realtime.md)の後続として、通常表示の転送・検証を軽くする。既存の完全Snapshot/FrameBundleや正式保存点を置き換えない。

## 通常再生

`previewAdvance`は1〜16 Tickを同じRunner所有スレッドで進める。GameState、前後のGameState hash、run/generation/PID/request、Build/Source、Code/Sim/Render epoch、Visual manifest、Colorとpass timingを専用の`DevPreviewReply`で返す。資産payload、入力Tape、journal、Depth/ObjectId、field provenance、ソース、native資源の全観測は通常返信に含めない。

PreviewState hashは`p6-preview-state-v1`の識別子を付けた別形式。完全State hashではない。PreviewFrameSequenceも完全FrameBundleのFrameSequenceから分ける。Consoleは識別子、Tick進行数、GameState/hash、epoch、画像hash・長さを検証してから表示する。

Sessionは検証済みの静的状態を内部で再利用し、候補の全Tickとcommand journalを進める。各TickのPhysics/入力検証は残し、GPU描画成功前にauthoritative Stateを公開しない。pending Dataがある場合は既存の完全検証経路へ切り替える。RendererはVisual manifest/RenderEpochに対応する内部コピーのMesh/Materialを再利用する。GPU資源の所有・Fence・回収方式は変えない。

初回の軽量プレビューはCaptureDevelopmentを使い、GPU内部のDepth/ObjectId/shadow readbackを残した。2026-10-03の追加依頼「次に改善候補を試して」で、通常再生をColor専用取得へ切り替える試行を行う。描画するshadow/Depth/ObjectId attachmentは維持し、GPUから転送・CPU変換するplaneだけを減らす。完全Captureの取得契約は維持する。

`CaptureDevelopmentPreview`は独立した`ForwardColorCapture`を返す。Depth/ObjectIdを空にした完全Captureとは扱わない。Color用Graph、実copy/map範囲、Fence完了、資源観測を持ち、既存readback bufferの先頭Color範囲を使う。GPU allocation自体は減らさない。新しい描画スレッドやGPU資源所有は導入しない。

同じBuildの従来取得対照は、試験用環境変数`ENGINE_DEVELOPMENT_PREVIEW_READBACK=full`を用いる。未指定/`color`では新経路を選び、未知の値は起動時に拒否する。対照でもConsoleへ返すPreview形式・画像解像度・ゲーム入力は変えない。通常UIへこの実装上の試験設定を追加しない。

## 完全な診断・復元

Consoleは最新のプレビューと最後の完全Snapshotを別に保持する。プレビューを完全な復元Checkpointとして扱わない。Pause、Step、Reset、Data/Asset更新、Capture、Reload、オブジェクト選択・Source参照の前には現在の完全Snapshotとフレームを取得する。再生中のCapture/選択は進行中のバッチが終わるまで待つ。

取得した完全状態の要約とColorは直前のPreviewに一致する必要がある。Snapshotの状態変化がない場合にも、完全FrameBundleが旧Tickなら再描画して結び直す。古いObjectId/provenanceを最新Preview画像の診断に流用しない。

Runnerが完全取得前に終了した場合、最新PreviewのGameState/Colorと最後の完全Snapshotは保持するが、Previewだけから全履歴・pendingを復元できるとはしない。Inspectorに最後の完全復元SnapshotのTickを表示する。通常の再ビルド失敗時は、事前に取得した最新の完全状態と旧Runnerを保持する。

Preview非対応の既存SDK v2 glueは能力情報で判断し、従来の`advance`へ戻す。新規SDK生成ゲームにはPreview対応Presentationを含める。既存ゲームのコードを自動で上書きしない。

## 今回の確認範囲

`eng/verify-preview.ps1`は両Runtimeの単独Tick/完全advanceとの全Snapshot・履歴一致、Data、goal/入力終端、上限・拒否、候補の独立性を確認する。従来advanceの専用確認も共有部分の変更に対応して行う。

`-Gpu -SdkV2`はSample両RuntimeとSDK v2 CoreCLRで実Win32再生、Previewからの完全取得、Pause/Capture/選択・Source、Texture更新、実再起動の状態保持、失敗したBuildでの旧ゲーム保持を確認する。合成した不正返信の検証は、実Physics/GPU実行の証拠と区別する。

測定は同じ固定入力の112 Tick。目標64HzのSimulation TPS、WM_PAINTで新しい画像を描いた回数、Preview返信量を別々に記録する。再生時間はgoalのPreviewが受理された時点までで、完全診断の取得は区間外。前回の最終完全返信までの時間とは取得条件の差がある。性能未達を成功値へ置き換えず、モニターのPresent FPS・長時間・他Targetをこの確認だけで認証しない。

Color専用試行の主要経路は`eng/verify-color-readback.ps1 -SdkV2`で確認する。Sample CoreCLRのfull対照を先に1回実行し、次にColorのSample CoreCLR/NativeAOTとSDK v2 CoreCLRを各1回実行する。色と全状態の完全取得時の一致、full↔preview切替、編集・再起動・失敗保持、実copy/map・Fence・正常Disposeを確認する。Colorは256×256×4=262,144 bytesを1planeだけcopy/mapし、完全取得は4planeへ戻る必要がある。変更しないSimulationのCPU同値試験、旧全回帰、正式保存点監査は追加しない。性能比較は結果を記録し、60FPSを合格へ緩めたり成功するまで測り直したりしない。
