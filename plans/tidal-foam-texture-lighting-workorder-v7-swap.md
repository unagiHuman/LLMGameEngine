# 作業指示書 v7：保存点を tex6 へ差し替える（追加 commit）

2026-10-25 作成（Claude）。ユーザー判断：遠景 232 の最長途切れ +5px（40→45px）は目視でほぼ区別できず、近景の白い面の改善（64%→37%）を優先し、保存点を tex6 にする。

## やること

1. branch `codex/tidal-foam-texture`（HEAD `965f201`）上で作業する。
2. `candidate-tex6` 系の最終候補（v6 工程で近遠 375 frame を撮影した最終版）の `ShoreFoamIntegrationMaterial.cs` と `ShoreFoamIntegrationAuthoring.cs` を、`assets/showcase/tidal-cove/` へ反映する。他の file は tex4-v3 と tex6 で同一のはずなので、全入力を比較して確かめ、違いがあれば一覧にする。
3. Live Compile の成功だけを確認する（v6 工程で、同じ Source の近遠 375 frame は確認済み。GPU の再撮影は不要）。可能なら、assets から読み込む短い起動（数十 frame）を 1 回だけ行ってよい。
4. `plans/tidal-foam-texture-lighting-progress.md` に「v7：保存点を tex6 へ差し替え」の短い節を追記する。理由（上記のユーザー判断）と、遠景の前縁の悪化（+5px）を残務として明記する。AGENTS.md の該当要約の保存点の記述を tex6 に更新する。
5. 追加 commit を 1 つ作る。message は「洗い波の泡の保存点を tex6（年齢による白い面の抑制）へ差し替え」。本文に理由と残務を書き、最後に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` の行を入れる。commit するのは、上記 2 Source、progress、AGENTS.md、この作業指示書だけ。
6. push はしない。

## 成果物

最終報告（last-message）：反映した file、Compile の結果、commit hash、`git show --stat`。
