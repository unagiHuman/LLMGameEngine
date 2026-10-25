# LLM burden v4 progress

2026-10-26。[作業指示](engine-llm-burden-fixes-v4-workorder.md) 1〜5をengine 005a37bから順に実装。専用branch codex/llm-burden-v4、worktree artifacts/worktrees/llm-burden-v4。各項目を独立commit。

find-api署名衝突修正、正式30秒枠のselfcheck／製品SHA256／case stage時間とmanifest v6、実Windowの汎用時刻付き入力とowner-thread Inspect、短いQUICKSTARTと詳細ページ、Text advice保持／物理診断の重複削減を追加。既存profile・予算・検査・失敗時の旧状態保持を維持する。

主要確認は[専用報告](../artifacts/engine-llm-burden-v4/report.md)と選択した要約JSON・checks.logへ。統合後の公開SDK id・生成／Build／GPU smokeは同報告のpublication.json／final-checks.jsonを参照。異なるmanifest版の評価結果を同一条件として扱わない。課題・replay・期待値・正式30秒枠の変更、新LLM評価、性能／画質の正式受入は行わない。
