# 作業指示書：樹木の形状・葉の質感と草の反復（Codex実行用）

作成：2026-10-25（Claude）。実行者：Codex（reasoning effort high）。[草の性能工程](nature-grass-performance-progress.md)（Population v6）に続く画質工程。最初の[草の作業指示書](nature-grass-quality-workorder.md)の「やらないこと」（予算・baseline・許容値を緩めない、他 worktree に触らない、失敗原本を保持、成功済み確認を繰り返さない）と、AGENTS.md の品質・検証方針を適用する。**commit・push・branch 切替・既存変更の revert はしない。**

## 1. 現状（Claude が `artifacts/instant-game-nature-grass-performance-20261025/comparison3-*.png` などを閲覧）

草は近景・中景・遠景とも面として見えるようになった。一方、画面の中で最も目立つ不自然さは**樹木**になった。

1. **紙の切り抜きのような樹木**：`VegetationMeshBuilder.Cards` の縦の板 5 枚を交差させ、`SurfaceRecipe.Foliage` の `foliageCoverage` 式で波形の輪郭を切っている。正面ではギザギザの平板、横からは板の交差が見える。枝の層・奥行き・葉の塊の明暗がない。
2. **葉の縞**：同じ式の `abs(sin(uv.x*91+uv.y*47))>0.12` による周期的な抜き穴が、近景で白い短い破線として見える。
3. **幹**：0.026m 角程度の細い直方体で、木の大きさに対して細すぎ、色も単調。
4. 草：中景の proxy 株の三角形状と、根元の形の反復が残る（優先度は樹木より下）。

## 2. 目的

既存の seed 配置・LOD・根元固定の風・cutout 影・GPU 草の経路を保ったまま、**針葉樹が立体的な木に見える**ようにする。近景・中景・遠景・短い移動で、樹木と草が同じ世界の物に見えること。

## 3. 作業（推奨順）

**A. 樹木の形状**
- 板の交差ではなく、段になった枝の層（下ほど広く、上ほど狭い円錐状の層）を作る。各層は複数の傾いた card または小さな面の集まりで、上下・回転を seed でずらし、どの方向から見ても平板に見えないようにする。
- 幹は木の高さに見合う太さ・根元の広がり・先細りにし、樹皮の色に縦方向の変化を入れる。
- 決定論（seed）と既存の CPU 参照・bounds 検査を維持する。新しい Mesh 形状が契約に影響する場合は、新しい version として追加し、旧 Sample・旧 SDK payload を同 byte で保持する。

**B. 葉の質感**
- 周期的な抜き穴をやめ、針葉の房が集まったような不規則な coverage（world／UV の hash ベースの noise）にする。距離に応じて coverage を保ち、遠景で木が痩せたり点滅したりしないようにする（coverage mip の考え方）。
- 葉の塊ごとの明暗（内側ほど暗い、外側・上側が明るい）、先端の新芽の明るい色、木ごとの色差を入れる。
- cutout の影は、色と同じ coverage で落ちること（既存の明示 masked caster の仕組み）。

**C. LOD と費用**
- 近景の詳細と遠景の簡略形の切り替え・fade は既存の入れ子 LOD／連続 coverage の仕組みを使う。切り替えで木の量感が急に変わらないこと。
- 性能工程で固めた **同一 Chrome プロセスの A/B 計測**（`eng/measure-nature-grass-performance.ps1`）で、性能工程の最終版と比べる。Chrome 近景・遠景の GPU stage 中央値の増加は **+15% 以内**を目安とし、超える場合は層数・頂点数を調整して判断を記録する。Native も近遠を測る。

**D. 草の反復（余力があれば）**
- 中景 proxy 株の三角形状を和らげ、株の形の変種を増やす。性能工程の結果（影の距離制限・compaction）を後退させない。

## 4. 確認

- 対象 Build。配置・bounds を変えた場合は CPU 参照の一致。
- Windows CoreCLR で、性能工程と同じカメラの near／middle／far／移動の画像を撮り、性能工程の最終版と並べた比較 PNG を保存して目視確認する。木に近づいたカメラ（幹から 5〜8m）と、木を真横から見るカメラも 1 枚ずつ追加する。
- 配布 SDK・3 Runtime・実 Chrome の確認は、Engine か Sample を変えた場合に既存の検証スクリプトで一度だけ行う。
- 写実品質を受理したと書かない。良くなった点と残る違和感を分けて記録する。

## 5. 成果物

- 新しい進捗資料 `plans/nature-tree-quality-progress.md`、必要なら契約資料 `spec/nature-tree-quality-v1.md`。
- 証拠 `artifacts/instant-game-nature-tree-quality-<日付>/`。
- AGENTS.md 冒頭へ今回の段落を追加。ロードマップ N2 行・§6 を更新。試遊入口（新しい `eng/play-nature-tree-quality.ps1` か既存入口の更新）。
- 完了報告は最初の草の作業指示書 §7 の形式（日本語）。GPU 時間は同一プロセス A/B の表で示す。
