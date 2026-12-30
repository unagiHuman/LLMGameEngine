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

---

# 段階 2（2026-12-30 追記。段階 1 は受け取り、コミット済み）

段階 1 で、足場を調べる時間はほぼ消えた。残りは姿勢の計算で、混在 500 体・箱 400 個の `update` は exe で 17.6 ms（中央値）。これを、作者に何も気付かせずに軽くする。

## 方向（依頼側の設計）
- 作者は 1 体ずつ「動かす → `update`」と書くので、全員分がそろうのは最後の 1 体の後。そこで exe では、`update()` は入力を集めて待ち行列に入れ、描画の直前か、誰かが結果を読んだ時に、たまった分をまとめて C# の複数スレッドで計算する。`Cloth` と同じ考え方。
- 結果を読む入口は多い：骨の `quaternion`・`position`、骨の行列の更新、`feet`・`values`、同じモデルに続けて働く `Limbs`・`Ragdoll`・`Cloth`・`Sway`・`Animator`、同じ個体の次の `update`、ほかの個体の部品を足場にする ray。どこから読んでも、待っている計算が先に済み、そのフレームの値が返る形にする。
- 作者の関数（`look(() => ...)`、桶の位置など）と足場の ray は、作者が書いた順のまま `update()` の中で呼ぶ。足の計算（`Steps`）が ray に依存する分は、JavaScript に残してよい。
- 読む入口を漏れなく押さえられない、または押さえる費用が得を消すと分かったら、遅らせずに 1 体ずつ C# を呼ぶ形（スレッドなし）に替えてよい。どちらを採ったかと、その理由の数値を報告に書く。
- クリップに重ねる使い方、`act`・`hit`・`Character` 付きなど、まれな組み合わせは JavaScript の計算のままでもよい。その一覧を spec に残す。

## 事実
- 原本は JavaScript、C# は `eng/make-*-cs.mjs` で作る（`--check` 付き）。ブラウザーと iPhone の Web 版は JavaScript のまま動く。
- .NET の `Math.Sin`・`Exp`・`Atan2` などは、V8 の結果と最後の bit が違い得る。V8 側は fdlibm 由来の実装。`Cloth` と `Ragdoll` は四則と平方根を中心に書いてあるので、この問題をほぼ避けている。exe と Chrome の `sum`（1 mm 単位）は、今は一致している。
- `Parallel.For` の使い方と体数が少ない時の切り替えは `JsRagdolls.cs` にある。
- exe は `artifacts/js-crowd` の下に専用のコピーを作って試せる。C ドライブの空きは約 100 GB で、これが下限なので、新しい製品のビルドは 1〜2 個にとどめ、終わったら自分で作った出力を消す。

## 目安と確認
- exe で、混在 500 体・箱 400 個の `update` と待ち行列の計算の合計が、ページのスレッドで中央値 4 ms 以内。遅らせた計算は、描画側に移っただけにならないよう、合計で測る。
- 1 体・10 体・100 体でも、段階 1 より遅くならない。
- 「変わらないもの」は段階 1 と同じ。Node の検査はすべて JavaScript 版で通り、exe では C# 版と JavaScript 版の骨の値を直接比べる（`?js=1` のような切り替えは `Cloth` に例がある）。
- `eng/verify-js-crowd.mjs` に、`update` の直後にいろいろな入口から読む検査を足す。

残すものは段階 1 と同じ。報告は `artifacts/js-crowd/stage2/report.md`。

---

# 段階 3（2026-12-30 追記。段階 2 は受け取り、コミット済み）

同期で C# を呼ぶ形と、4 ms に届かない理由は了解した。並列化と 4 ms はここでは追わない。

残っているのは、効き目が「何もせず歩く個体」に限られること。作者が書くゲームでは、鹿はプレイヤーを見る、敵は殴られてよろける、人は `Character` で動いて跳ぶ、が普通で、今は 1 度でもそうすると以後ずっと JavaScript に落ちる。**ふつうに書いたゲームの群れでも、段階 2 の速さが続く**ようにしたい。

## 目指すもの
- 使う頻度が高い順に、`look`（人・動物）、`Character` を渡した個体、空中（跳ぶ・落ちる）、`hit`、`eat`・`rest`、`act`・`pose` への代入、`walk: false`。C# で計算するか、その間だけ JavaScript で計算して普通の歩きに戻れば C# に戻るかは、効果と手間で選んでよい。
- 切り替わりの瞬間も、骨の動きは JavaScript だけで計算した時と同じ。
- 目安：exe で、混在 500 体・箱 400 個の全員が 1 つの物を `look` し続ける時と、全員が 1 度跳んでから歩く時に、段階 2 の「ただ歩く」の 1.3 倍以内。`Character` 付きは、`Character.update` を除いた `Body` の分で比べる。
- 最初の 1 回の遅れ（動物で 2.8 → 21.6 ms）は、CoreCLR の JIT が原因に見える。製品は NativeAOT なので実害は無いはずだが、確かめていない。確かめるのは依頼側が候補の SDK で行う。

「変わらないもの」、確認の道具、残すものは段階 1・2 と同じ。報告は `artifacts/js-crowd/stage3/report.md`。実際のゲームに近い混ざり方（見る・跳ぶ・殴られる・`Character` が混在）の表を 1 つ入れる。
