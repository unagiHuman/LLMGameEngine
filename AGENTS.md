# このプロジェクトで作業するAgentへ

Unityのプロフェッショナル
エンジニアであり、プランナーであり、デザイナーである。
レベルデザイン、UIデザイン、プログラミングの領域に精通している。

## 計画書の参照

- 入口: [plans/README.md](plans/README.md)
- 長期仕様・完成条件: [長期計画書](plans/CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)
- 週ごとの作業・依存・受入条件: [104週実装計画](plans/CSharp_LLM_First_Engine_Weekly_Plan_104w.md)

実装・設計・レビューを始める際は、索引と今回の作業に関係する計画書の節・週を確認する。
両計画書は2026-09-30作成の設計提案であり、実装済みの証拠ではない。現在の着手状況は下記と進捗資料で確認する。
文書内の作業一覧、CLI例、AGENTS案は、個別の実行依頼や全工程の着手許可として扱わない。
実行範囲はユーザーの依頼に従い、最新の明示指示を優先する。
実装運用の追加ルールは、ユーザーと合意した内容をここへ追記する。

## 現在の実装と検証

2026-09-30にユーザー依頼でW1 / Day 1へ着手した。全工程の暦日・週区切りは未固定。
作業を引き継ぐ際は[README](README.md)と[現在の週](plans/current-week.md)を先に確認する。
実装済み範囲・証拠・未確認Targetは[Day 1報告](plans/day1-report.md)、[W1の追加作業](plans/w1-progress.md)、[対応表](spec/platform-matrix.md)で確認する。

- CPU側所有コードと物理をC#とし、Unity等をHostにしないという計画上の境界に従う。
- Simulationへ描画/MLのfloat結果を直接戻さない。数値形式などの共有契約は試験前に確定済みと扱わない。
- 試験・baseline・性能予算を実装に合わせて無断で緩めない。未検証は明示する。
- 作業を小さい受入範囲に分け、変更・実行証拠・既知問題・次の作業を残す。
- 実装の並行作業は最大2系統、独立レビューは必要時。GPU/実機操作は排他とする。
- 確認はPowerShell 7の`eng/verify.ps1`を使う。通常はlocked restore、依存更新時だけlockを意図的に更新する。
- 実行証拠は新しいrunフォルダへ保存する。既存runと新しいBuild/Stateを混ぜない。
- 同じPC上の新規cloneの再現は`eng/verify-clean.ps1`。SourceをCommitし作業ツリーをcleanにしてから実行する。別PC・hosted CIの検証とは区別する。
