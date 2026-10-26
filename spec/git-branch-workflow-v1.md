# Git ブランチ運用 v1

2026-10-25。エンジン変更の統合先は `engine`。ゲーム制作と実験は `engine` の確認済み先端から短命ブランチを切る。ゲーム中に必要となった共通エンジン変更は小さい独立した変更に分け、対応する Build と代表確認を添えて `engine` へ戻す。ゲーム専用 source・assets・証拠を一括でエンジンへ取り込まない。

同時に使う worktree は原則 3 以下とする。既存の多数の登録をこの規則だけで削除しない。作業前に `git worktree list --porcelain` と対象の branch / status を確認し、他の作業中 checkout のブランチを切り替えない。統合は専用 worktree で行う。

統合済みブランチは、先端を識別できる tag と統合先・検証結果を保存してから削除候補にできる。**削除にはユーザーの明示承認が必要**。ahead 0 や patch 一致だけで削除を実行しない。未コミット変更、未追跡資料、ゲーム独自履歴、remote の利用者を確認する。tag・worktree・artifacts の削除も通常作業へ含めない。

push は対象 ref を明示して通常 push する。force push、履歴の無断書き換え、`main` の自動更新は行わない。Build 成功などのユーザー指定ゲートがあれば、それを満たすまで push しない。複数の工程に分けた作業は工程ごとに commit し、報告に実行結果と未実施範囲を残す。

棚卸しの ahead / behind は、記録された `engine` revision とローカルにある refs に対する値。remote の現在値を保証せず、整理前には改めて照合する。[2026-10-25 の棚卸し](../plans/branch-inventory-2026-10-25.md)は読み取りだけで作成し、削除・tag 作成・worktree 変更を伴わない。

2026-10-25追記：`engine` へのマージ・push後は、そのcommitからビルドしたSDKを公開し、ゲームはそれを参照する。[エンジンビルドの公開・参照](engine-sdk-publication-v1.md)。

2026-10-26追記：ユーザー指示で `main` を `engine` の `a82d490` へ fast-forward した（履歴の書換えなし）。以後も `engine` が安定した節目で `main` を fast-forward で追従させる。
