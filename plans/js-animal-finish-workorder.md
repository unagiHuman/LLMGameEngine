# 四足の動物の動きの仕上げ（Astra への作業指示）

2026-12-31。作業場所は worktree `engine-e8`、枝 `codex/js-animal-finish`（最新の `engine` aeb2a35d を含む）。

## 目指すもの
`engine/animal` の `Animal` は公開済み。クリップの無い鹿や狐が、作者がモデルを動かすだけで歩き、足も滑らない。ただし、動きは「機械が正しく足を置いている」段階で、生き物の重さや意思が感じられない。

作者が今と同じ `new Animal(model, {level})` と `deer.update(seconds)` だけを書いて、森の中を歩く鹿や、庭を走り回る犬を見た人が「本物の動物の動きだ」と感じること。体重が足から足へ移り、背中と肩と首がそれに応え、曲がる前に頭が先に向き、止まる時は体が追いつく。鹿は鹿らしく、狐は狐らしく見える。

## 対象（目立つ順）
1. **歩く・速歩・駆け足**：足の軌道、着地と蹴り出し、肩甲骨と腰の上下と左右の揺れ、首と頭の釣り合い、背中のしなり。速さと体の大きさで変わる歩幅と拍子。歩き方の切り替わり。
2. **向きを変える**：その場で、歩きながら、走りながら。頭・首・胸・腰の順に曲がり、内側の脚と外側の脚の仕事が違う。
3. **動き出しと止まる時**：踏み出しの前の重心、急な加速と急停止、止まった後に足をそろえ直す事。
4. **食べる・伏せる・座る・起き上がる**：前か後ろの片側から順に。
5. 立っている間の小さな動き：体重の移し替え、耳、尾、頭。骨があれば使う。

手段は任せる。先に今の動きを自分で見て、どこが生き物らしくないかを書き出し、効く順に直す。

## 今の絵で見えた事（依頼側の観察。`artifacts/js-animal/out` の `d*.png` は鹿、`f*.png` は狐の 12 コマ）
- 鹿の駆け足（`dg`）は、前脚 2 本・後ろ脚 2 本がほぼそろって動き、縮んだ時に 4 本が腹の下の 1 点に集まる。首は 1 周の間に大きく前へ倒れて戻る。
- 食べる鹿（`de`）は、胸が深く沈み、尻が高く残る。首は長いのに、前脚を折って口を下げている。
- 伏せた鹿（`dl`）は、前脚を前へ投げ出している。実際の鹿は前脚を体の下へ折り、後ろ脚は横へ流す。伏せる途中は前後が同時に沈む。
- 歩く鹿（`dw`）は、胴がほとんど動かず、肩と腰に体重が乗って見えない。

## 事実
- 方式と制限は `spec/js-animal-v1.md`、大勢の時の作りは `spec/js-crowd-v1.md`。実装は `src/Engine.Js.Game/js/animal.js`・`legs.js`（`Steps`。`Body` と `Legs` も使う）・`pose-solve.js`。
- 姿勢の計算は 2 か所にある。`animal.js` の `update` の後半（クリップと重ねる時、`eat` に関数を渡した時など）と、`pose-solve.js` の `animalPose`（普段）。両方が同じ動きになること。exe では C# の `JsPoseSolve.cs` を使い、これは `node eng/make-pose-cs.mjs` が `pose-solve.js` から作る。手で直さない。exe・ブラウザーで骨の位置の合計が一致する約束は保つ。
- 見本は `src/Samples.ThreeJs/js/pages/animal/src/index.js`。`?strip=deer&v=4` で 1 周の 12 コマ、`&do=eat|sit|lie|turn|hill|jump|look|clip`、`&angle`・`&high` で見る向き、`&ref=0|1|2` で Fox に付いている手作りのクリップ（見回す・歩く・走る）をそのまま再生する。人が作った動きとの比較に使える。新しい表示を足してよい。
- 撮影と動画の道具は `artifacts/js-animal`（`run.sh`・`web.sh`・`film-chrome.cjs`）、大勢の計測は `artifacts/js-crowd/stage3`、動く物の入った新しい `runner` は `artifacts/js-shade/runner`。読むだけにし、写して使う。
- 自分の物はすべて `artifacts/js-gait` に作る。素材や動画はネットから取り寄せない。実際の動物の足の順・着地の割合・関節の動きは、知っている研究の値を使い、何を根拠にしたかを報告に書く。

## 守ること
- 公開済みの名前・既定値・エラーコード、three.js のファイル、既存の検査の許容値は変えない。作者に新しい呼び出しを求めない。
- 骨の数や名前が違うモデル、コードで組んだ箱の犬、鼠から象までの大きさ、坂・階段・石・動く床でも崩れない。
- 人（`Body`）と `Legs`、クリップだけで動く動物の動きは、今と数値まで同じ。

## 目安（NativeAOT の exe、手元の PC）
- 人と動物 500 体の `update` は、直す前と交互に測って +10 % 以内。超えた時は数字のまま報告する。

## 確認
- 直す前と後を、同じ速さ・同じ時刻・同じ向きで並べる：鹿と狐の、歩く・速歩・駆け足を横・前・後ろ・斜め上から。曲がる、止まる、動き出す、食べる、伏せる、起きる。近く（脚と肩）と、10 m 以上離れた所の両方。
- 静止画の連続だけでなく、実際の速さの動画でも見る。動画は `artifacts/js-gait` に置く。
- exe とブラウザーの両方。`node eng/verify-js-animal.mjs`（新しい場合を足す）・`verify-js-crowd.mjs`・`verify-js-body.mjs`・`verify-js-limbs.mjs`・`verify-js-ragdoll.mjs`・`verify-js-errors.mjs`・`node eng/modules/check.cjs`・`verify-js-web.mjs`（`TYPESCRIPT_JS=third_party/typescript-5.7.3/typescript.js` が要る）。独立なので並べてよい。
- GPU を使う前に札を取る（`GPU_OWNER=js-gait; . artifacts/gpu-lock/gpu-lock.sh`。読み込むと変数 `K` が上書きされる）。

## 残すもの
- 変更した source と生成した C#、検査、`spec/js-animal-v1.md` の更新、説明書 `eng/binary-sdk/docs/js-backend.md` の `Animal` の所だけ。コミットは依頼側がする。
- `artifacts/js-gait/report.md`：見つけた不自然さと直し方、根拠にした値、前後の絵と動画の場所、時間、確かめた事と確かめていない事、まだ生き物らしくない所（未受理）。
