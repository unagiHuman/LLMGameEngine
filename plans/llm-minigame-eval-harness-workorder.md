# 作業指示：LLMで3Dミニゲームをすぐ作れることの評価基盤（2026-10-25）

## 目標（ユーザー決定 2026-10-25）

- **最終目標**：自然環境で鹿肉をバーベキューするゲーム（N0〜N7 自然環境ロードマップ、鹿肉切断サンプルの延長）。
- **当面の目標**：「3DゲームをLLMですぐ作れる」ことを示すため、ミニゲーム集を課題にした評価を作り、測り始める。エンジンの優先順位は、この評価で見つかった詰まりから決める。

前提：`engine` ブランチ（`artifacts/worktrees/engine`）で SDK Build が成功していること（[後続整理](engine-followup-cleanup-workorder.md) A）。失敗している場合は本工程を始めず、その旨だけ報告する。作業は `engine` 上で行い、root checkout と既存ブランチは変更しない。

## 2026-10-25 の再開指示（原指示より優先）

Phase 1/2の停止記録だけをengineへcommitし、その現在tipから `codex/llm-minigame-eval` / `artifacts/worktrees/minigame-eval` を作る。指定されたハーネス草稿だけをSHA256照合後に移し、専用worktreeでWorkspace配置を修正・負例5本・checker Compile・計測確認・評価計画・AGENTS目標2行を完了する。LLM評価は行わない。専用branchをcommitしてoriginへ通常pushし、その時点でengine worktreeがcleanの場合だけ `--no-ff` mergeとorigin/engineへの通常pushを行う。dirtyなら報告だけ。root checkout、main、他の草稿・artifact・branchは変更／削除しない。

## 範囲

### 1. 目標の記録

- AGENTS.md の「現在地」に最終目標・当面の目標を各1行で追記し、本計画書へリンクする。
- `plans/llm-3d-minigame-evaluation-plan.md` を作成：目的、課題一覧、計測項目、手順、判定、評価対象を変えないための規則、今後の拡張（自然環境・鹿肉BBQへの段階）。

### 2. 課題（初回5本）

各課題は `eval/minigames/<id>/task.md`（LLMへ渡す自然文の仕様。日本語。エンジン内部への言及なし、公開SDKだけで作る前提）と、凍結した判定器を持つ。

| id | 内容 | 主に試すエンジン機能 |
|---|---|---|
| `m1-collect` | 3D空間で球を操作し、10個のコインを集めたらクリア。残り時間表示。 | Primitive、入力、Camera、Trigger、Score/Timer、UI文字 |
| `m2-bowling` | ボールを転がしてピン10本を倒し、倒した本数を表示。2投で終了。 | 剛体物理、接触、Reset、保存 |
| `m3-platformer` | 3人称カメラで移動床を渡りゴールへ。落下でリトライ。 | Character controller、Camera rig、移動床、Scene Flow |
| `m4-wave-defense` | 迫る敵を弾で撃ち、3 Wave 耐えたらクリア。 | Spawn/Wave、Combat、Navigation/NPC |
| `m5-bbq` | 網の上の肉を返して焼き加減を合わせる。焦げたら失敗、ちょうど良い3枚でクリア。 | Tween/Curve、Timer、選択/クリック、Material色変化（最終目標の縦切り） |

判定器（課題ごと、`eval/minigames/<id>/check/`）：
- Build が成功する（警告は件数を記録）。
- 窓なし／headless か短時間の実行で N tick 進み、例外なし。
- 決められた入力列（判定器側が所有する replay）で勝利状態に到達する。ゲーム側には公開した「状態問い合わせ」の最小契約（例：`IMiniGameStatus { bool Won; bool Lost; int Score; }` 相当）を課題仕様で要求し、それを読む。
- 代表1枚の画面 Capture が真っ黒・単色でない（GPUがある場合のみ。無い場合は未確認と記録）。
- 判定器は課題作成時に凍結し、hash を `eval/minigames/manifest.json` に記録する。評価中の agent は判定器・manifest を変更できない（変更されたら失格として記録）。

### 3. 実行用の仕組み

- `eng/eval-minigame.ps1 -Task <id> -Workspace <new dir>`：Source なしの配布 SDK から空のゲームを生成し、`task.md` だけを渡せる状態の作業フォルダを作る。終了後に判定器を実行し `result.json` を出す。
- `result.json` の項目：task id、開始・終了時刻、所要時間、判定の各項目の成否、Build 失敗回数、判定器実行回数（agent が途中で自分で回した回数を含む）、変更ファイル数・行数、人の介入の有無、使用 token（取得できなければ null と理由）。
- `eng/eval-summary.ps1`：複数 run の `result.json` を表にまとめる。
- この工程では仕組みと課題・判定器を作るところまで。**評価そのもの（LLM agent に課題を解かせる run）は実行しない**。代わりに、判定器の妥当性確認として、各課題について「何もしないゲーム」が不合格になることだけを確認する。参照解答は作らない（作る場合は評価対象から隔離した別フォルダで、agent に見せない）。

## 非目標

- 評価 run の実施、エンジン機能の追加、画質・性能の評価。

## 成果物

- 上記ファイル一式と `artifacts/llm-minigame-eval/report.md`（作成物、判定器 hash、空ゲームが不合格になった確認結果、未確認事項）。
- commit message の末尾は `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。成功したら `git push origin engine`（force なし）。
