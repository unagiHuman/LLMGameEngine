# 敵の頭脳：見る・聞く・行動を切り替える（three.js のゲーム・v1）

`js/engine/brain.js`。歩くのは `Crowd`（`spec/js-navigation-v1.md`）、何をするかを決めるのが `Brains`。JavaScript だけなので、ブラウザでも同じ計算・同じ結果。

```js
import {Brains, SightHelper} from '../js/engine/brain.js';
const brains = new Brains(level, crowd);                    // level: 隠す物（壁・箱）の mesh
const hero = brains.watch(player, {height: 1.7});           // position を持つ物なら何でも
const guard = brains.add(crowd.add(position, {speed: 4}), {patrol: [a, b, c]});
guard.onAttack = () => player.hurt(10);
// 毎コマ
hero.height = crouching ? .95 : 1.7; hero.noise = running ? 7 : 0;
brains.update(seconds); crowd.update(seconds);
mesh.position.copy(guard.position); mesh.rotation.y = guard.heading;
```

## 見る・聞く

- 1/10 秒ごとに、頭・胸・足・左右の 5 か所へ線を引き、`level` の三角形に遮られない割合を出す。`sight`（18 m）、`angle`（110 度）。視野の端は半分の速さ。`near`（1.5 m）より近ければ、後ろでもすぐ気付く（間に壁があれば気付かない）。
- `awareness` が 0→1 に上がり、1 で確信（`sure`）。全身が見える時、視界の端の距離で `notice`（1.5 秒）、すぐ近くで 1/5。一度確信した後の 20 秒は 2 倍早い。見えなくなると `forget`（5 秒）で 0 に戻る。
- 相手の `height`（しゃがむと低い箱に隠れる）、`visible`（0〜1。暗がり・草むら・変装）、`noise`（足音が届く m）、`active`（倒れた・乗り物の中）を、変わった時に入れる。同じ `team` の相手は無視する。
- 音：`brains.noise(place, radius, by)`。間に壁があれば届く距離は `muffled`（半分）。分かるのは場所だけで、誰かは分からない。聞いた者の配列を返す。
- 隠す物：半透明・透過の材質は隠さない（窓ごしに見える）。`userData.sight = false`（草、金網）／`true` で決められる。`SkinnedMesh` は隠さない。葉の抜き（`alphaTest`）は板として隠す。動いた扉は `brains.sight.refresh(door)`、足す `add`、除く `remove`。
- `brains.sight.blocked(a, b)`、`brains.sight.reach(from, direction, far)`、`guard.canSee(point)` は、弾や監視カメラにも使える。

## 行動

| state | すること | 次 |
|---|---|---|
| `patrol` | `patrol` の場所を順に回り、着くと `wait` 秒見回す。場所が無ければ持ち場に立つ | 気配で `suspicious`、確信で `chase` |
| `suspicious` | 止まって向き、見に行き、見回す | 何も無ければ `patrol` |
| `chase` | 追う。見失って `memory` 秒は居場所が分かり、その後は最後に見た所へ | 届けば `attack`、着いても居なければ `search` |
| `attack` | 構えて（`before` 秒、避けられる）打つ。当たった時に `onAttack(target)` | 離れれば `chase` |
| `search` | 近くの見えない所を `search` 秒探す。仲間と場所を分ける | `patrol` |
| `flee` | `flee: true` か `flee: b => b.health < 3`。相手から見えない所へ逃げる | 落ち着けば `patrol` |

`onChange(state, before)`。`call: 15` で、追い始めた時に 15 m 以内の仲間へ知らせる。`guard.tell(hero, place)`（警報・カメラ）、`guard.calm()`、`guard.go('patrol')`。離れて撃つ敵は `attack: 12`（見えている時だけ `attack` になる）。

自分の行動を足す・替える：

```js
brains.add(agent, {states: {sleep: {enter(b) { b.stand(); }, update(b, dt) { return b.time > 30 ? 'patrol' : b.react(); }}}}).go('sleep');
```

`update` は次の state の名前か何も返さない。`b.react()`（感覚が求める state）、`b.walkTo(p, speed)`、`b.there`、`b.stand()`、`b.face(p, dt)`、`b.time`、`b.data`（自分用の数・文字。保存される）。

## 組：囲む・順番に攻める・隊列

```js
const pack = brains.squad([a, b, c, d], {patrol: [p, q], formation: 'wedge'});   // a が先頭。add・onAttack は 1 人の時と同じ
```

これだけで、次のようになる。1 人ずつの設定・`onAttack`・自分の state はそのまま使える。

- **知らせる**：1 人が見ている相手は、`voice`（30 m）以内の仲間も知っている。
- **囲む**：確信した者は `surround` になり、相手から `distance`（3.5 m）の所に、互いにできるだけ離れて立ち、相手を向く。壁で立てない向きは使わず、狭い所では後ろに並ぶ。`attack` が `distance` より長い者（弓）は、その 8 割の距離に立つ。
- **順番**：同時に攻めるのは `attackers`（2）人。`blows`（1）回打つと下がり、`pause`（0.5 秒）後に、近くて長く待った者が行く。弓も同じ順番に入る。6 秒打てなければ交代。組の人数が `attackers` 以下なら、下がらずに攻め続ける。
- **隊列**：`patrol`（組の設定。無ければ先頭の者の `patrol`）を先頭が歩き、ほかは `formation` の位置につく。`'column'`・`'line'`・`'wedge'`・`'square'`・`'circle'`、または `(i, n, spacing) => ({x: 右へ, z: 前へ})`（m）。門や通路では、先頭の通った道を 1 列でたどり、抜けると元の形に戻る。遅れた者がいれば先頭がゆっくりになる。
- `pack.goTo(place, speed)`（着いてそろうと `pack.arrived`）、`goTo(null)` で見回りへ戻る。`pack.follow(player)` は、動く物について行く（味方の隊。`team` を相手と同じにする）。
- `pack.target`、`pack.attacking`（順番が来ている者）、`pack.members`、`pack.leader`、`pack.add(b)`、`pack.remove(b)`。`brains.remove(b)` で組からも抜け、先頭が抜ければ次の者が先頭になる。`b.squad?.members.length` は `flee` の条件に使える。

## 隠れて撃つ

```js
const guard = brains.add(crowd.add(position, {speed: 4}), {attack: 14, every: .2, before: .4, burst: 3, cover: true});
guard.onAttack = target => shoot(guard, target);            // 1 発ごと
brains.shot(muzzle, hitPoint, hero);                        // 自分が撃った弾。近くを通られた者は頭を下げる
model.crouch(guard.low); model.aim(guard.aiming);           // 0〜1 のしゃがみ、体を出しているか
```

- 隠れ場所に印を付ける必要はない。歩ける床の縁（`NavMesh`）で、すぐ外に高さ 0.8 m 以上の隠す物（`Brains` の `level`）がある所を 0.5 m おきに候補にする。床の区画ごとに 1 度だけ調べ、物が動いて床が作り直されれば調べ直す。
- 選び方：相手の目から、しゃがんだ体（`crouch`、1 m）の中央と左右が隠れ、かつ、立つか横へ 0.5〜1.15 m 出れば相手が見える所。近さ、`attack` の 65 %（場所を変えるごとに 10 % ずつ近く）の距離、仲間と違う向き、相手のそばを通らないこと、で点を付ける。仲間の場所から 1.3 m 以内と、直前にいた所は避ける。
- 動き（`b.data.phase`）：`find` → `run` → `hide`（0.7〜1.8 秒）→ `out` → `shoot`（`before` 秒狙い、`every` 秒ごとに `burst` 発）→ `back` → `hide`。2〜4 回撃つと次の場所へ。味方が射線にいる間は撃たない。
- 相手が回り込んで見える所に来ると、すぐ別の場所へ。2.5 m 以内に来られたら、その場で撃つ。2 回体を出しても見えなければ、仲間が見ている間は別の場所へ、誰も見ていなければ最後に見た所へ行き（`chase`）、探す。隠れる物が無ければ、立ったまま撃つ。
- `brains.shot(from, to, by)`：線から 1.5 m 以内の敵（同じ `team` を除く）の配列を返す。隠れている者は 1.2 秒は出て来ない。まだ気付いていない者は、撃った所を見に行く。
- 組では、同時に体を出すのは `attackers` 人、同時に場所を変えるのは半分まで。囲む動き（`surround`）は、`cover` の無い者だけがする。
- `attack` は 4 m 以上（`JS_BRAIN_SETTING`）。`cover` の中身は `js/engine/cover.js`（`brain.js` が読む。ゲームからは読まない）。

## 保存・表示

`JSON.stringify(brains)` と `brains.fromJSON(text)`（同じ順に `watch`・`add`・`squad` した後で。組の順番と立ち位置も続く。`follow` の相手は保存しないので、もう一度渡す）。続きは保存しなかった時とほぼ同じだが、群衆の速さは保存しないので 1 歩ずつの一致はしない。`new SightHelper(guard)` を scene に足し、毎コマ `update()` すると、視界が床に緑・黄・赤で出る（足元から 1 m の高さで壁を見る。見えている範囲の目安で、判定そのものではない）。

## 知らせ・費用

`JS_BRAIN_LEVEL`、`JS_BRAIN_CROWD`、`JS_BRAIN_AGENT`、`JS_BRAIN_TARGET`、`JS_BRAIN_SETTING`、`JS_BRAIN_STATE`、`JS_BRAIN_SQUAD`、`JS_BRAIN_SAVE`。敵 200 体・相手 4 人・家 400 軒で 1 回 0.07 ms（この PC）。囲んでいる 6 人の組 20 個（120 体）で 1 回 0.03 ms（広場、相手 1 人）。隠れて撃つ 60 体・物 120 個で 1 回 0.15 ms（最大 4 ms）。

含まない物：組どうしの作戦（おとり、別の道からの回り込み）、手榴弾で隠れ場所から追い出す動き、音の回り込み、明るさからの自動判定（`visible` に入れる）、振る舞いを組む画面。`World` の区画では、`entered` で `brains.sight.add(group)`、`left` で `remove`。

試験 `eng/verify-js-brain.mjs`、`eng/verify-js-squad.mjs`、`eng/verify-js-cover.mjs`。見本 `src/Samples.ThreeJs/js/pages/sneak`（夜の倉庫）、`pages/squad`（砦の見回り隊。`?alone=1` は組なし）、`pages/shootout`（資材置き場の撃ち合い。`?marks=1` で各自の場所）。どれも `?auto=1` で自動。
