# 作業指示：AIの制作負担を下げる改善 v3（2026-10-26）

ユーザー指示「AIにとっての負担を下げ続ける」。根拠：[第3回評価 r4 の分析](../artifacts/llm-minigame-eval/round3/report.md)の次候補 1〜5、および r4 の transcript で観測された負担（1本あたり 140万〜750万 token、合格後も続く探索、m2 の物理調整の試行錯誤、索引の大量読込み）。目標は、同じ課題を**少ない token・短い時間・少ない往復**で作れるようにすること。

## 進め方（ルール）

- [エンジンビルドの公開・参照](../spec/engine-sdk-publication-v1.md)・[ブランチ運用](../spec/git-branch-workflow-v1.md)に従う。`engine` 先端から `codex/llm-burden-v3`（新 worktree `artifacts/worktrees/llm-burden-v3`）、候補ごとに別 commit。終了後 `engine` へ `--no-ff` でマージ・push し、`engine` の作業フォルダ（`C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\worktrees\engine`）で `eng/publish-engine-sdk.ps1` を実行して再公開する。**SDK 公開先 `C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\engine-sdk\` への書込みと、このブランチの engine へのマージ・push はユーザーが許可している**。engine の作業フォルダに他セッションの未commit tracked 変更がある場合はマージせず報告。
- 評価の公平性：`eval/minigames/**` と評価ハーネスは変更しない。追加する例・説明・preset は汎用とし、5課題や参照解答の内容を持ち込まない（ボウリング・コイン・足場・Wave・肉の例や数値を入れない）。
- 既存の検査・上限・保存契約（角速度 16 rad/s、接触数、境界、Text 1024 等）は緩めない。診断・事前確認・発見性・既定値の改善で負担を下げる。既存 API の互換を保つ。
- 各候補で関係する Build と代表確認。最後に公開 SDK からのゲーム生成・Build・GPU smoke を確認。

## 1. 物理の接触失敗の局所情報と調整の案内

- `JOINT_CCD_CONTACT_COUNT`、`DYNAMICS_BOUNDS` 等に、tick／substep／body／接触数・許容範囲・active profile を、角速度診断と同じ粒度で含める。
- 診断から「調整の観点」（質量比、減衰、摩擦、反発、shape 種別、profile）を示す短い案内へ辿れるようにする。

## 2. 物理の事前シミュレーション（headless preview）

- ゲームを組み上げる前に、World／body 構成を N tick だけ headless で進め、各 body の最大角速度・最大速度・最大接触数・境界までの余裕・最初に失敗した tick と診断を返す公開 API（例：`PhysicsPreview.Run(world, ticks)`）と、それを使う短い汎用例を用意する。Game の Step と同じ数値経路を使い、別の簡易シミュレーションにしない。
- getting-started の物理節から最初に案内する。

## 3. SDK root と検索の収束

- 生成ゲームの README と getting-started に、作業位置に依存しない SDK root の取り出し方（例：生成ゲーム内の `sdk-path.txt` や `$env:ENGINE_SDK` 相当の解決方法）を示す。
- `find-api.ps1` で該当なし（`API_FIND_EMPTY`）のとき、近い実在型・メンバーの完全名を候補として返す。regex の過大なマッチには件数上限と絞り込みの案内を出し、全文出力に戻らなくて済むようにする。

## 4. 小さい Text 枠の制作診断と汎用例

- Measure→Fit→最小 font でも収まらない場合に、必要な canvas 寸法を提示する一連の流れを API と例で示す。Capture（小さい解像度）と Window の両方で読める UI を作る汎用例。暗黙 clip・上限緩和はしない。

## 5. smoke／自己確認の失敗 receipt と再 Build 導線

- `run-game.ps1` の receipt に、停止した段階（Build／起動／frame 到達数／例外の診断コードと tick）をまとめ、出力が空でも停止箇所が分かるようにする。`GAME_RUN_PRODUCT_STALE` に再 Build の具体的なコマンドを含める。評価ハーネス側は変更しない。

## 6. 頻出 API の短い早見表（token 削減）

- getting-started の冒頭に、ゲーム制作で頻繁に使う API（Scene／Camera／Input／UI・Text／Physics／Save・Inspect／Capture・Renderer）を各数行の完全名・最小コード片でまとめた早見表（目安 8KB 以下）を置く。巨大な索引を読まずに大半の実装が始められることを目標とし、索引・`find-api.ps1` は詳細確認に使う位置づけにする。

## 7. 未利用だった事前検査の導線

- `QueryExtentLimits`、shape 作成前検査、`InputActionMap` 容量検査を、早見表と state-checkpoint 例の中で「どこで呼ぶか」が分かる形にする（新 API の重複追加はしない）。

## 成果物

- `artifacts/engine-llm-burden-v3/report.md`：候補ごとの変更・確認・未対応、公開 SDK の id、早見表のサイズ。
- commit message 末尾は `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。force push・main 更新・削除はしない。root checkout の作業ファイルは変更しない（SDK 公開先への書込みのみ許可）。
