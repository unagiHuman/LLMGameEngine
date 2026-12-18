# SoftStep world v1（S1：箱が落ちて止まる最小の world、1 thread）

2026-12-18。数の規則は `spec/physics-softstep-numeric-v1.md`。作業指示 `plans/physics-softstep-s0-s1-workorder.md`。今の solver（`RigidDynamicsWorld`）と並べて置く opt-in の world で、既定は変えない。

## 1. 範囲

| 入る | 入らない（入口で具体的な診断、または API が無い） |
|---|---|
| 動く箱・球、静的な箱、静的な無限平面。材質は摩擦（組は √(a·b)）と反発（組は max） | capsule・凸包・mesh・Joint・CCD・controller・ragdoll（`SOFT_SOLVER_UNSUPPORTED_SHAPE`、他は API なし） |
| 広域：持続する太らせた AABB（動いて外れた body だけ作り直す）、(min x, id) の順の sweep、新しい組・消えた組の数 | 眠り・island（S3）、並列・SIMD の本格化（S4） |
| 狭域（tick に 1 回）：箱と箱は分離軸 15 本＋面の切り取りで最大 4 点（特徴 ID 付き）。辺の軸は辺の法線に沿って支える面どうしを切り取り（最大 4 点）、点が無ければ他の面→辺と辺の 1 点→最も深い頂点の順に代える（近い組は必ず 1 点以上）。点の分離は分離軸の最大より深くしない。球と箱・球と球・平面と箱（頂点）・平面と球。投機的な接触（近いが離れている点） | `MutableRigidSession`・ECS・SDK への接続（S3） |
| soft step：4 substep、各 substep で速度の積分 → warm start → bias 付きの解 1 回 → 位置の積分 → relax 1 回。反発は最後に 1 回 | |
| 接触点は body の局所座標で持ち、substep ごとに深さだけ更新（位置の差分と今の回転から）。箱が相手の組では法線も基準の箱と一緒に回す（平面・球と球は世界で固定） | |
| warm start：前の tick の impulse を特徴 ID で引き継ぐ（摩擦は世界座標の vector で持ち、新しい接線へ射影） | |
| body の追加・削除（tick の境目）、外からの impulse（重心・点）と力・torque（次の tick だけ）、照会（姿勢・速度）、Save／Load、`Describe()` | |

## 2. 1 tick

1. 作業用の状態へ受理済みの状態を写す（二重の SoA）。
2. tick の初めの回転行列・世界の逆慣性（body ごとに 1 回）。
3. 広域：太らせた AABB が「速度で掃いた tight な AABB＋投機の距離＋回転の分」を含まなくなった body だけ AABB を作り直す（余白 0.1 m）。持続する順を (min x, id) で挿入整列し、sweep で組を出す。平面は全ての動く body と AABB で比べる。組の鍵（小さい id << 32 | 大きい id、平面は 平面 id << 32 | body id）で整列。
4. 狭域：組ごとに投機の余白 = 0.02 m＋(相対速度＋各 ω×外接半径)×dt（上限 1 m）。点は 2 面の中点。前の tick の組と鍵で突き合わせ、特徴 ID が同じ点の impulse を引き継ぐ。
5. 準備：点の腕（tick の初め）、局所座標の腕、有効質量（法線・接線 2 本）、`adjusted = s0 − n·(rB − rA)`、法線の相対速度（反発用）。法線が回る組（基準が箱）では、局所座標の腕を 2 つの表面の点（中点 ∓ s0/2·n）に置き、法線を基準の箱の局所座標で持つ。soft の係数（静的な相手は 2 倍の Hz）。
6. substep ×4（h = 1/256 s）：
   - 速度：v += h(g + F/m)、ω += h I⁻¹τ。速さ・角速度の上限で切り詰めて数える。
   - warm start：蓄積した impulse を当てる。
   - 解（bias あり）：s = n·((ΔpB + RB lB) − (ΔpA + RA lA)) + adjusted。法線が回る組は s = (R_ref n_local)·((xB0 − xA0) + (ΔpB + RB lB) − (ΔpA + RA lA))（速度の行は tick の初めの n と腕のまま）。s > 0 は投機（bias = s/h、硬い）。s ≤ 0 は soft：bias = max(biasRate·min(0, s + slop), −3 m/s)。法線 impulse は 0 以上に切り詰め。続けて摩擦（円錐を円で切る、μ·λn）。
   - 位置：p += h v、q を h ω で進めて正規化。
   - relax：同じ解を bias なしで（投機の分だけ残す）。
7. 反発：近づく速さ > 1 m/s で接触した点に 1 回。
8. impulse を保存（次の tick の warm start）、めり込みを測る、力を消す、全 body の有限を検査。
9. 受理：二重の状態と組の集合を入れ替える。非有限なら捨てて `SOFT_INTERNAL_NONFINITE`（旧状態・統計・tick はそのまま）。

既定値：64 Hz、4 substep、接触 30 Hz（substep の 1/4 で上限）、減衰比 10、押し戻し 3 m/s、slop 0.005 m、投機 0.02 m、AABB 余白 0.1 m、反発の閾値 1 m/s、速さの上限 100 m/s、角速度の上限 0.25π×256 rad/s、世界の半径 16384 m。全て Save に入る。

## 3. 統計（保存しない、Load 後は 0）

`LastStatistics`：組の数、新しい組・消えた組、AABB の作り直し、manifold・点・投機の点・warm start できた点、速さ・角速度・位置の切り詰めの回数と切り詰め前の最大、**持ち越しためり込み**（tick の終わりに slop の 2 倍より深い点の数）と最大のめり込み、相ごとの時間（広域・狭域・準備・解・積分）。

## 4. Save（`PHYSOFT1`）

magic `PHYSOFT1`、契約 ID の SHA-256、設定 16 語、tick、平面、body（id・形・静的・寸法・質量・逆質量・逆慣性・材質・姿勢・速度・保留の力と torque・太らせた AABB）、組（鍵・点の数・点ごとの特徴 ID・法線 impulse・摩擦 impulse の vector）。float は bit のまま。広域の順と id の照会は Load で一意な整列から作り直す（挿入整列と同じ結果）。`PHYDYN01`（今の solver）は `SOFT_SAVE_OLD_SOLVER`、他の magic は `SOFT_SAVE_MAGIC`、別の契約は `SOFT_SAVE_CONTRACT`、短い物は `SOFT_SAVE_TRUNCATED`、壊れた値は `SOFT_SAVE_INVALID`。

## 5. 入口の診断

`SOFT_BODY_ID_ZERO`、`SOFT_BODY_DUPLICATE`（body・平面で共通の id）、`SOFT_BODY_UNKNOWN`、`SOFT_BODY_STATIC`（静的な body への impulse）、`SOFT_SOLVER_UNSUPPORTED_SHAPE`、`SOFT_SHAPE_RANGE`（箱の半寸法 0.005〜100 m、球の半径 0.01〜100 m）、`SOFT_MASS_RANGE`（0.001〜1e6 kg）、`SOFT_MATERIAL_RANGE`（摩擦 0〜10、反発 0〜1）、`SOFT_ROTATION_NOT_UNIT`、`SOFT_POSITION_RANGE`、`SOFT_VELOCITY_RANGE`、`SOFT_STATIC_VELOCITY`、`SOFT_INPUT_NOT_FINITE`、`SOFT_PLANE_NORMAL_NOT_UNIT`、`SOFT_SETTINGS_RANGE`。

## 6. 公開 C# の最小例

```csharp
var world = new SoftWorld(new SoftWorldSettings { Gravity = new(0f, -9.81f, 0f) },
    [new SoftPlane(1, SoftVector3.UnitY, 0f, SoftMaterial.Default)]);
world.AddBody(SoftBodyDefinition.Box(10, new(0.25f, 0.25f, 0.25f), 2f, SoftMaterial.Default),
    new SoftBodyState(new(0f, 3f, 0f), SoftQuaternion.FromAxisAngle(new(0f, 0f, 1f), 0.3f), default, new(0f, 1f, 0f)));
for (int tick = 0; tick < 128; tick++) world.Step();
SoftPose pose = world.GetPose(10);
byte[] save = world.Save();
SoftWorld again = SoftWorld.Load(save);   // 同じ bit で続く
Console.WriteLine(again.Describe());       // 契約・設定・数・対応する形・診断の code
```

全体は `src/Engine.Physics.SoftStep.Probe/Example.cs`（`soft-probe example`）。

## 7. 品質の基準（測る前に決める。2026-12-18、測定より前の commit）

場面は J11・J11b と同じ寸法・質量・重力・生成の予定と値（`src/Engine.Physics.SoftStep.Probe/Scenes.cs`）。箱は半寸法 0.2 m・質量 1、重力 −5 m/s²、初速 −3 m/s、**摩擦・反発 0**（J11 と同じ）、64 Hz、各 600 tick。

| 場面 | 中身 |
|---|---|
| box1 / box1rot | 箱 1 個を床（y=0）へ、回転なし／あり（J11 の生成式の tick 1 の 1 個） |
| P2flat / P2 | 4×4 の格子に毎 tick 4 個、最大 64 個、4 tick ごとに 0.75 m 高く（J11 P2）、回転なし／あり |
| P1flat / P1 | 16×16 の格子に毎 tick 4 個、最大 1,000 個（J11 P1）、回転なし／あり |
| floor3000 | J11b の E2 `--floor`：24×24 の 1 m のます、毎 tick 40 個、75 tick で 3,000 個、床 y=−3.5、回転あり、箱どうしが当たる |
| 参考：P2fric / floor3000fric | 同じで摩擦 0.6（基準の判定には入れず、値だけ記録） |

基準（全て満たして合格。届かなければ値を記録して報告し、基準は緩めない）：

| # | 項目 | 基準 |
|---|---|---|
| Q1 | 完走 | 600 tick、例外なし、各 tick の箱の数が生成の予定どおり |
| Q2 | 床抜け | 全 tick で、中心が床より下の箱 0、最も低い角が床より 0.05 m 以上下の箱 0 |
| Q3 | めり込み（落ち着いた後） | tick 541〜600 の、tick の終わりの全接触点（箱と床・箱と箱）の最大のめり込み ≤ 0.010 m（slop の 2 倍） |
| Q4 | めり込み（衝突の最中） | 全 tick の同じ最大 ≤ 0.05 m |
| Q5 | 静止 | tick 541〜600 の全ての箱の \|vy\| の最大 ≤ 0.05 m/s |
| Q6 | 平らに落ち着く | 最後の tick の傾き（上を向く軸と鉛直の角度）：box1・box1rot は ≤ 0.5°、他の場面は箱の 95% 以上が ≤ 5° |
| Q7 | 切り詰め・持ち越し | 基準なし。速さ・角速度・位置の切り詰めと、持ち越しためり込みの回数を記録 |
| Q8 | 決定論 | 7 場面（＋参考 2）の全 600 tick の Save の hash が、CoreCLR（Vector128）＝CoreCLR（scalar）＝NativeAOT（portable x64）＝NativeAOT（x86-64-v3）、かつ 300 tick で Save→Load して続けた結果＝続けて回した結果 |

速さ（記録だけ、目標なし）：P1・P1flat（1,000 個）と floor3000（3,000 個）の、生成が終わった後の tick の Step の中央値・p95 と相ごとの内訳。1 thread、眠りなし、CoreCLR（TieredCompilation=0）と NativeAOT。同じ場面の今の solver の値（J11・J11b の報告）と並べる。測定の前後に CPU の性能％と GPU の状態を記録する。

## 8. 測定の後に変えた所（2026-12-18）

基準（§7）は変えていない。最初の測定（P2 のめり込み 8.4 cm）の後、原因を見て次を足した。

- 辺の軸：辺と辺の 1 点だけでは、回りながら当たる箱の角が抜けた。支える面を辺の法線に沿って切り取る（最大 4 点）。
- 点の無い組：切り取りの点が全て余白の外のとき、他の面→辺と辺→最も深い頂点の順に代える（近い組で点が 0 になり、次の tick に深く入っていた）。
- 法線を回す：基準の箱が速く回ると、固定した法線では面が拘束から外れる（1 tick に 10° 以上）。深さの式だけ回る法線にした。P2flat の最後の 60 tick の |vy| が 0.65 → 1e-4。
- 試して戻した物：substep ごとに腕と法線を今の回転で作り直す（P2 のめり込みが悪化）、substep を 8・16 へ（P2 のめり込みはほぼ同じ）。残るめり込みは「tick に 1 回の狭域では、tick の中で回り込む角が点に無い」ことによる（S2 の課題）。
