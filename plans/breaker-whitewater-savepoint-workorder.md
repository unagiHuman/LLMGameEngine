# 作業指示書：砕波 v3 を保存点として commit し、roller を一旦止める

2026-10-25 作成（Claude）。実行は Codex（reasoning effort medium）。ユーザー判断：「roller はここで一旦止める。砕波 v3（水面の白波）を assets へ反映して保存点の commit を追加し、roller の記録と残務も含める。」

## 現状

- branch `codex/tidal-foam-texture`（HEAD `975f4d7`、洗い波 tex6 の保存点）。
- 作業ツリー：`assets/showcase/tidal-cove/Pipeline.cs` が変更済み（砕波 v3 の水面の白波が反映されているはず）。`AGENTS.md` が変更済み（+41／−17 行。要確認）。
- 未追跡：砕波と roller の作業指示書・進捗・設計（`plans/breaker-*`）、および無関係の 3 file（`plans/engine-branch-consolidation-workorder.md`、`plans/engine-followup-cleanup-workorder.md`、`plans/llm-minigame-eval-harness-workorder.md`）。

## やること

1. **Pipeline.cs の確認**：作業ツリーの `assets/showcase/tidal-cove/Pipeline.cs` が、砕波 v3 の最終候補（`candidate-brk4c-v3` など、v3 本番を撮影した Source）の `Pipeline.cs` と同じ byte であることを確認する。違う場合は、v3 本番の Source の内容にする。roller の候補（`candidate-roller*`）の変更は assets に入れない（Geometry／Authoring／Material は tex6 のまま）。その他の assets の file が tex6 保存点と同じ byte であることも確認する。
2. **Compile と短い確認**：Live Compile の成功を確認し、assets から読む短い起動（数十 frame、Breaker 視点で 1 回）で白波と洗い波の泡が表示され、正常に回収されることを確認する。
3. **AGENTS.md の確認**：diff を見て、今回のセッションの泡・砕波・roller の要約の追記・更新だけであることを確認する。既存の他の工程の記述を消したり書き換えたりしていたら、元に戻す。先頭の要約に、次を 3〜5 行で反映する。
   - 洗い波：tex6 保存点（変更なし）。
   - 砕波：v3 を保存点として採用（水面の白波。lip／前縁に限定、3D Worley、泡専用照明）。残務：暗い丸い孔の反復、Scene での白さ不足、立体感がない。
   - roller：案 C の 4m 一片を v1〜v3 で試作。資源 128／Pass 57 で動作し、洗い波は全 bit 一致を保ったが、白い樋状で未受理のため assets に入れず停止。Shader は 1MiB に対して余裕約 1%。続けるなら、エンジンの資源・Shader の上限の見直しを含めた方式の再設計が必要。
4. **roller の進捗に「停止」の節を追記**：`plans/breaker-roller-progress.md` の末尾に、停止の判断と理由、試作した候補の場所、再開する場合の提案（上の 3 の roller の要点）を短く書く。
5. **commit**：次の file だけを、追加の 1 commit として作る。
   - `assets/showcase/tidal-cove/Pipeline.cs`
   - `AGENTS.md`
   - `plans/breaker-whitewater-texture-workorder.md`、`-v2.md`、`-v3.md`、`plans/breaker-whitewater-texture-progress.md`
   - `plans/breaker-roller-design-workorder.md`、`plans/breaker-roller-design.md`、`plans/breaker-roller-workorder-v1.md`〜`-v3.md`、`plans/breaker-roller-progress.md`
   - この作業指示書
   - 代表の比較画像 3 枚（砕波 v3 の `compare-v3/breaker-90-native-crop.png` と `scene-90-three.png`、roller v3 の `compare-v3/breaker-90-native-crop.png`）を `plans/images/breaker-whitewater/` へ縮小コピー（各 1MB 以下）し、進捗から参照する。
   - 無関係の 3 file は commit しない。
6. commit message（日本語）：「砕波の頭の白波を水面の泡として追加（v3 保存点）、roller 試作を記録して停止」。本文に、変更点、比較の要点、残務を書き、最後に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` の行を入れる。
7. push はしない。

## 成果物

最終報告（last-message）：Pipeline.cs の照合結果、Compile と起動の結果、AGENTS.md で戻した点（あれば）、commit hash と `git show --stat`、`git status`。
