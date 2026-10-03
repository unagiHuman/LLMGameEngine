# 計画書の索引

2026-09-30に、ユーザー指定のDownloads内の計画書を内容変更なしでこのプロジェクトへコピーした。
以後、このプロジェクトで計画を参照する際は以下のファイルを入口とする。Downloads側との自動同期は行わない。

|資料|役割|
|---|---|
|[長期仕様・完成ロードマップ](CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)|v1の要求、設計、技術判断、完成条件|
|[104週の実装計画](CSharp_LLM_First_Engine_Weekly_Plan_104w.md)|各週の作業、受入条件、依存関係、ゲート|

## 現在の位置づけ

- 両資料は版1.0の設計提案。2026-09-30にユーザー依頼でW1 / Day 1へ着手。全工程の暦日・週区切りは未固定。
- 人間1名・週20時間、LLM実装担当最大2系統、104開発週＋26週予備は計画上の仮定。
- v1はUnity等をHostにしない独立したC#エンジンを対象としている。
- 計画書に記載された作業を、この資料の保存だけを根拠に開始しない。
- 現在の実装・証拠・残作業は[現在の週](current-week.md)、[Day 1報告](day1-report.md)、[W1の追加作業](w1-progress.md)を参照。計画書の原本と進捗は分けて記録する。
- 2026-10-01から[W2の数値試作](w2-progress.md)へ着手。ユーザー指示でWindowsを先行し、実機棚卸し・ARM64比較は後回しとする。
- 2026-10-01にユーザー許可で[W3の描画・Reload成立性](w3-progress.md)へ進む。Windowsの実GPU画像、Shader再現/交換、CoreCLRメソッド更新を試験する。
- 2026-10-01にユーザーがW4以降の継続を許可。[Windowsのエンジン核](windows-foundation-progress.md)と[試験前受入](../spec/windows-foundation-acceptance.md)に実装/証拠/未検証を記録する。
- 同日の「W11進めて」に従い、[最初の3Dコース](w11-progress.md)を実装。Windows両Runtimeの新規clone/実GPU、GitHub CPU CI、独立監査で[W11受入](../spec/w11-course-acceptance.md)を確認した。W12は未着手、他Targetは未検証。
- 追加の「W20まで進めれるところまで」に従い、[W12〜W20の検索・診断Alpha](w12-w20-progress.md)へ着手。[新しい事前受入](../spec/w12-w20-windows-acceptance.md)を固定し、実行可能なWindows範囲と未測定/他Targetを分ける。
- 計画書から参照される機械処理用Backlog JSONと過去設計書は、今回提供されていない。
- 「W21〜W28まで進めてください」に従い、[Reload Alpha](w21-w28-progress.md)を実装。[事前受入](../spec/w21-w28-windows-acceptance.md)を固定し、Source `4f2dfd4`のfresh clone両Runtime/実GPU・同Sourceのhosted CPU CI・独立監査・証拠ZIP保存でWindows限定先行受入を確認。一般World Snapshot・可視操作・他Targetは未認証。W29は未着手。

## 作業時の参照順

2026-10-03の「1-3の順に実装」は[描画パイプライン・Neural進捗](render-pipeline-progress.md)と[限定仕様](../spec/render-pipeline-v1.md)を参照。Windowsのopt-in API/CLIとしてHDR/基本効果/実学習済みFSRCNNを追加。既存Consoleへの新pipeline接続、他Target、P7全受入とは区別する。

2026-10-03の追加依頼「1と2」で、旧Diagnostics返信の直接UTF-8出力とConsole要求JSONバッファ再利用を追加した。[同値・寿命・確保量・主要経路](log-output-progress.md)を参照。確認は`eng/verify-request-buffers.ps1`（実GPU/SDKは`-Gpu -SdkV2`）と`eng/verify-log-output.ps1`。部品の一時確保削減と、W20 log負荷/安定60表示/正式保存点の達成を区別する。

2026-10-03のログ改善依頼により、Previewのまとめ書き、typed Telemetry、旧Runnerの差分履歴とKill復旧を実装・主要経路確認した。[ログ出力の進捗](log-output-progress.md)、[Preview仕様](../spec/development-preview.md)、[Diagnostics仕様](../spec/log-output.md)を参照。全行/全Stateを保持し、CoreCLRのlog負荷5%と安定60表示は未達として残す。

2026-10-03のConsoleメタデータ/画像バッファ改善で、sourcegen UTF-8 writer・内部Color/受信領域を再利用し、公開画像の独立性を保持した。55秒のConsole累積allocationは約85%減、Runner約59〜60%減、平均61.9〜62.7 WM_PAINT/秒。全5秒窓60以上はSample CoreCLRのみ。[主要経路・例外ログ修正・条件](p6-development-progress.md)を参照。確認はeng/verify-preview-buffers.ps1。

2026-10-02の追加依頼「CLIコマンド経由で新規プロジェクト作成、既存プロジェクトオープン」に従い、[プロジェクトCLI](../spec/project-cli.md)を追加する。SDK v2と開発Consoleの既存経路を使用する。原計画の次週への着手とは分ける。

同日の「毎Tickの描画・画像転送・検証待ちを改善」により、[固定Tick再生](../spec/development-realtime.md)を追加。最大16 Tickごとに最終状態を描画・転送し、単一Runner所有を維持する。[主要経路とTPS/プレビュー測定](p6-development-progress.md)を記録。60FPS表示は未達として残す。

2026-10-03の「次よろしく」により、[通常再生の軽量プレビュー](../spec/development-preview.md)を追加。通常返信をGameState/Colorに減らし、完全Snapshot/診断情報は操作時に取得する。両RuntimeとSDK v2 CoreCLRの主要経路を確認し、約30〜31 WM_PAINT/秒まで改善した。[結果と未達・後続候補](p6-development-progress.md)を参照。60FPS・長時間・他Targetは未認証。

同日の「次に改善候補を試して」で、通常PreviewをColor専用GPU readbackへ接続した。同じコードのfull対照との比較と、Sample両Runtime/SDK v2 CoreCLRの主要経路を確認。約55〜63 WM_PAINT/秒を観測し、Colorを既定にした。[実測・未達・制約](p6-development-progress.md)を参照。完全診断とGPU確保量は維持し、長時間/Present/他Targetは未認証。

同日の「4つとも対応して」により、block受信・画像binary転送・static描画準備のcache・継続計測を追加した。約1分後の完全返信が4MiBを超える不具合も、全履歴と予算を保持して修正した。修正版の両Runtime/SDK v2 CoreCLRで完全Capture/別process復元とGC・メモリ推移を確認。[結果と次の改善](p6-development-progress.md)を参照。継続観測の表示は約58〜59回/秒で60未達、Present・無期限・他Targetは未認証。

同日の入力記録/Snapshot改善依頼で、private Tape hashの再利用、preview候補の軽量fork、全履歴差分とstrict境界での完全Save遅延構築を追加した。両RuntimeとSDK生成ゲームの主要経路を確認し、55秒Runner allocationは約75〜76%減。60回/秒表示とConsole/Colorの確保は未達・残課題。[結果と条件](p6-development-progress.md)を参照。日常確認は`eng/verify-preview-state.ps1`。
P6 W75〜W76には、ユーザー追加依頼による[新ゲームの開発操作・Reload統合の受入条件](../spec/p6-development-integration-acceptance.md)も適用する。Source `03c3186` でWindows両Runtime・実GPU・同Source CPU CIの主要経路を確認した。[追加統合の進捗と起動](p6-development-progress.md)を参照。追加の全保存監査・複製・ZIPは2026-10-02のユーザー指示で後回しにした。主要経路確認済みと、保存点の正式受入済みを区別する。

2026-10-01の追加依頼で[P6 W65〜W76](p6-progress.md)へ着手。[事前受入](../spec/p6-windows-acceptance.md)・[詳細補遺](../spec/p6-contract-details-v1.md)を凍結した。W29〜64の未達ゲートを残したWindows先行実装であり、全TargetのG7認証とは区別する。

1. 長期計画書の関連仕様とv1完成条件を確認する。
2. 週次計画の対象週・依存・受入条件を確認する。
3. ユーザー依頼の範囲で作業し、実装・試験結果と計画上の予定を区別する。

## 元ファイル

- `C:\Users\tiger\Downloads\CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md`
- `C:\Users\tiger\Downloads\CSharp_LLM_First_Engine_Weekly_Plan_104w.md`
