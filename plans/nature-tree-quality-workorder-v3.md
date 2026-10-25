# 作業指示書 v3：樹木の層の不規則さ・葉房の面・樹皮と草の proxy（Codex実行用）

作成：2026-10-25（Claude）。実行者：Codex（reasoning effort high）。[樹木品質 v2](nature-tree-quality-progress.md)（`engine` c8a3859 に統合済み）に続く画質工程。最初の[草の作業指示書](nature-grass-quality-workorder.md)の「やらないこと」、AGENTS.md の規則（品質ルール・検証方針・**作業結果は進捗文書と `plans/history/` に書き、AGENTS.md は現在地の 1 行だけ更新**）、[ブランチ運用](../spec/git-branch-workflow-v1.md)を適用する。

## 0. 作業場所（最初に行う）

- `engine` worktree（`artifacts/worktrees/engine`）は別セッションが評価基盤の作業に使っているので、**触らない**。
- `engine` の先端 `c8a3859` から短命ブランチ `codex/nature-quality` を作り、新しい worktree `artifacts/worktrees/nature` に checkout する（`git worktree add -b codex/nature-quality artifacts/worktrees/nature c8a3859`、root checkout から実行してよい）。以後の作業はすべてこの worktree で行う。
- この指示書ファイルは engine worktree に未追跡で置かれている。nature worktree へコピーして、作業の成果と一緒にコミットする。
- 作業の最後に、`codex/nature-quality` へ工程の成果を **1〜2 コミット**でまとめる（日本語メッセージ、末尾 `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`、hook は飛ばさない）。push・`engine` への merge はしない（ユーザー確認後）。解析用 GIF・計測ログはコミットしない。

## 1. 現状（v2 の進捗資料と比較画像より）

樹冠の密度・色・遠景の量感は改善した。残る主な違和感：

1. **枝の層が規則的**：9 段がほぼ等間隔・同じ形で、木全体が段々の積み重ねに見える。実写のトウヒは段の間隔・張り出し・下がり方が不規則で、層の境目がはっきりしない。
2. **葉房の面**：近景で card の平らな面と尖った端が見える。下側に暗い塊ができ、房の中に小さな穴がある。
3. **樹皮**：先細りの 10 角柱に縦の色差だけで単純。
4. **草の proxy**：中景の proxy 株の三角形状と、根元の形の反復（草の性能工程 v6 で残務）。

## 2. 作業（推奨順）

**A. 層の不規則さ**（最優先）
- 段の高さ間隔・張り出し半径・下がり角・枝の本数を、木ごと・段ごとに seed で大きめに揺らす。上下の段を部分的に重ねて境目をぼかす。段のシルエットが木の輪郭として連続して見えること。
- 決定論・CPU 参照・bounds 検査を維持。形状契約を変える場合は新 version として追加し、旧 v1／v2 の Sample・SDK payload は同 byte で保持する。

**B. 葉房の面と下側**
- 房の card を少し湾曲させるか、向きを散らして、近景で平らな面に見えないようにする。端は Texture の coverage で不規則にする。
- 下側の暗さを和らげ、内側の陰影は残しつつ真っ黒な塊にしない。房内の小穴は coverage の調整で減らす。

**C. 樹皮**
- 幹に縦方向の凹凸（法線の変化か、断面のゆらぎ）と、根元の張り出しを加える。色は灰褐色系で、樹冠の下で暗くなる。

**D. 草の proxy（余力があれば）**
- 中景 proxy 株の三角形状を和らげ、株の変種を増やす。性能工程 v6 の影の距離制限・compaction は後退させない。

**費用**：樹木 v2 を基準に、同一 Chrome プロセスの A/B（Tick0・10 秒待機・warmup4／12 sample）で近景・遠景とも **+10% 以内**を目安。超える場合は理由と内訳を記録する。Native も近遠を測る。

## 3. 確認

- 対象 Build。配置・bounds を変えた場合は CPU 参照の一致。
- 樹木 v2 と同じカメラ（near／middle／far／移動／木から 7m の正面・真横）で、**樹木 v2・今回**を並べた比較 PNG を保存して目視確認する。実写（v1 で取得した `reference-yale-spruce.jpg`）とも見比べ、良くなった点と残る違和感を分けて記録する。
- 配布 SDK・3 Runtime・実 Chrome の確認は、Engine か Sample を変えた場合に既存の検証スクリプトで一度だけ行う。成功済みの確認を繰り返さない。
- 写実品質を受理したと書かない。

## 4. 成果物

- [進捗資料](nature-tree-quality-progress.md)へ「v3 修正工程」の節を追記、必要なら契約資料を更新。
- `plans/history/nature.md` の先頭へ今回の段落を追記し、AGENTS.md の「現在地」の自然の行を更新する。
- 証拠 `artifacts/instant-game-nature-tree-quality-v3-<日付>/`（nature worktree 内）。試遊入口 `eng/play-nature-tree-quality.ps1` を最新へ更新。
- 完了報告は最初の草の作業指示書 §7 の形式（日本語）。GPU 時間は同一プロセス A/B の表で示す。コミット hash も報告する。
