# 大勢の人と動物を、書き方はそのままで軽くする（Astra への作業指示）

2026-12-30。作業場所は worktree `engine-e8`、枝 `codex/js-crowd`（最新の `engine` から）。

## 目指すもの
作者（主に LLM）は、three.js を普通に書き、`new Body(model, {level})`・`new Animal(model, {level})` を 1 体ずつ作って、毎フレーム動かして `update(秒)` を呼ぶ。100 体でも 500 体でも書き方は同じで、速くする仕事はエンジンが黙って引き受ける。「群れ用の別の書き方」を覚えなくてよいことが、この仕事の値打ち。

## 分かっていること（この PC、Node、`update` だけの時間、100 体）
| | 平らな床だけ | 低い箱を 400 個置いた床 |
|---|---:|---:|
| Fox の速歩（`Animal`、2 m/s） | 2.9 ms | 23.3 ms |
| hero.glb の歩き（`Body`、1.4 m/s） | 2.8 ms | 21.4 ms |

- 箱のある床では、時間の約 6 割が `character.js` の `Ground.look()` の中（`go` と `shapeOf`）。`Body`・`Animal`・`Legs` は `levelOf()` で 1 体ごとに `Ground` を作り、毎フレーム各自が場面全体を調べ直している。`Character` は同じ `level` の `Ground` を `grounds` で共有している（`character.js` 540 行付近）。
- `Body` と `Animal` は、自分のモデルを自分の `Ground` の `ignored` に入れている。共有すると、箱を組んだ動物（SkinnedMesh でない体）が、ほかの動物の足場になるかどうかが変わり得る。
- 作者は `update` の直前に位置を動かし、直後に骨の位置を読むことがある（手に持つ物、当たり判定、`Limbs`、`Ragdoll`、`Cloth`、`Sway`）。
- `Cloth`・`Ragdoll`・`Fracture`・`Bounce` は、exe では C# で計算している（`JsCloths.cs`、`JsRagdolls.cs` と `eng/make-*-cs.mjs`）。JavaScript を原本にして C# を作り、最後の 1 bit まで合わせている。ブラウザーと iPhone の Web 版は JavaScript のまま。

## 段階 1：足場を調べる仕事を共有する
同じ足場の上に何体いても、場面を調べるのは 1 フレームに 1 回で済むようにする。ブラウザーでも効く。
- 目安：箱 400 個の床の 100 体が、平らな床の 2 倍以内。
- 動く床、途中で足した物・消した物・見えなくした物、`InstancedMesh`、`Terrain`、`Character` と `Body` の混在、別々の `level` が、これまでと同じように働く。
- 終わったら `artifacts/js-crowd/stage1/report.md` を書いて止まる。

## 段階 2：姿勢の計算を C# でまとめる（段階 1 を見てから、続きとして頼む）
exe では、姿勢の計算を C# に移し、できる所は複数のスレッドで行う。
- 目安：この PC の exe で、500 体の `update` の合計が、ページのスレッドで 1 フレーム 4 ms 以内。
- `update()` のあとに骨や `feet`・`values` を読めば、今と同じく、そのフレームの値が返る。
- 1 体だけの時に、今より遅くならない。

## 変わらないもの
- 公開の書き方、エラーコード、見える動き。見本 `pages/legs`・`pages/animal`・`pages/borrow`・`pages/limbs`・`pages/mover` が console に出す `sum` は、今と同じ値（計算の順で値が動く場合は、理由と差の大きさを報告に書く）。
  - `legs`：`?at=1.6` f77df798、`?at=3` 92e77ea8、`?at=2.15&close=1` 5197738b
  - `animal`：`?at=2.6` 5c65710d、`?at=3&close=1` a632e941
- three.js のファイルと、検査の許容値。

## 確認の道具
- `eng/verify-js-{body,animal,human,limbs,mover,climb,follow,terrain,river,sky,navigation,brain}.mjs`：GPU 不要。各数秒〜。互いに独立なので並べて走らせてよい。
- 大勢の速さと、上の約束を確かめる検査を `eng/verify-js-crowd.mjs` として足す（1 分以内）。旧版との比較は `git show origin/engine:<path>` で取り出せる。
- ページを Chrome で描く例は `artifacts/js-animal/web.sh`、exe と Chrome の両方で描く例は `artifacts/js-animal/run.sh`。GPU を使う前に `artifacts/gpu-lock` の札を取る（`GPU_OWNER=js-crowd; . artifacts/gpu-lock/gpu-lock.sh`）。

## 残すもの
- 変更した source、`spec/js-crowd-v1.md`（方式・測った値・黙って違う所）、`eng/binary-sdk/docs/js-backend.md` の該当する文。コミットは依頼側がする。
- 報告：前と後の表（平ら／箱 400 個 × 100 体・500 体、`Body`・`Animal`・混在、中央値と 95%）、残った時間の内訳、目安に届かない場合はその理由。`update` のほかに 1 フレームで大きい所（`updateMatrixWorld`、`Skeleton.update`、描画の呼び出し）が見えたら、数値だけ書き添える。
