# 作業指示書：草の Chrome GPU 負荷の切り分けと削減（Codex実行用）

作成：2026-10-25（Claude）。実行者：Codex（reasoning effort high）。[草の品質工程](nature-grass-quality-progress.md)の v4（Population v5）に続く性能工程。最初の[作業指示書](nature-grass-quality-workorder.md)の「やらないこと」、AGENTS.md の品質・検証方針（性能予算・baseline を緩めない、失敗原本を保持、成功済み確認を繰り返さない）を適用する。

## 1. 現状（Claude が v4 の `artifacts/instant-game-nature-grass-quality-v4-20261025/browser-c/browser/004-browser-selftest.json` から抽出）

Chrome／Intel gen-12lp・880×424、warmup4／12sample の GPU stage 中央値（ms）。

| pass | 近景 | 遠景 | 参考：v2 同一プロセス A/B（v3 進捗より） |
|---|---:|---:|---|
| shadow（sun 2048 map） | **10.68** | **13.96** | 約 5.70 |
| common-gbuffer | 7.01 | 5.70 | 約 2.69 |
| lighting | 4.78 | 5.44 | — |
| grass-compaction | 3.01 | 3.47 | 約 2.10 |
| validate:resource-batch | 1.18 | 1.38 | — |
| sky／tone／placement ほか | 約 1.8 | 約 2.0 | — |
| **合計** | **29.43** | **31.59** | v2 約 15.2 |

Native（RTX 4070・1080p）は近 4.06／遠 3.54ms で問題は小さいが、近景 p95 に 32.8ms の外れ値がある。

仮説（未検証）：
1. **影**：影 map は 2048 で 310m 四方（約 15cm／texel）。遠景帯（2m 間隔・192m 四方）の草まで影の caster リストに入っており、ほとんど見えない影に費用を払っている。影の caster も色と同じ刃数で描いている。
2. **GBuffer**：近景 32 刃の株が密になり、重なり（overdraw）と頂点数が増えた。
3. **compaction**：18432 候補を少数の workgroup で安定 scan しており、並列度が低い。
4. **lighting 4.8ms（880×424）**は解像度の割に重い。Interpolated PCF 影の sampling か、計測条件（GPU clock・計測前の CPU 検証）の影響かは不明。
5. 通常の計測と同一プロセス A/B の値が約 2 倍違い、計測条件が安定していない。

## 2. 目的

v4 の見た目（近景の被覆、中景・遠景の面、乾いた斜面）を保ったまま、Chrome の GPU stage を**同一プロセス A/B で v2 と同程度（近遠とも約 15ms 以下）**まで下げる。Native を悪化させない。

## 3. 作業（推奨順。各段階で計測し、効いたものだけ残す）

**A. 計測方法を先に固める**
- 同じ Chrome プロセスで「保存済み v2 → v4 → 改修版」を順に、同じカメラ・Tick0・880×424 で測る A/B 計測を、再利用できるスクリプトにする（v3 で作った `paired3` の仕組みを整理して再利用してよい）。pass 別の中央値／p95 を出す。
- 通常の検証直後の計測が高い理由（GPU clock、計測前の負荷、経過時間）を、少なくとも 1 回は切り分けて記録する。原因が確定しなくても、以後の比較は固めた A/B で行う。

**B. 影の caster を減らす（最優先）**
- 草の影の caster を、カメラからの距離で制限する（例：25〜40m の範囲内だけ、範囲の端は fade）。遠景帯の草は影に描かない。
- 影の caster には刃数の少ない Mesh（例：8 刃以下）を使う。
- これは「色と影で同じ主 observer の距離基準を使う」既存契約の変更になるため、新しい契約 version として明示し、旧 version の挙動は維持する。遠方の草の接地感は、既存の根元の暗さ・地表色で補う。
- 近景の影の見た目（株の足元の影、木の影）が後退しないことを画像で確認する。

**C. GBuffer と compaction**
- 近景の detail 刃が消える距離・刃数・overdraw を見直し、見た目の差が小さい範囲で頂点数を減らす。
- compaction の並列度を上げる（workgroup 数の増加、2 段 scan など）。安定順序・CPU 参照との一致・Indirect 引数の範囲検査は維持する。

**D. lighting**
- lighting が解像度の割に重い理由を調べ、影 sampling 等が原因なら対処する。原因が計測条件なら、その旨を記録して手を入れない。

## 4. 確認

- 対象 Build、CPU の root 一致・安定順序（compaction を変えた場合）。
- 固めた A/B 計測で、v2／v4／改修版の Chrome pass 別時間を並べる。Native も近遠を測る（p95 の外れ値が再現するかも記録）。
- Windows CoreCLR で v4 と同じカメラの near／middle／far／移動の画像を撮り、v4 と並べた比較 PNG を保存して目視確認する。特に近景の影と足元の接地感。
- 配布 SDK・3 Runtime・実 Chrome の確認は、Engine や Sample を変えた場合に既存の検証スクリプトで一度だけ行う。成功済みの確認を繰り返さない。
- 予算・上限・許容値は緩めない。目標に届かなくても、測定値と残る主費用を正直に記録する。

## 5. 成果物

- 新しい進捗資料 `plans/nature-grass-performance-progress.md`（計測方法、各段階の効果、採用／不採用の判断、最終の pass 別時間、画像比較、残る主費用）。必要なら[契約資料](../spec/nature-grass-quality-v1.md)を更新。
- 証拠 `artifacts/instant-game-nature-grass-performance-<日付>/`。AGENTS.md 冒頭の段落と試遊入口を最新へ更新。
- 完了報告は最初の作業指示書 §7 の形式（日本語）。GPU 時間は「v2／v4／今回」を同じ A/B 条件で並べた表を必ず含める。
