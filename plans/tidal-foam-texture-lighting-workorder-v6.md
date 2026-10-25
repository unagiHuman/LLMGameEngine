# 作業指示書 v6：tex4 と tex5 の良い所を統合し、保存点として commit する

2026-10-25 作成（Claude）。実行は Codex（reasoning effort high）。前工程は [v5 作業指示書](tidal-foam-texture-lighting-workorder-v5.md)と[進捗の「v5 工程」](tidal-foam-texture-lighting-progress.md)。ユーザー依頼：「tex4 の白さ・前縁を基に、tex5 の年齢による白い面の抑制だけを取り込んだ版を作って保存点にして。その後、砕波の頭の白波に移る」（今回は保存点まで。砕波は次の作業指示書で行う）。

## 統合の方針

基準は `candidate-tex4-v3`（Source SHA `d80e5554…`）。新候補は `candidate-tex6`。

取り込むもの（tex5 から）：
- **年齢による coverage の抑制だけ**：`age = ageM / max(M, 1e-8)`、chart へ渡す packing を `min(C, .90) × (1 − .48 · smoothstep(.30, 1.80, age))` とする部分と、それに必要な最小限の式。

取り込まないもの（tex5 の他の変更）：
- 外形の閾値の揺らぎ（`Ceff′` の noise）。効果がなかったため。
- 未解像の輪郭の box 積分への切り替え。
- 前縁帯への出生（`B`、`.62B`、帯内の継続供給）。遠景の前縁を悪化させたため。場（Authoring）は tex4-v3 のまま。

tex4 の白さ（芯 RGB ≈230）を保つこと。tex5 で白さが 212 に落ちた原因が年齢の抑制の側にある場合は、密な所の明るさが落ちないよう調整する（年齢で減らすのは coverage だけにし、明るさは減らさない）。

## 実行と比較（短く）

1. 本番の撮影：`near-tex6-motion`（Close）と `far-tex6-motion`（Overview）。どちらも `-Frames 375 -CaptureEvery 1 -AnimationStep .04 -NoFreeCamera`。中間撮影は近景 166＋365 の 1 回まで。
2. 比較画像は `artifacts/tidal-foam-texture-20261025/compare-v6/` に置く。frame 99／166／232／299／365 で **旧 v12｜tex4（v3）｜tex6 の3列**、近景の全景と native 等倍 crop、遠景の全景と水際の crop。
3. 数値（これまでと同じ方法）：芯の色、乾いた砂との輝度比、白い面の割合（近景 365 など）、遠景の前縁の連続性、黒画素、白飛び。
4. 判定：tex4 に対して、(a) 白い面が抑えられたか、(b) 白さと遠景の前縁が tex4 から悪化していないか、を正直に記録する。(b) で明確に悪化した場合は、原因を 1 回だけ直して撮り直してよい。それでも駄目なら、その事実を記録して保存点の作成に進む（その場合、保存点は tex4-v3 にする）。
5. PNG は比較用の frame だけ残す。GIF は作らない。

## 保存点（commit）

`artifacts/` は .gitignore の対象で、候補の Source は git に入っていない。git が管理するデモの Source は `assets/showcase/tidal-cove/` と `assets/showcase/shore-foam-lab/` である。

1. 採用する候補（tex6、または上記 4 の場合は tex4-v3）の全 32 入力を、`assets/showcase/tidal-cove/`（と shore-foam-lab の共有 3 file）の現在の内容と比較する。どの file が違うかを一覧にする。
   - 想定では Material と Authoring だけが違う。ただし git 管理下の版は v12 より古い可能性がある。違う file は、すべて採用候補の内容で置き換える（v12 の shape-flow の変更も含めて反映される）。
   - 候補にない file や、候補と無関係な差分がある場合は、置き換えずに報告する。
2. 置き換え後、`assets/showcase/tidal-cove/` を Source にしたデモ（既存の起動入口。例えば run.ps1 の Scene 表示や `eng/` の showcase 起動のうち、tidal-cove を assets から読むもの）で、Live Compile が通り、近景で泡が表示されることを短く確認する（数十 frame、1 回でよい）。起動入口が見つからない場合は、その旨を記録して Compile の確認だけにする。
3. 新しい branch `codex/tidal-foam-texture` を、現在の HEAD（`codex/learning-walk-experiment`）から作り、次の file だけを commit する。
   - `assets/showcase/tidal-cove/` と `assets/showcase/shore-foam-lab/` で置き換えた file。
   - `plans/tidal-foam-texture-lighting-workorder.md`、`-v2.md`〜`-v6.md`、`plans/tidal-foam-texture-lighting-progress.md`。
   - `AGENTS.md`：泡の工程の要約の追記だけを含めること。他の変更が混ざっていないか、diff で確かめる。
   - 比較画像の代表 3〜4 枚（近景 166／365 の3列、遠景 166 の crop、実写との比較）を `plans/images/tidal-foam-texture/` へ縮小コピー（各 1MB 以下）して commit し、progress から参照する。
   - 上記以外の未追跡 file（例：`plans/engine-branch-consolidation-workorder.md`、`plans/engine-followup-cleanup-workorder.md`、`plans/llm-minigame-eval-harness-workorder.md`）は commit しない。
4. commit message（日本語）の例：「水際の洗い波の泡を密度場＋泡テクスチャ＋泡専用照明へ方式転換（tex6）」。本文に、変更点、比較の要点、未受理の残務（外形の滑らかさ、遠景の前縁の断続、厚い芯・濡れた接触、時間品質）を書く。最後に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` の行を入れる。
5. push はしない。

## 確認（必要最小限）

- Live Compile の成功、近遠 375 frame の failure／cleanupFailure なし、GPU 資源の正常回収。
- commit 後に `git status` と `git show --stat` を記録する。

## 変えないもの・しないこと

- エンジン本体と 26 製品、各上限、History／Pass、Geometry の支持判定、海・砂・空・露出の見た目。
- push、他 branch の変更、無関係 file の commit。

## 成果物

- `plans/tidal-foam-texture-lighting-progress.md` に「v6 工程（統合と保存点）」の節を追記する。
- AGENTS.md の先頭の該当要約を更新する（3〜5 行。保存点の branch・commit と、未受理の残務を明記）。
- 最終報告（last-message）：採用した候補、比較の判定と数値、assets で置き換えた file の一覧、branch 名と commit hash、デモの確認結果。
