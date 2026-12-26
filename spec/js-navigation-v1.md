# 歩ける場所・道探し・群衆（three.js のゲーム・v1）

`js/engine/navigation.js`。敵・仲間・通行人が、壁や段差を避けて目的地へ行き、互いにぶつからない。JavaScript だけなので、ブラウザでも同じ計算・同じ結果。

```js
import {NavMesh, NavMeshHelper, Crowd} from '../js/engine/navigation.js';
const nav = new NavMesh(level, {radius: .35, height: 1.8});   // level: 地面・壁・階段の mesh（Group か配列）
const path = nav.findPath(from, to);                          // {points, complete, length, links}、近くに床が無ければ null
const crowd = new Crowd(nav), guard = crowd.add(position, {speed: 3});
guard.goTo(place); guard.follow(player, 1.2); guard.halt();
// 毎コマ
crowd.update(seconds); mesh.position.copy(guard.position); mesh.rotation.y = guard.heading;
```

## 歩ける場所（NavMesh）

- 三角形を `cell` の升目に入れ、坂（`maxSlope` 45 度）・段（`stepHeight` 0.3 m）・頭上（`height`）・壁や縁までの間（`radius`）で選び、長方形にまとめる。橋の上と下、建物の各階のように重なっていてよい。閉じた箱の中は床にしない。
- `cell` は既定で `radius` の 1/3。広い所では 0.2〜0.3 にする（作る時間は面積に比例）。壁までの間は、最大で `cell` の半分だけ `radius` より狭くなる。`stepHeight / tan(maxSlope)` より大きくはできない（`JS_NAV_CELL`）。
- mesh の `userData.navigation = false` は無い物として扱い、`'block'` は邪魔なだけで上を歩けない物にする。`InstancedMesh` も使える。`SkinnedMesh`・`BatchedMesh` は止まる（`JS_NAV_OBJECT`）。水や飾り、動く人物は `false` にするか、`level` に入れない。
- 門や箱が動いたら `nav.refresh(gate)`、足す `nav.add(crate)`、除く `nav.remove(crate)`。その周りの升目だけを作り直し、全員が道を選び直す（数コマに分ける）。毎コマ動く物には向かない（人や車は `body` で）。
- `nav.link(a, b, {both, cost, name})`：歩かずに渡る所（飛び移る、飛び降りる、はしご）。渡っている間は `agent.link`。`nav.unlink`。`name: 'ladder'` はまっすぐ、ほかは弧を描く。
- `nav.slide(position, x, z)`：床の上を (x, z) m 動かす。壁に沿ってすべり、縁から落ちない（`Character` を使わないプレイヤー向け）。
- `nearest(p, reach)`、`clear(a, b)`（まっすぐ歩けるか。低い壁の向こうは見えても false）、`random(random, {near, within})`。
- `new NavMeshHelper(nav)` を scene に足すと床が線で見える。変えた後は `update()`。体の大きさが違う者には、別の `NavMesh` を作る。

## 道（findPath）

長方形の間を A* で探し、角を最短で回る線に直す。着けない時は `complete: false` で、着ける一番近い所までの道。`links` は `points` の何番目で何を渡るか。

## 群衆（Crowd）

- `crowd.add(position, {speed, acceleration, radius, stop, look})`。読む物：`position`・`velocity`・`heading`・`state`（`idle` `waiting` `moving` `arrived`）・`complete`・`link`。
- 互いの速さを見て、当たらない一番近い速さを選ぶ（ORCA）。狭い所では出口に近い者が先。着いた者は、通りたい者に場所を空けて戻る。同じ所へ大勢が向かうと、周りに集まって `arrived` になる。
- `follow(target, distance)`：`position` を持つ物を追う。相手が動くと道を選び直す。
- `{body: true}`：プレイヤーのように自分で動く者。毎コマ `position` を入れると、ほかが避ける。`{steer: true}`：動かすのは別の物（`examples/js-character` の `Character` など）。毎コマ `position` を入れ、`agent.wish`（`{x, z}`、0〜1）をその入力にする。
- 1 回の `update` で探す量に上限がある（`new Crowd(nav, {searches})`）。残りは次のコマで `waiting`。同じ入力と秒数からは同じ結果。

## 確かめる

`node eng/verify-js-navigation.mjs`（最短の道・本当の壁までの間・重なり・作り直し・群衆）。見本 `src/Samples.ThreeJs/js/pages/chase`（見張り 9 人・通行人 160 人・開閉する門、`?floor=1` で床）。

## 無いもの

視界と音の判定、行動の選び方（巡回・追跡・攻撃はゲーム側で書く。見本に最小の形）、場所ごとの歩きにくさ、動く床の上の道、泳ぐ・飛ぶ、別 thread での作成、C#（`Engine.Three`）の入口。C# の `NavigationGraph` とは別の物。

## 少しずつ作る

`nav.addLater(...)`・`nav.removeLater(...)` は印だけを付け、`nav.work(ms)` が呼ばれるたびに約 `ms` だけ床を作る（終われば true）。道を選び直すのは、作り直した所を通る人と、行けずに待つ人（1 秒おき）だけ。`add`・`refresh`・`remove` は今まで通り、その場で作り、全員が選び直す。分割読み込み（`world.js`）が使う。
