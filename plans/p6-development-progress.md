# 新ゲームの開発Console・Reload統合

2026-10-02（日本時間）。ユーザーの追加依頼で、P6のGravity Gateと公開SDK生成ゲームへ開発操作・Reloadを接続する。[追加受入](../spec/p6-development-integration-acceptance.md)と詳細補遺v1〜v6を実装前または該当変更前に固定した。既存P6の保存Source `7cb0996` と旧検証は保持する。

現在は実装と作業ツリーでの試作検証まで。保存Sourceのfresh clone・同Source hosted CPU CIによる正式受入は準備中。以下を実装したが、正式結果と性能の全達成をまだ主張しない。

- 別Runnerを操作するWin32開発Console。対象project、Play/Pause/Step/Reset/Capture、Object ID選択、Inspector、Source jump、RenderGraphとPass時間を表示する。
- 完全なGameSave、入力Tape/pending、編集Scene、実行Scene、Data/Code/Render epoch、journalを含むSnapshot。旧Runnerを保持したまま候補を構築・復元・検証して切り替える。
- 型付きData transactionとUndo、停止中の非進行境界と次Tickでの適用。不正な候補は旧Stateを保持する。
- CoreCLRは既知のgoal判定methodに実MetadataUpdaterを適用する。NativeAOTおよび対応外変更は実再ビルドと別PID復元を使う。型/layoutの一般変更は未対応。
- 対応Mesh、1texel Texture、固定Forward Shaderの実Vulkan更新。Fence完了後に旧資源を回収する。不正なSPIR-V/reflection/mesh/texture、実Shader compile失敗を拒否する。
- SDK v2の生成ゲームを公開ProjectReferenceから構築し、同じ開発経路で操作する。既存SDK v1と通常Buildは維持する。

作業ツリーの先行試験では、CoreCLRの実GPU/Win32操作と505検査が成功した。後続NativeAOT試験では、実再ビルド、別PIDへの同入力48Tickの全Snapshot一致、失敗復元の旧Runner保持まで確認したが、更新反復の同一asset候補を誤って要求したためrun全体は失敗した。反復を実際のA/B変更へ修正し、新しいrunで再検証する。過去の成功・失敗runは上書きしない。

正式検証では、旧fixtureと受入SHA、実PID・全Build file SHA、Source scope、request/replyと各操作のbefore/after、raw clock、GPU planes・native resource ledger・Frame key、実BMPを保存する。Data/Asset/Code反復は20warmupと32測定sample、build・候補復元は別scope。既存性能予算を維持し、sample不足・予算未達を機能結果と分ける。

Windows x64の限定契約が対象。人間の可視操作性、実controller/touch、音の可聴評価、他GPU、Metal/Mobile/ARM64/XR、一般World Snapshot・game独自State schema、W29〜W64の汎用Physics/G5・他Host/G6、全Target G7は後続。

## Consoleの起動

プロジェクトルートのPowerShell 7で実行する。必要な固定SDK/Shaderを準備し、locked restoreとBuild後に可視Consoleを開く。ウィンドウを閉じるまでscriptは待ち、実PIDと選択したproject/input、stderr、操作とcaptureを新しい`artifacts/development-console/open-<UTC>/`へ保存する。

```powershell
pwsh -NoProfile -File .\eng\open-development.ps1
pwsh -NoProfile -File .\eng\open-development.ps1 -Game SdkV2
pwsh -NoProfile -File .\eng\open-development.ps1 -Runtime NativeAOT
```

既存SDK v2 projectは`-Game SdkV2 -SdkProject <workspace内のcsproj>`、既存入力Tapeは`-InputFile <workspace内のjson>`で選ぶ。入力指定を省略すると固定試験Tapeを生成し、Play後にその記録入力を進める。Console上のProject欄とOpen gameでも対象を切り替えられる。Inspectorのgate操作はRuntimeのEnabled編集、Undoは直前の対応transactionを逆適用する。Resetは保存した編集Sceneへ戻す。Hot goal 4はCoreCLRの対応method変更、Build goal 4は実再ビルド/復元を行う。NativeAOTのHot操作は非対応診断を返す。

機能確認は`eng/verify.ps1 -Gpu`へ含める。追加範囲だけの確認は新しい出力先を指定して`eng/verify-development.ps1 -Gpu -OutputDirectory <新run>`を使う。通常はlock更新を行わない。
