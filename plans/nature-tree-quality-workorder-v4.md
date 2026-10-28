# 作業指示書 v4：葉房の枝階層化・樹冠上部の量感・個体差（Codex実行用・段階制）

作成：2026-10-28（Claude）。実行者：Codex（gpt-6.1-terra、reasoning effort xhigh）。[樹木品質 v3](nature-tree-quality-progress.md#v3-修正工程2026-10-25)（engine `3fd1900` 統合後も同 hash を確認済み、[統合確認](nature-merge-engine-20261026-progress.md)）に続く画質工程。AGENTS.md の規則（近景・遠景の品質ルール、検証方針、**作業結果は進捗文書と `plans/history/` に書き、AGENTS.md は現在地の 1 行だけ更新**）と[ブランチ運用](../spec/git-branch-workflow-v1.md)を適用する。

## 0. 作業場所と進め方

- worktree `artifacts/worktrees/nature`、branch `codex/nature-quality`（先端 `21f1a89`、origin へ push 済み）。branch を切り替えない。`artifacts/worktrees/engine` と root checkout には書き込まない。
- git（およびgitを呼ぶBuild／SDKスクリプト）は権限昇格し `-c safe.directory=*` を付けて実行する。
- **段階制**：1 回の `codex exec` で 1 段階だけ行い、`artifacts/nature-tree-quality-v4/stageN/report.md`（日本語）を書いて止まる。Claude が画像を見て次の段階を `resume` で指示する。段階内では「撮影→目視→修正」を最大 3 回まで繰り返してよく、最良版を報告する。
- GPU・Build の排他：開始時と各撮影前に、他の `codex exec`、`dotnet`／`MSBuild`／`slangc`（自分が起動したもの以外）、`nvidia-smi` 上の python CUDA プロセスがないか確認する。使用中なら空くまで待つ（最大 2 時間、超えたら報告して止まる）。GPU を使う間は `artifacts/nature-tree-quality-v4/gpu.lock` を作り、終わったら消す。
- コミットは段階 3 の最後に 1〜2 個（日本語メッセージ、末尾 `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`、hook は飛ばさない）。push・engine への merge はしない。GIF・producer ndjson・生計測・Buildログ・SDK／製品／cache はコミットしない。
- `-o` の報告ファイルは各段階の**最後にだけ**書く。

## 1. 現状（v3 の画像と進捗資料より）

`artifacts/nature-merge-engine-20261026/run-082808/matched/tree-close.png` ほか。

1. **板状の葉房**：一房の投影面積が大きく、近景（木から7m）で広い card 面、尖った角、直線的な縁が見える。横から見ると板を重ねた形。
2. **房内の穴と下側の暗さ**：葉の面に黒い虫食い状の穴が散る。下側に暗い塊が残る。
3. **樹冠上部が疎ら**：上 1/3 で幹が透け、梢が細い棒に房が数枚付いた形。v3 は v2 比で樹冠被覆が約 9.4% 少ない。
4. **遠景の反復**：3 prototype の同形が並び、大きさ・傾き・色の個体差が乏しい。梢が単純。

実写参照は v1 で取得したローカルの `reference-yale-spruce.jpg`（コミットしない）。実写は細い小枝が垂れ、輪郭が針葉の束で連続して途切れる。

## 2. 段階

### 段階 1：葉房の枝階層化（最優先・近景）

- 新 Sample `assets/showcase/nature-tree-quality-v4/`（v3 から複製）で、一房の大きな card を、**主枝→小枝の 2 階層の小さな房**へ分ける。小枝房は主枝に沿って並び、先端ほど小さく垂れる。向き・湾曲・長さを seed で散らす。
- 針葉 Texture の coverage は、房 1 枚の**実投影サイズ**（7m・1080p で何 pixel か）に合わせて調整し、虫食い状の穴を減らす。alpha 閾値を上げるだけの対応を既定にしない。
- 下側の暗さは、葉裏の法線と AO の重みで和らげる（真っ黒な塊にしない、陰影は残す）。
- 三角形数は v3（415〜433／木）から増えてよいが、**木 1 本あたり 2 倍以内**を目安にする。超える場合は理由を書く。
- 撮影：v3 と同じ 6 camera（near／middle／far／window-move／tree-close／tree-side）と 1920×1080・露出1・Tick0・Historyなしで、**左 v3／右 v4** の比較 PNG を `stage1/` に保存。tree-close と tree-side を特に見る。
- 報告：改善した点、残る違和感（観察と原因仮説を分ける）、三角形数、比較 PNG のパス。

### 段階 2：樹冠上部の量感と個体差（中景・遠景）

- 上 1/3 の段に房を足し、梢は細い棒ではなく、短い小枝房が集まった先細りの形にする。幹は樹冠の中で見え隠れする程度（全部隠す必要はない）。
- 個体差：prototype を増やすか、インスタンスごとに高さ・太さ比・傾き（±数度）・樹冠の色相／明度を seed で変える。配置・ID・root・高さ・yaw の既存契約（Population v6）は変えない。変える必要があれば新 version として追加する。
- 撮影：段階 1 と同条件の 6 camera ＋短い横移動 24 Present（途中 4 枚）。比較 PNG（左 v3／右 v4）を `stage2/` へ。far と middle を特に見る。

### 段階 3：通常確認・費用・記録・コミット

- 対象 Build と、配置・bounds を変えた場合の CPU 参照の一致。
- SDK：v4 の検証スクリプト（v3 のものを複製して作る）で Windows CoreCLR の生成・Build・実行。Sample を変えたので NativeAOT と実 Chrome（WebGPU）も**一度だけ**通す。成功済みの確認を繰り返さない。
- 費用：v3 を基準に、同一 process の A/B（Tick0・10 秒待機・warmup4／12 sample、`eng/measure-nature-grass-performance.ps1`）で近景・遠景とも **+15% 以内**を目安。超える場合は pass 別の内訳と理由を記録する。予算・baseline・許容値は緩めない。
- 旧 v1／v2／v3 の Sample と SDK payload は同 byte で保持する。Engine DLL／Source は変更しない（必要になったら止めて報告）。
- 記録：[進捗資料](nature-tree-quality-progress.md)へ「v4 修正工程」の節、必要なら `spec/nature-tree-quality-v4.md`、`plans/history/nature.md` の先頭へ段落、AGENTS.md の自然の 1 行。試遊入口 `eng/play-nature-tree-quality.ps1` を v4 へ。
- 証拠は `artifacts/nature-tree-quality-v4/` に、比較 PNG・移動の代表 PNG・条件／確認の要約 JSON だけを残す。
- 作業で作った subst ドライブは最後に自分のものだけ外す。

## 3. やらないこと

- 写実品質や 60FPS を受理したと書かない。
- 草の proxy、樹皮の細密化、透過・森林 GI、Hi-Z、N3 以後はこの工程の対象外。
- 検証の許容値・予算・baseline を成功するように変えない。失敗原本は保持する。

## 4. 完了報告（段階 3 の `-o`、日本語）

変更の要約、v3／v4 比較 PNG のパス（6 camera）、残る違和感、三角形数、GPU 時間の A/B 表、確認結果と省略した範囲、コミット hash、`git status` の要約。
