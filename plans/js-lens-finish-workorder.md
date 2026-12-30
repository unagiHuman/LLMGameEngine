# レンズのぼけの仕上げ（Astra への作業指示）

2026-12-30。作業場所は worktree `engine-e8`、枝 `codex/js-lens-finish`（最新の `engine` から）。

## 目指すもの
`engine/lens` の `Lens` は公開済み（SDK `20261230-043912-8fb8d8c`）。真ん中の絵は良いが、縁を見ると作り物と分かる。作者が値を触らない既定のままで、近く・中くらい・遠くのどの絵でも、縁が写真のように見えること。止まった絵だけでなく、カメラと物が動いている間も。

## 直したい見え方（目立つ順）
1. **強くぼけた手前の物の縁が硬い**。奥へ合焦した近景の、かばん・木箱・腕の縁（`?view=near&focus=lamp`）。ぼけた物が周りへ溶けず、輪郭が残る。
2. **明るい縁の白い点と、小さな白い四角**。中景（`?view=mid`）の赤い樽。クリーム色の帯の右下の縁に、白い点が破線のように並ぶ。樽の右端、後ろの緑の樽の白く光る輪が隠れる所に、縦 8 画素ほどの白い四角が出る。レンズなしの絵では目立たない。拡大は `artifacts/js-lens/before-rib.png`（上段はレンズなし、下段はレンズあり、右列は素材あり）。
3. **細い線のちらつき**。電線、窓の桟、床の目地、レールが、カメラが動く時にちらつく。
4. 明るい点の周りの輪郭と、遠くの小さな金属の光のちらつき（前回の報告の未受理）。`wear` 側が原因の分は、直せるなら直してよい。

まず原因を画素で確かめてから直す。手段は任せる。いまの作りを部分的に直しても、ぼかし方を作り直してもよい。

## 事実
- 実装と制限は `src/Engine.Js.Game/js/lens.js` と `spec/js-look-v1.md`。前回の報告は `artifacts/js-look/report.md`。撮影と測定の道具（`run.sh`・`proof.sh`・`profile.sh`・`runner`・`sample-bin`・`optics.js`）は `artifacts/js-look` にあり、写して使ってよい。元のファイルは書き換えない。
- ページは `src/Samples.ThreeJs/js/pages/look/src`。`?at=` で時刻が決まり、`move=1` でカメラが動く。
- 1 フレームに場面を描くのは 1 回。`VolumetricLight` と場面の描画を共有する約束と、`over`・`EffectComposer` での使い方は変えない。
- 同じ JavaScript が、exe（V8 + Vulkan）、ブラウザーの WebGL2、iPhone の Web 版で動く。前のコマの絵を使う方法は、`?at=` で同じ絵になることと、`reset()`・`over`・画面の大きさの変更を満たせる時だけ。
- 起動時に NVIDIA のドライバーの中で落ちる件は、公開済みの `engine` で直っている。前回の `runner` の DLL は直す前のもの。
- three.js のファイル、公開した書き方（名前・既定値・エラーコード）、検査の許容値は変えない。

## 目安
- 前回と同じ条件（1920 × 1080、RTX 4070 Laptop、`profile.sh`）で、レンズの GPU 増加は強い前ぼけでも 2 ms 以内。増えるメモリは今の 93 MB から大きく増やさない。
- `Lens` を使わないページの絵と速さは、今とまったく同じ。

## 確認
- 上の 1〜4 を、直す前と後で、同じ場所・同じ時刻の等倍の切り出しで並べる。3 と 4 は連続したコマで見る。1 か所を直して別の所が悪くなっていないか、`optics.js` の点光源と細線、`focus=lamp`、`air=1`、明るい背景の前の暗い物、暗い背景の前の明るい物でも見る。
- exe とブラウザーの両方。`node eng/verify-js-lens.mjs`・`verify-js-wear.mjs`・`verify-js-volumetric.mjs`・`verify-js-errors.mjs`・`node eng/modules/check.cjs`。独立なので並べてよい。
- GPU を使う前に札を取る（`GPU_OWNER=js-lens; . artifacts/gpu-lock/gpu-lock.sh`）。
- 良く見えない所は、正直に「未受理」と書く。数字が良いことを、絵が良いことの代わりにしない。

## 残すもの
- 変更した source、`spec/js-look-v1.md` の更新（方式・測った値・できない事）、要る時だけ説明書。コミットは依頼側がする。
- `artifacts/js-lens/report.md`：原因、前後の絵の場所、GPU の時間とメモリ、確かめた事と確かめていない事、未受理の所。
