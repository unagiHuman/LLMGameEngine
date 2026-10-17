# Lantern Trail：レビュー境界からWindows／Web配布へ（2026-10-17）

依頼順は、PR #6の入力・通信修正と統合、ソース不要のWindows CoreCLR配布、同じゲームのWeb実行、固定Captureによる影の調整。元のrootの未コミット611entryを保持し、独立worktreeで実装する。

## 入力・通信の追補

保持キーは集合のまま、押下／focusを受信順のイベント列に分離。KeyUp後の再押下を残し、held集合とrepeat-bitで自動リピートを抑制する。focusの最終状態も送信し、非アクティブ中の操作・JSON resumeで再開しない。Inspectは`playbackState/pauseReason/appearanceRevision/connectionState`を返し、appearance Pendingとpreview停止を区別する。

処理中はGPU操作を所有threadに残し、別の通信workerが期限付きleaseを更新する。通常無通信30秒は維持し、preparing／capture／drawingには1秒ごとの更新と10秒lease、同じ操作に5分の絶対上限を設ける。終端処理はworkerを停止してclose／退役Fence／子process終了を確認する。JSON不正、EOF、timeout、Release契約違反を切断へ統一し、Consumer終了確認より先に共有producerを破棄しない。

検証入口は`eng/lantern-trail.ps1 -Action Boundaries`。同じ受信単位の2→Enter、Space×2、Space→focus喪失、repeat、同じ見た目のPreviewを確認する。実35秒の準備待ちでは旧画素とSave・接続を保持。ハンドル採用後終了、不正JSON、Release欠落、返信欠落ではproducerの回収順を検査する。強制終了したconsumerのNative破棄receiptは捏造せず、OSによるprocess終了とproducerのNative回収を記録する。Producerだけを終了させる別検査ではConsumerが自律終了し、21／21 Native・NT9／9回収を確認した。

証拠rootは`C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/lantern-trail-delivery-20261017/`。最終`boundaries-final/run/boundary-report.json`は15条件passed、同じ製品の`normal-run/gpu-report.json`で旧22条件も確認する。Producer終了検査は`peer-exit.json`。元Showcase互換は`showcase-native-final/`のNativeAOT Publish／実4Present／回収。工具のJunctionは既存の厳密なNative Shaderガードに拒否されたため、固定Slangを私有工具dirへ同byteで物理配置した。ガードを緩和せず、失敗runも保持した。Windows配布／Web／影の進捗と最終検証は工程の完了時に追記する。

## ソース不要のWindows配布

`eng/publish-lantern-trail.ps1`でCoreCLR自己完結版を生成した。初回nullable境界と出力境界の失敗を保持し、`artifacts/lantern-trail/windows-v2/player/`が動作確認済み。205file／90,001,866byte、runtimeと昼夜のCook closureを含む。Game/Scene/Lookの作品3fileは変更していない。

移動先は証拠rootの`windows-isolation-v1/moved-player/`。同じ作業ツリーのsrc/assets/eng/.cache/.toolsを隠し、配置先だけを一時的に書込禁止にして、SDKなしPATH・存在しないDOTNET_ROOT／NuGet・空のcwdで実行した。8条件passed、入力からクリア・Save/Restore・昼夜／Revert・1080p Capture、通常208frameの画像転送0／Cook0、全資源回収を確認。配置ファイル全hashは実行前後で不変、データは別directoryだけへ保存した。別OS／別GPUでの認証ではない。所有するSourceとACLはfinallyで復元済み。

契約・通常プレイ・生成は[Windows Player](../spec/lantern-trail-player-v1.md)。ビルド時manifestへSourceと実DLL／描画payloadを固定し、通常プレイはSource走査と制作Sessionを呼ばない。制作モードは明示CLIに残す。F5／F9、JSON save／loadで保存先を分離する。
