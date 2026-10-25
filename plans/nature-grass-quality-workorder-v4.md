# 作業指示書 v4：乾いた斜面・裸地の区域の回復（Codex実行用・小規模）

作成：2026-10-25（Claude）。実行者：Codex（reasoning effort high）。[v3 作業指示書](nature-grass-quality-workorder-v3.md)の結果（[進捗](nature-grass-quality-progress.md)の v3 節、Population v4）に続く小さな修正。最初の[作業指示書](nature-grass-quality-workorder.md)の「やらないこと」、AGENTS.md の品質・検証方針を適用する。**範囲を広げず、下記だけを直す。**

## 1. レビュー結果（Claude が `artifacts/instant-game-nature-grass-quality-v3-20261025/comparison-cost-{near,middle,far}.png` を閲覧）

v3 は近景の被覆が v1 以上、中景・遠景も連続した草地になり、3 世代で最良。一方で次の後退がある。

1. **乾いた茶色の斜面が消えた**：v1／v2 の far・middle では右奥の丘（`SurfaceRecipe.Fragment` の `groundWeights` で x が大きい側の乾いた色、`w.w=smoothstep(32,78,p.x)`）が茶色だったが、v3 では草の下地色で緑に塗られている。地形の区域ごとの変化（草地／乾いた斜面／道／岩肌）が失われ、単調になった。
2. 全体の彩度が下がり、灰色がかった緑になった（far／middle で顕著）。

## 2. 作業

- 草の下地色と草の配置を、地表の区域に従わせる。乾いた斜面・急斜面・高所など、元の地表色が草地でない区域では、下地色を草色にしない。草の出現率と丈も下げ、乾いた区域には乾き色の低い草がまばらに残る程度にする。区域の判定は GPU 配置と地表 Surface 式で同じ基準（world 座標・傾斜）を使い、CPU 参照とも一致させる。
- 草地側の彩度・明るさを v1／v2 程度に戻す（灰色がかりを解消）。近景の被覆と中景・遠景の面は v3 の水準を維持する。
- 新しい契約 version が必要なら追加し、旧 version（v1〜v4）の互換を維持する。不要なら作者側（Sample の C#）だけの変更でよい。

## 3. 確認（最小限）

- 対象 Build、CPU の root 一致（変更した場合）。
- Windows CoreCLR で v3 と同じカメラの near／middle／far／移動の画像を撮り、v1／v2／v3／v4 を並べた比較 PNG を保存して目視で確認する。茶色の斜面が戻り、草地の被覆と面が v3 から後退していないこと。
- 配布 SDK・3 Runtime・実 Chrome の確認は、Sample か Engine を変えた場合に既存の検証スクリプトで一度だけ行う。成功済みの確認を繰り返さない。GPU 時間は代表の近遠だけ測り、v3 と並べる。

## 4. 成果物

- [進捗資料](nature-grass-quality-progress.md)へ「v4 修正工程」の節を追記。必要なら[契約資料](../spec/nature-grass-quality-v1.md)を更新。
- 証拠 `artifacts/instant-game-nature-grass-quality-v4-<日付>/`。AGENTS.md 冒頭の段落と試遊入口を最新へ更新。
- 完了報告は最初の作業指示書 §7 の形式（日本語）。
