# C# の ECS を three.js で描く（JS backend の ECS bridge v1、J5）

`EcsWorld` を Simulation の正本のままにして、three.js（Engine.Js の JS backend）で描くための道。

- C# 側：`src/Engine.Js.Ecs/EcsRenderBridge.cs`
- JS 側：`src/Engine.Js.Ecs/js/ecs.js`（出力では `js/engine/ecs.js`）
- 例：`src/Samples.ThreeJs/EcsSample.cs` と `js/ecs-entry.js`

## 一方向の規則

- bridge は ECS を読むだけ。読むのは、受け入れ済みの World（`Rebuild`）と、tick ごとの `EcsStepChangesResult`（`Apply`）。`Step` を呼ばず、World を書かず、乱数を引かない。
- bridge の表は ECS からいつでも作り直せる（`Rebuild(world)`）。bridge の中身は ECS の保存に入らない。
- JS は表示だけを受け持つ（カメラ、光、後処理、各 kind の見た目）。JS が ECS を書く道はない。
- JS から C# へは `request(name, ...ints)` の1本だけ。
  - 運ぶのは 32bit の整数（entity の id は `index` と `generation` の2つの整数）だけ。float は運ばない。
  - C# は次の tick の境目で `TakeRequests(tick, list)` で受け取り、ゲームの入力として記録する。
  - replay ではその記録を使い、JS は呼ばない。

## 時間の流れ

1. **tick**：ゲームが Step する（例：`MutableRigidSession.StepChanges()`、`EcsWorld.StepChanges(systems)`）。
2. **表**：`bridge.Apply(changes)`。
   - 前の tick の姿勢を残す。
   - 生成・破棄・component の変化を kind ごとの密な表へ入れる。
   - 消す時は末尾の行と入れ替える。
3. **補間**：毎フレーム `bridge.Write(alpha)`（alpha は 0〜1）。
   - 位置と大きさは線形、向きは短い方の nlerp。
   - その tick に生まれた entity は前＝今（原点から飛んでこない）。
4. **共有メモリ**：`Write` は three.js の `Matrix4.compose` と同じ列優先の float 4×4 を、kind ごとの配列へ書く。生成・破棄・行の移動は事件の ring へ書く。
5. **JS**：`ecs.update()` が事件を反映する。
   - InstancedMesh：`count` と、生きている行の `addUpdateRange` を設定する。
   - 個別の物体：行列を `matrix` へ写す。
6. **命令 → GPU**：three.js の `renderer.render` が WebGL2 の命令を書き、engine が記録して GPU へ送る（J3〜J4 と同じ）。

## 公開の入口（C#）

| 入口 | 中身 |
| --- | --- |
| `EcsRenderField(componentId, fieldId)` | Int64 の field 1つ |
| `EcsRenderPose(px, py, pz) { OrientationX..W, ScaleX..Z }` | 姿勢の field。値は Q32.32 の raw。<br>向きは4つ全部か無し（無ければ単位）。大きさは3つ全部か無し（無ければ 1）。<br>`WithUniformScale(f)`、既製品の `EcsRenderPose.Physics`（`EcsPhysicsSession` の pose。`MutableRigidSession` も同じ component を使う） |
| `EcsRenderKind.WhereField(kind, name, field, value, capacity)` | Int64 の field がその値の entity |
| `EcsRenderKind.WithComponent(kind, name, componentId, capacity)` | その component を持つ entity |
| `new EcsRenderBridge(schemas, pose, kinds, requests, eventCapacity, requestCapacity)` | 宣言を検査する（下の表）。共有の配列を pinned で確保する |
| `Rebuild(world)`、`Apply(changes)`、`Write(alpha)`、`TakeRequests(tick, list)` | 上の流れ |
| `Matrices(i)`、`Entities(i)`、`Counts`、`Events`、`Requests`、`Describe()` | JS へ渡す共有メモリ。host が external ArrayBuffer にして `globalThis.__ecs` に置く（例の `EcsSample.Expose`） |
| `LedgerBytes` | bridge が持つ pinned の byte 数。`Dispose` で 0 |
| `PoseOf(handle)`、`RowOf(handle)` | 確認用 |

## 公開の入口（JS、`js/engine/ecs.js`）

| 入口 | 中身 |
| --- | --- |
| `new EcsBridge()` | `globalThis.__ecs` を読む |
| `define(kind, {instanced: true, geometry, material, max?})` | `InstancedMesh` を返す（scene への追加はページが行う）。`instanceMatrix` は共有の配列そのもの。`frustumCulled = false` |
| `define(kind, {create(entity), parent, dispose?})` | 生成の事件で `create` を呼び、`matrixAutoUpdate = false`、`userData.entity = {index, generation}` にして `parent` へ加える。<br>破棄で `removeFromParent` と `dispose`（既定は、物体の下の geometry と material の dispose） |
| `update()` | 毎フレーム、render の前に呼ぶ |
| `entityOf(hit)` | raycast の当たり（InstancedMesh の `instanceId`、または物体）から entity の id を返す |
| `request(name, ...ints)` | C# へ整数を送る。C# が宣言していない名前、数の違い、整数でない値は、その場で名前を出して止まる |

## 宣言の検査と診断

すべて `EcsRenderBridgeException`。`Code` は下の表の名前で、文には entity や field の名前を入れる。

| Code | いつ |
| --- | --- |
| `ECS_BRIDGE_COMPONENT_UNKNOWN` | 宣言の component が schema にない |
| `ECS_BRIDGE_FIELD_UNKNOWN` | field が component にない |
| `ECS_BRIDGE_FIELD_KIND` | field が Int64 でない |
| `ECS_BRIDGE_POSE_ORIENTATION` | 向きが4つ揃っていない |
| `ECS_BRIDGE_POSE_SCALE` | 大きさが3つ揃っていない |
| `ECS_BRIDGE_POSE_COMPONENTS` | 姿勢が8つより多い component にまたがる |
| `ECS_BRIDGE_KIND_COUNT` | kind が 1〜32 個でない |
| `ECS_BRIDGE_KIND_NUMBER` | kind の番号が 0〜65535 でない |
| `ECS_BRIDGE_KIND_NAME` | kind の名前が英数字と `-_.` の 64 文字以内でない |
| `ECS_BRIDGE_CAPACITY` | capacity が範囲外 |
| `ECS_BRIDGE_KIND_DUPLICATE` | kind の番号か名前が重なる |
| `ECS_BRIDGE_KIND_OVERLAP` | 2つの宣言が同じ entity に当たりうる。許すのは「同じ field の違う値」だけ。component どうし、field と component の組は登録の時に止める |
| `ECS_BRIDGE_REQUEST_NAME` | request の名前の形が違う |
| `ECS_BRIDGE_REQUEST_ARGS` | request の整数の数が範囲外 |
| `ECS_BRIDGE_REQUEST_DUPLICATE` | request の名前が重なる |
| `ECS_BRIDGE_REQUEST_COUNT` | request の名前が多すぎる |
| `ECS_BRIDGE_RING` | ring の大きさが小さすぎる |

実行中に止まるのは次の場合。どれも、止まった後は `Rebuild` が要る（`ECS_BRIDGE_REBUILD_REQUIRED`）。

| Code | いつ |
| --- | --- |
| `ECS_BRIDGE_TICK` | tick を飛ばした（またはやり直した）変化が来た |
| `ECS_BRIDGE_LIFETIME` | handle が bridge の知る生きている entity でない |
| `ECS_BRIDGE_KIND_AMBIGUOUS` | 1つの entity が2つの kind に当たった |
| `ECS_BRIDGE_POSE_MISSING` | kind に当たるのに姿勢の component がない |
| `ECS_BRIDGE_KIND_FULL` | kind の capacity を超えた |
| `ECS_BRIDGE_ALPHA` | alpha が 0〜1 でない |
| `ECS_BRIDGE_REQUEST_OVERRUN` | 1 tick の間に request が ring を溢れた |
| `ECS_BRIDGE_REQUEST_FORM` | 読んだ request の形が壊れている |

## 共有メモリの形

- 行列：kind ごとに `capacity × 16` の float。行 r は `r*16`。生きている行は 0〜count−1。
- entity の表：kind ごとに `capacity × 2` の int（index、generation）。
- 数：kind ごとに int 1つ。
- 事件：int の ring。
  - 頭は `[書いた数, 容量, 0, 0]`。
  - 1件は6つの int：`[型, 表, 行, index, generation, aux]`。
  - 型は 1＝生成、2＝破棄、3＝移動（aux の行から、この行へ）、4＝全部消す。
  - JS が読む前に容量を超えると、JS は entity の表から作り直す（`resyncs`）。
- request：int の ring。
  - 頭は `[JS が書いた数, 容量, 1件の整数の最大, C# が読んだ数]`。
  - 1件は `[名前の番号, 数, 整数×8]`。

## 公開 C# の最小例（E1）

```csharp
// ゲームの World：pose（Q32.32）と look の component と、それを動かす system "orbit"（EcsSample.E1World）。
EcsWorld world = EcsSample.E1World();
var look = new EcsRenderField(LookId, LookKind);
using var bridge = new EcsRenderBridge(world.Schemas, pose,
    [EcsRenderKind.WhereField(0, "box", look, 0, 8),
     EcsRenderKind.WhereField(1, "ball", look, 1, 8)]);
bridge.Rebuild(world);
// host：SessionOptions.Globals = g => EcsSample.Expose(g, bridge)（共有の配列を globalThis.__ecs に置く）。
// tick（64 Hz）：
bridge.Apply(world.StepChanges(EcsSample.Orbit));
// フレーム：
bridge.Write(alpha);                                                  // 前の tick と今の tick の間
session.SubmitFrame(session.Js.CallFrame("frame", ms, frame), false); // ページが ecs.update() と renderer.render
```

```js
const ecs = new EcsBridge();
ecs.define(0, {parent: scene, create: () => new THREE.Mesh(new THREE.BoxGeometry(), new THREE.MeshStandardMaterial())});
scene.add(ecs.define(1, {instanced: true, geometry, material}));
globalThis.frame = (t, i, base) => { env.begin(base); ecs.update(); renderer.render(scene, camera); return env.endFrame(); };
```

## 黙って違う所・限り

- 個別の物体は、行列を `matrix` へ写す。親を持たせるのはページの責任（`parent` の下に置き、`parent` は単位の変換であること）。
- InstancedMesh は `frustumCulled = false`。raycast の前に `boundingSphere = null` にする（例はそうしている）。
- 補間の向きは nlerp で、slerp ではない。1 tick の回転が大きいと、間の角速度が一定でない。
- 大きさの補間は線形。負の大きさは扱わない。
- request の時刻は「次の tick の境目」。同じ tick の中で JS が送った順に記録する。
- `MutableRigidSession` の生成・破棄は `StepChanges` の `CreatedEntities`・`DestroyedEntities` から入る。tick を飛ばす読み方（missed step）はせず、`Rebuild` から始め直す。
