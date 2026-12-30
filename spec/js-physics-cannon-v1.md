# JS ゲームの物理：cannon-es の形で SoftStep を使う（J24・v1）

作業指示：[plans/js-physics-j24-workorder.md](../plans/js-physics-j24-workorder.md)。結果：`artifacts/js-physics/report.md`。

## 形

- page は `import * as CANNON from 'cannon-es'` と書く（`'engine/physics'` でも同じ）。engine が自分の module（`src/Engine.Js.Physics/js/cannon-es.js`）を出す。
  - import map が `cannon-es` を http(s)（CDN）へ向けていても、engine の module を出す。engine は network を使わない。
  - import map が game の中の file へ向けていれば、その file を読む（library を自分で持つ game）。
  - 起動の log：`[engine] 'cannon-es' -> engine physics (SoftStep, cannon-es shaped; spec js-physics-cannon-v1)`。page からは `CANNON.ENGINE_PHYSICS === 'softstep'`。
- 綴りと意味は cannon-es（0.20 系の公開 API）に合わせる。cannon-es の code は写していない（作業指示の禁止事項）。本物との数値の比較は未実施（下）。
- 計算は `world.step()` の中で、page の thread から同期で呼ぶ SoftStep（`SoftWorld`）。SoftStep の並列部分は engine の worker（`JobScheduler`、`--physics-threads N`、既定は論理 CPU の半分で 1〜8（J24c。以前は min(6, 論理 CPU − 1)）、1 なら worker なし）。
- C# と page は配列を共有する（`JSValue.CreateExternalArrayBuffer`、写しなし）：体ごとの状態（位置・回転・速度・角速度・眠り、float32）、前の tick の状態、命令と引数（float64）、接触の始まり・終わり。page の `Body` は普通の `Vec3`／`Quaternion` を持ち、step の後に値を写す。page が書き換えた値は、次の step の前に共有の状態と比べて見つけ、命令にして送る。
- SDK：`build/js.props` が全ての JS game（js-three・js-ecs・js-ecs-fast）に `Engine.Js.Physics`・`Engine.Physics.SoftStep`・`Engine.Numerics.Deterministic` を参照させ、`build/JsPhysics.g.cs`（module initializer で `JsPhysics.Enable()`）を compile に足す。`<EnginePhysics>false</EnginePhysics>` で外す。import しない page は何も変わらない（module の hook が 1 つ増えるだけ）。
- `--stats`／`--capture` の要約に `physics`（world ごとの体の数、tick 数、step と橋渡しの時間、tick の確保、事象の数、起きている体、hash）。

## 数値の規則（float64 と float32 の境）

- page の値は JS の数（float64）。SoftStep は float32 で、機械と thread 数によらず同じ bit を出す（[SoftStep](../eng/binary-sdk/docs/softstep.md)）。
- page から C# へ：全ての値は C# の `(float)double`（最近接偶数への丸め）で float32 にする。回転は page で正規化（float64）してから送る。
- C# から page へ：step の後の状態は float32 の値（double で正確に表せる）。`body.position` などはその値になる。
- 変化の検出は「page の値 ≠ 共有の float32 の値」。step の後に page が何も書かなければ、命令は出ない。page が書いた値は送った後、丸めた float32 の値に置き換わる。
- 減衰（`linearDamping`・`angularDamping`）は cannon-es と同じ `v *= (1 − d)^dt` を、`Math.fround(Math.pow(1 − d, dt))` の係数として tick ごとに掛ける（V8 の `Math.pow`）。
- 同じ入力（同じ page、同じ tick 数、同じ入力の順）なら、同じ hash（`CANNON.engineInfo(world).hash`、体ごとに 14 個の float の FNV-1a）になる。`--capture`／`--self-test` では `fixedStep()` が呼ぶたびに 1 step 進む（実時間の積算はしない）。
- page 自身の計算（`Vec3`、`Quaternion` の演算）は float64 のまま。SoftStep の決定性の規則は page の JS には掛からない。

## 使える物

removeBody の次の step で、[cannon-es の通知処理](https://github.com/pmndrs/cannon-es/blob/master/src/world/World.ts)に合わせて endContact の退場側は undefined になる。同じ格納位置に入った別の体には終了を送らない。
初回の ray では刻みを固定しない。姿勢を問い合わせても、次の step に送る速度と角速度を保つ。

- `World`：`gravity`（step の間に変えてよい）、`allowSleep`、`step(dt, timeSinceLastCalled, maxSubSteps)`（積算と補間 `interpolatedPosition`／`interpolatedQuaternion`）、`fixedStep(dt, maxSubSteps)`、`addBody`／`removeBody`（step の event の中でもよい）、`getBodyById`、`addContactMaterial`／`removeContactMaterial`／`getContactMaterial`、`defaultContactMaterial`、`raycastClosest`／`raycastAny`／`raycastAll`／`rayTest`、`clearForces`、`time`・`stepnumber`・`hasActiveBodies`、event `preStep`・`postStep`・`addBody`・`removeBody`・`beginContact`・`endContact`・`beginShapeContact`・`endShapeContact`。
- `Body`：`mass`（0 で STATIC）、`type`（DYNAMIC・STATIC・KINEMATIC）、`position`・`quaternion`・`velocity`・`angularVelocity` の読み書き、`material`、`linearDamping`・`angularDamping`、`fixedRotation`（`angularFactor` (0,0,0) も同じ）、`allowSleep`・`sleepSpeedLimit`・`sleepTimeLimit`・`sleepState`・`wakeUp()`、`applyForce`・`applyLocalForce`・`applyTorque`・`applyImpulse`・`applyLocalImpulse`、`pointToWorldFrame` など座標の変換、`getVelocityAtWorldPoint`、`updateMassProperties`、`aabb`／`updateAABB`、`preStep`／`postStep`、event `collide`（`{body, contact}`、`contact.getImpactVelocityAlongNormal()`・`ni`・`ri`・`rj`）・`sleep`・`wakeup`。
- 衝突の filter と trigger（J24b）：`collisionFilterGroup`・`collisionFilterMask`（int32、両方向の bit の AND、平面の体にも）、`isTrigger`・`collisionResponse = false`・形の `collisionResponse = false`（重なりで `collide`・`beginContact`・`endContact` が出て、押し返さない）。後から変えた値は次の step から効く。ray の `checkCollisionResponse`（既定 true）は反応の無い体を飛ばす。
- 形：`Box(halfExtents)`（0.005〜100 m）、`Sphere(radius)`（0.01〜100 m）、`Cylinder(radiusTop, radiusBottom, height, numSegments)`（J24b、local の Y 軸、半径・高さの半分 0.005〜100 m、3〜32 角、半径が違えば錐台）、`Plane`（静的な体だけ、local の +Z が法線）、`ConvexPolyhedron({vertices, faces})`（J24c、下の「凸多面体」）、`Trimesh(vertices, indices)`・`Heightfield(data, {elementSize})`（J24d、静的な体だけ、下の「メッシュ」）。`Cylinder` は `ConvexPolyhedron` の子（`vertices`・`faces`・`faceNormals`、`volume()`、`calculateLocalInertia`）。
- 凸多面体（J24c）：`new CANNON.ConvexPolyhedron({vertices, faces})`。`vertices` は `Vec3` の配列、`faces` は頂点番号の配列の配列（外から見て反時計回り。cannon-es と同じ）。作った時に engine が検査し、問題の名前で止まる（`SOFT_CONVEX_<名前>: ...`、次の表）。1 つの形を何個の体に使ってもよい（engine の形は 1 つ）。`faceNormals`（外向き）、`uniqueEdges`、`boundingSphereRadius`、`volume()`、`calculateLocalInertia`、`computeWorldVertices`・`computeWorldFaceNormals`・`calculateWorldAABB`・`computeLocalAABB`・`getAveragePointLocal`・`pointIsInside` が使える。箱・球・円柱・平面・凸多面体のどれとも当たり、ray も当たる。three.js の `ConvexGeometry` のような三角形の列は、同じ位置の角を 1 つの頂点にまとめて渡せばよい（同じ平面の三角形は engine が 1 つの面にまとめる）。

| 符号 | 何 | 理由 |
|---|---|---|
| `SOFT_CONVEX_VERTEX_COUNT` | 頂点が 4〜64 個でない | 接触点の印（feature id）に頂点の番号を 1 byte で持ち、組ごとの写しを stack に置くため。1 組の仕事の量（面×面・辺×辺）もこれで抑える。もっと細かい形は頂点を減らす（見た目の mesh と当たりの形を分ける） |
| `SOFT_CONVEX_FACE_COUNT` | 面が 4〜124 個でない | 64 頂点の閉じた多面体の面は最大 124（三角形だけの時） |
| `SOFT_CONVEX_FACE` | 3 点未満の面、無い頂点の番号、同じ頂点が 2 回、`Vec3` でない頂点、整数でない番号 | |
| `SOFT_CONVEX_NOT_CLOSED` | どの辺も 2 つの面に逆向きで 1 回ずつ、になっていない（穴、向きの混ざった面） | 体積・重心・慣性と、内外の判定が閉じた形を要るため |
| `SOFT_CONVEX_WINDING` | 全体が時計回り（法線が内向き） | cannon-es の約束と逆。黙って裏返さない |
| `SOFT_CONVEX_NOT_PLANAR` | 面の頂点が 1 つの平面に無い（許す差は最大寸法の 2e-4） | 面の平面で接触点を切るため |
| `SOFT_CONVEX_NOT_CONVEX` | 面の平面の外に頂点がある（同じ許す差） | 凹んだ形は当たりを求められない（凹んだ物は凸な部分に分けて、1 つの体の複数の形にする） |
| `SOFT_CONVEX_DEGENERATE` | 面積の無い面、体積の無い形 | |
| `SOFT_SHAPE_RANGE`・`SOFT_INPUT_NOT_FINITE` | 重心からの各軸の半分の大きさが 0.005〜100 m の外、有限でない値 | 箱・円柱と同じ範囲 |
- `Material`（`friction`・`restitution`、既定 −1）、`ContactMaterial`（`friction`・`restitution`）。組の値の決め方は cannon-es と同じ：両方の material に値（0 以上）があればその積、無ければ 2 つの `ContactMaterial`、それも無ければ `world.defaultContactMaterial`（friction 0.3、restitution 0）。値を後から変えてもよい（次の step から）。
- 数学：`Vec3`、`Quaternion`（`setFromEuler` は 6 つの順、`toEuler` は YZX）、`Mat3`（最小限）、`AABB`。`Ray`／`RaycastResult`、`RAY_MODES`、`BODY_TYPES`、`BODY_SLEEP_STATES`、`SHAPE_TYPES`、`EventTarget`。
- `NaiveBroadphase`・`SAPBroadphase`・`GridBroadphase`・`GSSolver`・`SplitSolver` は作れるが何もしない（下の違い 9）。
- メッシュ（J24d）：`new CANNON.Trimesh(vertices, indices)`（数の平らな配列、cannon-es と同じ）と `new CANNON.Heightfield(data, {elementSize})`（`data[x][y]` が local の (x·elementSize, y·elementSize) の高さ、表は local の +z。地面にするには体を x 軸の周りに −90° 回す。cannon-es と同じ）。質量 0（`Body.STATIC`）の体にだけ付けられる。作った時に engine が検査し、名前で止まる（`SOFT_MESH_VERTEX_COUNT`：頂点 3〜262,144・高さの場は 1 辺 2〜4,096 点、`SOFT_MESH_TRIANGLE_COUNT`：三角形 1〜262,144、`SOFT_MESH_INDEX`、`SOFT_MESH_DEGENERATE`：面積のある三角形が無い、`SOFT_SHAPE_RANGE`：座標 ±100,000 m の外・要素の大きさ 0.005〜100 m の外、`SOFT_INPUT_NOT_FINITE`。上限の理由は spec/physics-softstep-world-v1.md §18）。world 全体の三角形は 1,048,576、メッシュは 1,024 個まで（足す時に `SOFT_MESH_TRIANGLE_COUNT`・`SOFT_MESH_COUNT`）。箱・球・円柱・凸多面体の全てと当たり、ray も当たる。三角形の継ぎ目（平ら・へこんだ所）を滑る体は引っかからない。`Trimesh` の `setScale`・`getTrianglesInAABB`・`getVertex`・`getNormal`・`computeNormal`・`createTorus`・`calculateWorldAABB` など、`Heightfield` の `getHeightAt`・`getIndexOfPosition`・`getRectMinMax`・`setHeightValueAtIndex`・`update`・`updateMinValue/MaxValue` が使える。`setScale`・`setHeightValueAtIndex` の後は次の step（か ray）で engine の形を作り直し、体を足し直す（載っていた体は起きる）。three.js の `BufferGeometry` は `new CANNON.Trimesh(geometry.attributes.position.array, geometry.index.array)` で渡せる（index の無い geometry は `indices` に 0,1,2,… を渡す。同じ位置の頂点は engine がつなぐ）。
- 拘束（J24d 段 3、SoftStep の joint）：`PointToPointConstraint(a, pivotA, b, pivotB, maxForce)`、`HingeConstraint(a, b, {pivotA, axisA, pivotB, axisB, maxForce, collideConnected})`（`enableMotor`・`disableMotor`・`setMotorSpeed`・`setMotorMaxForce`、`motorEquation`）、`DistanceConstraint(a, b, distance, maxForce)`（既定の距離は今の位置の距離）、`LockConstraint(a, b, {maxForce, collideConnected})`、`world.addConstraint`／`removeConstraint`、`enable`／`disable`、`collideConnected`、`equations[i].maxForce`・`minForce`・`enabled`（書く）と `multiplier`（前の tick のその行の力、読む）。pivot・軸・距離・力・motor は step の間に変えてよい（次の tick に送る）。`Spring(a, b, {restLength, stiffness, damping, localAnchorA/B, worldAnchorA/B})` は拘束ではなく、page が呼ぶ `applyForce()` が 2 体に力を掛ける（cannon-es と同じ使い方：`postStep` などで毎 step 呼ぶ）。
- 1 つの体に複数の形：`body.addShape(shape, offset, orientation)`（球・箱・円柱・凸多面体、1 体に 1,024 個まで）。体の位置が重心（形をずらして重心を決める。cannon-es と同じ）、慣性は全ての形を包む箱の値（cannon-es と同じ）。形ごとの `material` と `collisionResponse = false`（その形だけ知らせる）が効く。`contact.si`・`sj`、`beginShapeContact` の `shapeA`・`shapeB`、ray の `result.shape` はその形。1 つの形の offset・向きも同じ。平面・メッシュは 1 つだけなら offset・向きを付けられる。
- `ConeTwistConstraint(a, b, {pivotA, axisA, pivotB, axisB, angle, twistAngle, maxForce, collideConnected})`：点の拘束に、軸の開き `angle` とねじれ `twistAngle` の限界を足した物。`constraint.angle`・`twistAngle`（または `coneEquation.angle`・`twistEquation.maxAngle`）は後から変えてよい。
- `RaycastVehicle({chassisBody, indexRightAxis, indexForwardAxis, indexUpAxis})`・`WheelInfo`・`Transform`：車輪が光線の車。`addWheel`・`setSteeringValue`・`applyEngineForce`・`setBrake`・`addToWorld`・`removeFromWorld`・`updateWheelTransform`・`wheelInfos[i].worldTransform` など、cannon-es の見本の書き方のまま。計算は Bullet の `btRaycastVehicle` の形。1 つの world の全ての車の光線は、1 step に 1 回の呼び出しでまとめて調べる。
- `RigidVehicle({chassisBody})`：車輪も体の車（`HingeConstraint` でつなぐ）。`addWheel({body, position, axis})`・`setSteeringValue`・`setWheelForce`・`setMotorSpeed`・`disableMotor`・`getWheelSpeed`。
- 見本 `pages/drive`（丘を走る車、椅子と机、看板、荷車）、試験 `eng/verify-js-vehicle.mjs <product>`。
- engine だけの物：`CANNON.engineInfo(world)` → `{hash, stepMs, threads, describe}`。`CANNON.engineProfile(world, true)`（J24c）の後は `jsMs` も付く：page の thread が `world.step` の中で使った時間の部分ごとの合計（ms）。flush（preStep と page の変更の命令化、新しい体の追加を含む）、tick（native の step と状態の書き戻し）、read（状態を体へ）、events（接触の event、clearForces、postStep）、add（native への追加、flush の内数）、interpolate（frame の時間を渡した step の補間）。時計の呼び出しが確保するので既定は切る。

## 止まる所（`JS_PHYSICS_UNSUPPORTED_<名前>: ...`、使った所で例外）

| 名前 | 何 |
|---|---|
| `PARTICLE`・`SHAPE` | 箱・球・円柱・凸多面体・平面・三角形メッシュ・高さの場以外の形（constructor で止まる） |
| `DYNAMIC_MESH`・`MESH_TRIGGER` | 質量のある体・KINEMATIC の体の `Trimesh`・`Heightfield`、trigger のメッシュ（step の時。J24d） |
| `MESH_INTERNAL`・`HEIGHTFIELD_IMAGE` | cannon-es 内部の当たりの関数（`getConvexTrianglePillar`・`getTriangle`・`getLocalVertex` など）、`setHeightsFromImage`（page で画像を読んで `data` にする） |
| `CONVEX_INTERNAL`・`CONVEX_CHANGE` | `ConvexPolyhedron` の cannon-es 内部の当たりの関数（`clipAgainstHull`・`findSeparatingAxis` など）、作った後の `transformAllPoints`（engine の形は作った時の頂点のまま） |
| `CONE`・`CYLINDER_SEGMENTS` | 半径が 0.005 m 未満の `Cylinder`（円錐）、`numSegments` が 3〜32 以外（step の時） |
| `DYNAMIC_PLANE`・`NO_SHAPE` | 質量のある平面、形の無い体（step の時） |
| `CONSTRAINT` | `new Constraint()`（自分の式の拘束）、拘束でない物の `world.addConstraint`（J24d） |
| `EQUATION` | 式の `stiffness`・`relaxation`・`setSpookParams`（SoftStep の joint の硬さは 1 つ）、1 つの拘束の行で `maxForce` が違う・`minForce` が `-maxForce` でない・`enabled` が混ざる（joint の力の上限は 1 つ。step の時。J24d） |
| `SPH_SYSTEM` | 流体 |
| `COMPOUND_SHAPE` | 複数の形の体の中の `Plane`・`Trimesh`・`Heightfield`（step の時。別の静的な体にする） |
| `VEHICLE_WORLD` | 体を world に入れる前の `vehicle.updateVehicle` |
| `SHAPE_COLLISION_FILTER` | 形の `collisionFilterGroup/Mask` を既定から変えた（1 つの体の filter は 1 つ。体に設定する） |
| `LINEAR_FACTOR`・`ANGULAR_FACTOR` | (1,1,1) 以外の linearFactor、(1,1,1)・(0,0,0) 以外の angularFactor |
| `BODY_SLEEP`・`BODY_INTEGRATE` | `body.sleep()`（島ごとに自分で眠る）、`body.integrate()` |
| `TIME_STEP`・`TIME_STEP_CHANGE`・`ALLOW_SLEEP_CHANGE` | 1/n 秒（n = 1〜1024）でない固定の時間、最初の step の後の固定の時間・`allowSleep` の変更 |
| `MATERIAL_COUNT` | 1 つの world に 64 個以上の material |
| `EULER_ORDER` | `toEuler` の YZX 以外 |
| `EQUATION`・`FRICTION_EQUATION`・`NARROWPHASE`・`COLLISION_MATRIX`・`POOL` ほか | cannon-es の内部の部品 |

SoftStep 自身の範囲外の値（大きすぎる箱、無限大など）は SoftStep の符号（`SOFT_SHAPE_RANGE` など）で止まる。
`JS_PHYSICS_NOT_ENABLED`：C# 側で `JsPhysics.Enable()` していない game（SDK の game は js.props がする）。

## 黙って違う所

1. **解き方が違う。** SoftStep は Box2D v3 の形の soft step（4 substep）。cannon-es の Gauss-Seidel と同じ場面でも軌跡は違う。`solver.iterations`、`contactEquationStiffness`・`Relaxation`、`frictionEquation*` は使わない。
2. **tick の速さは最初の step で決まる。** `round(1/dt)` Hz。`step(delta)`（第 2 引数なし）で毎回違う時間を渡すと、その時間を積算して固定の tick で進める（最初に一度 `JS_PHYSICS_VARIABLE_STEP` の警告）。
3. **眠りは島ごと。** 速さの閾値と時間は world に 1 つ（最初の動的な体の `sleepSpeedLimit`・`sleepTimeLimit`、既定 0.1 m/s・1 s）。`sleepy` の event は出ない。`allowSleep = false` の体は毎 tick 起こす（その体の島も起きたまま）。
4. **減衰は SoftStep の step の前に速度へ掛ける**（cannon-es は積分の中）。差は 1 tick 分の順序だけ。既定 0.01 の意味も cannon-es と同じ（速さが毎秒 0.99 倍）で、転がる球は約 230 s で眠りの速さに届いて眠る（J24c で確認。SoftStep の C# の既定は減衰 0 のままで、cannon-es の形の入口だけが与える。理由は spec/physics-softstep-world-v1.md §13.1）。転がり抵抗は cannon-es に無いので使わない。
5. **接触の始まり・終わりは「法線の力が正の点がある組」**で決める（cannon-es は narrowphase の重なり）。静かに載っているだけの組は、ある tick に力が 0 になると終わり・始まりが出ることがある。`collide` は始まりの tick に 1 回（両方の体に）。順は組の id の順で、毎回同じ。
6. **`contact` は始まりの時の 1 点**（法線は bi→bj、点は解いた manifold の最初の点、衝突速度は step の前の速度）。`world.contacts`・`frictionEquations` は空。
7. **ray は全ての体と平面を調べる**（broadphase なし）。形の中から出る ray は当たらない。平面は表からだけ。`ANY` も最も近い当たりを返す。`hitFaceIndex` は −1。
8. **静的な体を動かすと瞬間移動**（触れていた体に速度は伝わらない、触れていた島は起きる）。cannon-es の静的な体の移動と同じだが、内部では体を作り直す。
9. **broadphase・solver の object は飾り。** 設定しても何も変わらない。
10. **体の型・質量・形・material を変えると、内部で体を作り直す。** 接触は切れ、次の tick に始まりがもう一度出ることがある。
11. **慣性は SoftStep が形と質量から計算する。** `body.inertia`・`invInertia` は page での表示用で、書き換えても効かない。
12. **重力の変更は眠っている体を起こさない。**
13. **friction は 0〜10、restitution は 0〜1 に丸める。**
14. **`Quaternion.vmult` などの計算は float64 だが、step の後の値は float32**（上の数値の規則）。
15. **KINEMATIC の体は静的な体・他の KINEMATIC の体・平面と接触しない**（重なっても止まらないのは cannon-es と同じ。この組の `collide`・`beginContact` は出さない）。速度が 0 の tick は静的な体と同じに扱う（眠っている体を起こさない）。動き出すと、触れている眠った体を起こして押す。力・impulse・減衰・眠りは掛からない。KINEMATIC の `Plane` は `DYNAMIC_PLANE` で止まる。SoftStep の保存の版は変えていないので、KINEMATIC の体を含む保存は前の SoftStep では読めない（`SOFT_SAVE_INVALID`）。
16. **trigger（`isTrigger`・`collisionResponse = false`）の「触れている」は、tick の始めに形が重なっている（距離 0 以下）こと**（ふつうの組の 5 と違い、力は見ない）。`contact` の点と法線はその重なりの物。重なると眠っている体を起こす（SoftStep のふつうの接触と同じ。cannon-es は相手が眠りの速さの √2 倍より速い時だけ）。眠った体が静的な trigger の中で眠ると触れたまま（眠っている間 `endContact` は出ない）。静的・KINEMATIC の trigger は静的な体・KINEMATIC の体・平面とは触れない（cannon-es は KINEMATIC と静的の組でも重なりの event を出す）。
17. **filter は SoftStep の broadphase で弾く**（接触を作らない、`collide` も出ない）。形の filter は止まる（上の表）。体の filter・trigger の印を変えると、その体の島を起こす（静的・KINEMATIC の体は箱の届く眠った島、平面は裏に届く眠った島）。filter や trigger を使った world の保存は PHYSOFT2（前の SoftStep では読めない）。使わない world は今までと同じ PHYSOFT1。
18. **`Cylinder` は角柱のまま当たる**（cannon-es と同じく `numSegments` 角の凸多面体。転がると角で揺れる）。頂点の向きは THREE.CylinderGeometry と同じ（環の k 番目が (r sin(2πk/N), ±h/2, r cos(2πk/N))）で、cannon-es の頂点・面の順と違うことがある。慣性は角柱そのものの値（cannon-es の凸多面体は包む箱の値）。錐台でも体の位置は高さの真ん中（重心ではない。cannon-es と同じ）。
19. **凸多面体の質量の性質は形そのもの**（J24c）。体積・重心・慣性は均一な密度の立体の値（cannon-es の `volume()` は包む球、`calculateLocalInertia` は包む箱の値）。`body.inertia` は慣性の対角だけを見せるが、engine は傾いた形の積（off-diagonal）も使う（`applyImpulse` も）。
20. **凸多面体の体の位置は頂点の原点、回るのは重心の周り**（J24c）。cannon-es は頂点の原点の周りに回る（重心が原点に無い形は不自然に回る）。`body.velocity` は重心の速度で、重心が原点に無い形が回ると `body.position` は `velocity` だけでは動かない（原点が重心の周りを回る）。`getVelocityAtWorldPoint`・`applyForce`・`applyImpulse` の点は `body.position` から測り、腕は重心から取る。
21. **凸多面体は engine の中で整える**（J24c）。同じ平面の面は 1 つにまとめ、どの面にも無い頂点は捨てる（当たりと ray の形。page の `vertices`・`faces`・`faceNormals` は渡したまま）。作った後に `vertices`・`faces` を書き換えても engine の形は変わらない（`transformAllPoints` は止まる）。`uniqueEdges` は page 側で辺の向きを重複なく並べた物で、engine の辺の数とは違うことがある。
22. **メッシュの三角形は厚みのある立体**（J24d）。`Trimesh` の三角形は、体の中心と反対の側に厚さ 0.1 m の板（両面で当たる。cannon-es の Trimesh は面の向きに関係なく三角形に当たる）。0.1 m より速く 1 tick で抜ける物は抜ける。`Heightfield` の三角形は最も低い点の 1 m（要素の大きさ以上）下までの柱（cannon-es は `minValue` までの柱）。高さの場の下から来た物は上へ押し出される。
23. **継ぎ目で引っかからないように、辺・頂点の接触は向きを選ぶ**（J24d）。2 枚の三角形が平ら・へこんで出会う辺では、辺に当たっても三角形の面の法線で押す。向こうへ折れる凸の辺と外の辺だけが辺の法線で押す。cannon-es は三角形ごとに独立に当てる（継ぎ目で跳ねることがある）。
24. **メッシュの形は engine の中で整える**（J24d）。面積の無い三角形は捨てる（全部なら `SOFT_MESH_DEGENERATE`）。同じ座標の頂点は 1 つとして隣をつなぐ。`Trimesh` の `indices` は Int32Array（cannon-es は Int16Array で 32,767 を超える番号は壊れる）。`Trimesh` の `normals` は三角形ごとの面の法線（cannon-es と同じ）だが、engine は向きを使わない（両面）。`aabb`・`boundingSphereRadius`・`volume()` は page での表示用。
25. **メッシュへの ray は 1 つのメッシュに 1 点**（最も近い三角形）。`Trimesh` は両面、`Heightfield` は上からだけ（cannon-es は `skipBackfaces` に従う）。`hitFaceIndex` は −1。
26. **メッシュを動かす・形を変えると、内部で作り直す**（静的な体の移動と同じ）。触れていた島は起きる。`collide`・`beginContact` の相手はメッシュの体で、メッシュ 1 つにつき 1 組（三角形ごとではない）。
27. **メッシュのある world の保存は PHYSOFT4**（前の SoftStep では読めない）。メッシュの無い world は今までと同じ byte。
28. **本物の cannon-es 0.20.0 と乗り物・`ConeTwistConstraint` を比べた**（2026-12-27、同じ場面を Node と engine で各 40〜300 歩、結果だけを比較）。平地の停車・直進・曲がる・後退は、位置と速さがほぼ 1% 以内。急な全力ブレーキ、起伏、車体が地面や物に触れる場面は軌跡が離れる。ほかの形・拘束の数値の比較はまだ。
29. **拘束の硬さの作りが違う**（J24d）。SoftStep の joint は soft step の行（hertz は substep の速さの 1/4、減衰比 5）で、cannon-es の SPOOK の式（stiffness・relaxation）ではない。強い衝突の瞬間は cannon-es より少し伸びる（Lock の 2 体が 3 m 落ちて角で着地した時の最大の誤差 0.9 cm、止まった後 0.1 mm 以下）。
30. **maxForce は substep ごとの impulse の上限**（±maxForce·h、h は substep の時間）。1 つの joint の全ての行で同じ（違えば `EQUATION` で止まる）。motor の行は `motorEquation.maxForce` で別。
31. **`equations[i].multiplier` は前の tick の値**（engine が行の impulse を substep の時間で割った力）。行の向きは engine の物：点の 3 行は world の x・y・z（B に掛かる力）、`HingeConstraint` の角の 2 行は軸に直交する 2 つの向き（cannon-es と軸の選び方が違う）、`LockConstraint` の角の 3 行は world の x・y・z、`DistanceConstraint` は 2 体を離す向きが正。
32. **`DistanceConstraint` は重心の距離**。凸多面体の体（重心が `position` から離れている）では、cannon-es の `position` どうしの距離と違う。
33. **world から外した体の拘束は効かない**。`removeBody` で engine の joint は消え、拘束は `world.constraints` に残る。体を `addBody` で戻すと、次の step で joint を作り直す（累積の力は 0 から）。体を足し直す変更（形・質量・material の class を変える、平面・メッシュを動かす）でも joint は作り直す。
34. **`Spring` の力は次の tick に掛かる**。`applyForce()` は体の `force`・`torque` に足すだけで、engine へは次の step の始めに送る（`postStep` で呼べば次の tick、cannon-es と同じ）。計算は page の float64。
35. **拘束の 2 体は同じ島として眠り、起きる**（動的な体どうし。静的・kinematic の体とはつながない）。
36. **接触の event は体の組ごと**。複数の形の体どうしが何か所で触れても `beginShapeContact` は 1 回で、形は最初に触れた組の物（cannon-es は形の組ごと）。
37. **凸多面体を複数の形の 1 つにすると、体の位置の周りに回る**（1 つだけの時は 20 のとおり自分の重心の周り）。
38. **`body.shapeOffsets`・`shapeOrientations` の直接の書き換え**は、複数の形の体とずれた形の体では次の step で効く。形が 1 つでずれの無い体では、`body.updateMassProperties()` を呼ぶと効く。
39. **`ConeTwistConstraint` のねじれの 0** は、2 つの軸の接線（`Vec3.tangents`）が合う向き。`axisA` と `axisB` が違う時、接線の選び方が cannon-es と違うことがある。
40. **車の力は次の step の力として掛かる**（cannon-es は速さに直接足す。1 step の結果は同じで、途中の substep に分かれる）。重力の分を先に打ち消すので、ブレーキを掛けた車や横向きの車は坂で滑り出さない（cannon-es は少しずつ滑る）。ブレーキの力は接地した車輪で分ける。
41. **止めた車は眠る**（`allowSleep` の world）。エンジンの力・ハンドル・車輪の下の地面が変わると起きる。cannon-es の車は眠らない。
42. **`RigidVehicle.setSteeringValue` は車軸を体の y 軸の周りに回す**（どの向きの軸でも同じ。cannon-es は軸が z の時の式）。
43. **坂に止めた車は動かない**。cannon-es はブレーキを掛けても少しずつ滑る（11° の坂で毎秒 約 0.25 m）。
44. **`ConeTwistConstraint` の角度 0** はほぼたわまない（同じ力で 0.05°以下、cannon-es は約 5°）。
45. **`RigidVehicle.setMotorSpeed(値, 車輪)`** は engine ではその速さで回す。cannon-es 0.20.0 は値を使わず車輪を止める（ブラウザ版はこちら）。両方で同じに動く書き方は `setWheelForce`、または `vehicle.constraints[i].enableMotor()` と `setMotorSpeed(値)`。
46. **回した地面への ray**。cannon-es は、`new Body({mass: 0, shape: new Plane()})` の後で `quaternion` を回すと、地面の範囲が古いままで、ray（`RaycastVehicle` の車輪も）が地面の半分に当たらない。engine は当たる。ブラウザ版のために `body.aabbNeedsUpdate = true` を足すか、`quaternion` を option で渡すか、`addShape` で足す。
47. **複数の形の体の慣性**は体の向きによらない。cannon-es は `updateMassProperties()` の時の向きの、世界の軸に沿う箱から計算する。
48. **`equationX`・`equationY`・`equationZ`**（点の拘束）は無い。`equations[0]`〜`[2]` を使う。

## SoftStep に足した入口（J24）

古い solver は変えていない。足した物は、使わない world では今までと同じ計算になる（S4 の 16 場面・E2 の hash が全 tick 同じ）。

- `SetPairMaterials`（material の組の friction・restitution の表、64 class）、`SetPose`（瞬間移動）、`SetGravity`、`AddPlane`／`RemovePlane`（作った後の平面）、`ScaleVelocities`（減衰）、`CopyTouchingPairs`（触れている組）、`Raycast`、`SoftBodyDefinition.FixedRotation`・`MaterialClass`。表のある world は保存しない（`SOFT_SAVE_PAIR_MATERIALS`）。
- `SoftBodyDefinition.IsKinematic`：質量は無限、自分の速度だけで動く（重力・力・接触の反作用なし）、眠らない。`SetVelocity`・`SetPose` で動かす。動く tick は動的な体を押し、触れている眠った島を起こす。静的な体・他の kinematic の体・平面とは接触しない。速度 0 の tick は静的な体と同じに扱う。内部では `Static` の列の値 2 で、tick の中の `Kin` の印（動いている kinematic）が、姿勢の積分・箱の更新・眠った体との組の 3 か所だけで静的な体との違いになる。

## SoftStep に足した入口（J24b）

- `SoftBodyDefinition.FilterGroup`・`FilterMask`（既定 1・全 bit）・`IsSensor`、`SoftPlane` にも同じ 3 つ。`SetCollision(id, group, mask, sensor)`／`GetCollision(id)`（体と平面、次の tick から、変わった時は届く眠った島を起こす）。
- filter は broadphase（sweep と平面の検査）で `(groupA & maskB) != 0 && (groupB & maskA) != 0` の組だけを残す。眠った組を持ち越す所でも同じ検査をする。
- sensor の組は narrowphase で margin 0 の重なりだけを求め、点を「HasAnchor 2」の記憶点（AnchorA = 点、AnchorB = 法線、impulse 0）として残す。manifold の点は 0 なので、解かれず、島にも入らず、tick の途中の更新もしない。重なりは眠った側を起こす。`CopyTouchingPairs` はこの組を触れている組として返す。
- 保存：filter・sensor を使う world は magic `PHYSOFT2`（平面・体の記録の後ろに group・mask・sensor の 9 byte、記憶点の HasAnchor は 0〜2）。使わない world は前と同じ `PHYSOFT1` の byte。`PHYSOFT1` を読むと filter は既定、sensor なし。

- 円柱（J24b）：`SoftShapeKind.Cylinder`（HalfExtents = 上の半径・高さの半分・下の半径、`SoftBodyDefinition.Segments` 3〜32、`SoftBodyDefinition.Cylinder(...)`）。円柱専用の解析形（support 関数と GJK）ではなく、一般の凸多面体（頂点・面・辺の向き）として当たる：cannon-es の `Cylinder` が角柱の `ConvexPolyhedron` なので同じ形・同じ転がり方になり、箱も同じ hull として扱え、後で `ConvexPolyhedron` を足す土台になるため。組は面の法線と辺の外積での分離軸、基準面の横の面で入射面を切って 4 点へ減らす（箱と箱は前の code のまま）。円柱と球は面・辺への最も近い点、平面とは頂点。点を減らす時、深さ・面積がほぼ同じ候補は番号の小さい方を残す（環の点が丸めで毎 tick 入れ替わると warm start が切れるため）。慣性は角柱の閉じた式（上下の半径の一次の補間）。保存は PHYSOFT2（体の記録の後ろに角の数）。ray も当たる。

## SoftStep に足した入口（J24c）

- 凸多面体：`SoftConvexShape.Create(vertices, faces)`（上の検査、同じ平面の面をまとめる、体積・重心・慣性の tensor）、`SoftShapeKind.Convex`、`SoftBodyDefinition.ConvexHull(id, shape, mass, material)`（`Convex` に形）。SoftStep の体の位置は重心、向きは入力の座標の向き。慣性は tensor 全体（列 `InvIx/Iy/Iz` には密度の逆数を入れ、world の逆慣性は回した tensor）。当たりは円柱と同じ hull の組（面の法線での分離軸、辺は Gauss map で Minkowski 差の面になる組だけを調べる。球とは最も近い点、平面とは頂点）。保存は形がある時だけ `PHYSOFT3`（平面の後ろに形の表：頂点・面を渡したまま、体の記録の後ろに形の番号）。読む時に同じ検査で形を作り直す。形の無い world は前と同じ `PHYSOFT1`／`PHYSOFT2` の byte。

## SoftStep に足した入口（J24d）

- 静的な三角形メッシュと高さの場：`SoftMeshShape.CreateTrimesh`・`CreateHeightfield`、`SoftMesh`、`SoftWorld.AddMesh`／`RemoveMesh`。三角形を厚みのある凸の立体として一般の凸の組で当て、内側の辺は面の法線で押す。保存は `PHYSOFT4`。詳しくは spec/physics-softstep-world-v1.md §18。
- 凸多面体・円柱の山が眠らない不具合を直した（spec/physics-softstep-world-v1.md §17）。
- joint（段 3）：`SoftJoint`（Point・Hinge・Distance・Lock、motor、maxForce、collideConnected）、`AddJoint`／`SetJoint`／`RemoveJoint`／`GetJointForce`、保存 `PHYSOFT5`（spec/physics-softstep-world-v1.md §19）。JS の入口は `native.joint`（io の 27 個の値で足す・変える）・`unjoint`・`jointForce`。

## 確かめた事

`artifacts/js-physics/report.md`。
