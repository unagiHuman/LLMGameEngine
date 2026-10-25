# 作業指示書：未コミット成果のコミット（Codex実行用）

作成：2026-10-25（Claude）。実行者：Codex。ユーザーの指示「コミットを先に進める」による。**push はしない**（ユーザーの指示がないため）。

## 現状

- branch：`codex/learning-walk-experiment`（main ではない。branch は切り替えない）。HEAD `6a2284f`（2026-10-11）。
- 作業ツリー：変更 208・未追跡約 1,090 項目（ディレクトリ単位）。2026-10-11〜10-25 の成果がすべて未コミット。
- `artifacts/`、`.cache/`、`.tools/`、`bin/`、`obj/` は `.gitignore` 済み。

## やること

1. `git status` と `git diff --stat` で全体を確認する。各変更がどの工程に属するかは、`AGENTS.md` 冒頭の記録・`plans/*-progress.md`・`spec/` の日付と対応関係から判断する。
2. 次の工程単位で、**古い順に複数のコミット**に分ける（目安）。
   1. 海の泡・水際の制作とエンジン統合（2026-10-11〜10-15）
   2. Field・Shader API・診断の本体化（2026-10-16）
   3. instant-game の G1〜G7（Scene Graph／glTF／Input／UI／Text／Audio／Gameplay／Camera／2D／Animation／G6／Host／Web／Cook・Reload／Light・LOD／透明・影・LOD crossfade など、2026-10-18〜10-23）
   4. SSGI（2026-10-23〜10-24）
   5. 自然環境 N0〜N2（地形・植生・GPU 草）と草の品質 v1〜v4・性能工程（2026-10-24〜10-25）。今夜の作業指示書 `plans/nature-grass-*workorder*.md`、`plans/commit-workorder-20261025.md` もここに含める。
   - 1 つのファイルが複数の工程にまたがって変更されていて、hunk 単位で安全に分けられない場合は、**後の工程のコミットにまとめて入れ**、そのことをコミットメッセージに書く。無理な分割で途中のコミットを壊さないこと（各コミットで Build が通ることまでは要求しないが、明らかに参照が欠ける分け方は避ける）。
   - 工程の判別がつかないものは最後のコミットへ入れる。
3. コミットに**含めない**もの：
   - ルート直下の `producer-*.ndjson`（計測ログ）。削除もしない。未追跡のまま残す。
   - 秘密情報（API key、token、password、`.env` 類）。見つけたらコミットせず報告する。
   - 1 ファイル 5MB を超えるもの。見つけたらコミットせず一覧で報告する（`assets/` の正規の素材でも、まず報告）。
   - 生成物・一時ファイル・ローカル環境固有のファイル（ignore 漏れ）。判断に迷うものは含めずに報告する。
4. コミットメッセージは既存の履歴と同じく日本語。1 行目に工程の要約、本文に主な内容と、対応する進捗資料のパス。末尾に次の行を入れる：
   ```
   Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>
   ```
5. hook は飛ばさない（`--no-verify` 禁止）。hook が失敗したら原因を直すか報告する。
6. 既存の変更の内容は変更しない（コミットのための分割・stage だけを行う）。revert・reset --hard・stash drop・branch 切替・push は禁止。

## 完了報告（日本語）

- 作ったコミットの一覧（hash・1 行目・ファイル数）。
- 含めなかったファイルとその理由（ndjson、大きいファイル、迷ったもの）。
- コミット後の `git status` の要約（残った未追跡・変更）。
