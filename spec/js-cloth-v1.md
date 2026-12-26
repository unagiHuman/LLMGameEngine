# js-three の布と揺れ物 v1（2026-12-27）

`../js/engine/cloth.js` の `Cloth`（布）・`Sway`（髪・しっぽ・耳・スカートなどの骨）・`Rope`（綱と、その先に下げた物）。物理の library は使わない。使い方は SDK の `docs/js-backend.md`「Cloth, hair and ropes」。

## 書き方の約束

- three.js の mesh・model をそのまま渡し、毎 frame `update(秒)` を呼ぶだけ。布の点・糸・着ている人の体の形・揺らす骨は自分で見つける。
- 1 つずつ書いてよい。exe では同じ frame の分をまとめて C# で、複数の thread で計算する。`update` は値を集めるだけで、計算は描画の直前か、誰かが結果を読んだときに行う。

## 計算

- 1 秒を 480 step に分ける（frame の長さで割り切れるよう step の長さを合わせる）。step ごとに 1 度ずつ、次の順で解く：風（2 step に 1 度）→ 速さと重力 → 持つ所から届く長さ → 糸の長さ → 当たる物・地面 → 速さ。
- 持つ所から届く長さは糸の前に解く。後に解くと、2 つの角で持った布が真ん中で裂けるように伸びる。
- 当たる物：箱・球・カプセル・円柱は形のまま（動いてよい）、他の mesh は三角形。着ている人はカプセル。始めから中にある点は、その深さまでを許す（弾き出さない）。
- 地面の関数は、点の足もとの傾いた平面として扱う（1 点につき 1 frame 3 回呼ぶ。1 m 以上上にある点は 1 回）。
- 0.5 秒で 4 mm より動かなければ止まり、計算も GPU への送り直しもしない。持つ所・乗っている物・風・重力・地面が変わる、`push` されると起きる。風に `gust` があるあいだは止まらない。
- 持つ所が 1 frame で 1 m＋30 m/s 分より動いたら、瞬間移動とみなして布ごと運ぶ。
- 数値：`cloth-solve.js` が原本。`JsClothSolve.cs` は `eng/make-cloth-cs.mjs` が作る（`--check` で一致を確かめる）。exe の C# と JavaScript は最後の 1 bit まで同じ。exe とブラウザーは少し違う。

## 確認

- `node eng/verify-js-cloth.mjs`：15 項目（伸び、fps による差、乗る・止まる・起きる、人の体、skin、しっぽ、綱、間違いの知らせ）。GPU 不要。
- 見本 `src/Samples.ThreeJs/js/pages/cloth`（`?view=`、`?at=`、`?crowd=`、`?js=1`）。

## 対象外

布どうし・布自身の衝突、破れる布、水を含む布、布から物を押し返す力、`cannon-es` の物への力、`InstancedMesh` の布、morph target のある布、`WebGPURenderer`、exe とブラウザーで同じ結果。
