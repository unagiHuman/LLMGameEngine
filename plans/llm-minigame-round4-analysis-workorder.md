# 作業指示：第4回評価（r5a／r5b）の分析（2026-10-26）

r5a／r5b：SDK `20261025-171447-c54bc73`（[負担軽減 v3](engine-llm-burden-reduction-v3-workorder.md)：接触診断・物理 preview・SDK root／find-api 候補・小さい Text 枠・smoke receipt・早見表 6.9KB・事前検査の導線）。条件は r4 と同じ（reasoning high、60分、`-Gpu`、r5a 正順／r5b 逆順）。

速報（r4 → r5）：合格 10/10 → 9/10（r5b m2 が正式 Check で「No checker output; crash or timeout」）。1周あたり token 平均 約1,630万 → 約1,990万、時間はほぼ横ばい。m5 が 11.1・14.1分 → 22.2・18.7分と大きく増加。**v3 は負担を下げていない可能性が高い。** 原因を特定し、次に何をすべきかを判断できる材料を作る。

作業ブランチ：`codex/minigame-calibration`。全 Workspace・保護 run は変更しない。新しい LLM 評価 run、エンジン・課題・ハーネスの変更はしない。

## 内容

1. これまでと同じ方法で r5a・r5b を分析し、r4a・r4b と並べる（合否、時間、初回 Build、Build／compile 失敗、selfcheck、token、変更量、非zero command の分類）。
2. r5b m2 の正式不合格の原因：判定器のクラッシュか timeout か、ゲーム側の原因（無限ループ・例外・物理の停止など）か、ハーネス側の問題か。selfcheck との違いも。根拠付き。
3. v3 の 1〜7 がそれぞれ使われたか・効いたか・逆に負担を増やしたかを、transcript の該当箇所付きで評価する。特に：
   - 早見表（getting-started 冒頭）を読んだ後、索引や find-api の利用・出力量が減ったか、増えたか。
   - 物理 preview（`PhysicsPreview` 等）を m2 で使ったか、使った結果往復が減ったか。
   - getting-started 自体が長くなって読込みが増えていないか（ファイルサイズと実際の読込み量を r4 と比較）。
4. m5 で時間・token が増えた理由（どこで往復したか）。
5. 結論：v3 の各項目について「残す／縮める／元に戻す」の判断材料を示す。AI の負担を下げるために、資料を増やすこと自体が逆効果になっていないかを評価する。次に試すべき改善を優先度順に挙げる。
6. 各 r5 ゲームの GPU 代表画面を `artifacts/llm-minigame-eval/round4/<id>-<run>.png` に保存（画素無変更）。不合格の m2 は撮れない場合その旨。

## 成果物

- `artifacts/llm-minigame-eval/round4/report.md`。commit・push し、`engine` へ `--no-ff` でマージして push する（**この分析文書の engine へのマージ・push はユーザーが許可している**。エンジン本体の変更ではない。engine の作業フォルダに他セッションの未commit tracked 変更がある場合はマージしない）。SDK の再公開は不要。
- commit message 末尾は `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。force push・main 更新・削除・root checkout の変更はしない。
