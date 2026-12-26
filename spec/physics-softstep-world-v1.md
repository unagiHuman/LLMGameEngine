# SoftStep world v1（S1・S2：箱・球の落下と積み重ね、1 thread）

2026-12-18。数の規則は `spec/physics-softstep-numeric-v1.md`。作業指示 `plans/physics-softstep-s0-s1-workorder.md`、`plans/physics-softstep-s2-workorder.md`。今の solver（`RigidDynamicsWorld`）と並べて置く opt-in の world で、既定は変えない。

## 1. 範囲

| 入る | 入らない（入口で具体的な診断、または API が無い） |
|---|---|
| 動く箱・球、静的な箱、静的な無限平面。材質は摩擦（組は √(a·b)）、反発（組は max）、転がり抵抗（組は max、球を含む組だけ、既定 0） | capsule・凸包・mesh・Joint・CCD・controller・ragdoll（`SOFT_SOLVER_UNSUPPORTED_SHAPE`、他は API なし） |
| 広域：持続する太らせた AABB（動いて外れた body だけ作り直す）、(min x, id) の順の sweep、新しい組・消えた組の数 | 眠り・island（S3）、並列・SIMD の本格化（S4） |
| 狭域（tick に 1 回）：箱と箱は分離軸 15 本＋面の切り取りで最大 4 点（特徴 ID 付き）。辺の軸は辺の法線に沿って支える面どうしを切り取り（最大 4 点）、点が無ければ他の面→辺と辺の 1 点→最も深い頂点の順に代える（近い組は必ず 1 点以上）。点の分離は分離軸の最大（面 A・面 B・辺の三つの族の最大）より深くしない。前の tick の基準面は 0.002 m 良い面が出るまで保つ。切り取りの側面は 0.005 m 広げる（端の揃った面で点の ID が変わらない）。球と箱・球と球・平面と箱（頂点）・平面と球。投機的な接触（近いが離れている点） | `MutableRigidSession`・ECS への接続（S3）。SDK には J14b で入った（template `js-ecs-fast` の game が参照する。docs `softstep.md`） |
| soft step：4 substep、各 substep で速度の積分 → warm start → bias 付きの解 1 回 → 位置の積分 → 速い組の接触の作り直し → relax 1 回。反発は最後に 1 回 | |
| 摩擦の錨（球を含まない組）：止まっている点を、前の tick から続く body 局所の錨へ位置で戻す。滑った点は次の tick に錨を置き直す | |
| 接触点は body の局所座標で持ち、substep ごとに深さだけ更新（位置の差分と今の回転から）。箱が相手の組では法線も基準の箱と一緒に回す（平面・球と球は世界で固定） | |
| warm start：前の tick の impulse を特徴 ID で引き継ぐ（摩擦は世界座標の vector で持ち、新しい接線へ射影） | |
| body の追加・削除（tick の境目）、外からの impulse（重心・点）と力・torque（次の tick だけ）、照会（姿勢・速度）、Save／Load、`Describe()` | |

## 2. 1 tick

1. 作業用の状態へ受理済みの状態を写す（二重の SoA）。
2. tick の初めの回転行列・世界の逆慣性（body ごとに 1 回）。
3. 広域：太らせた AABB が「速度で掃いた tight な AABB＋投機の距離＋回転の分」を含まなくなった body だけ AABB を作り直す（余白 0.1 m）。持続する順を (min x, id) で挿入整列し、sweep で組を出す。平面は全ての動く body と AABB で比べる。組の鍵（小さい id << 32 | 大きい id、平面は 平面 id << 32 | body id）で整列。
4. 狭域：組ごとに投機の余白 = 投機の距離（既定 0.02 m、S7 から 0.005 m、§16.3）＋(相対速度＋各 ω×外接半径)×dt（上限 1 m）。点は 2 面の中点。前の tick の組と鍵で突き合わせ、特徴 ID が同じ点の impulse と摩擦の錨を引き継ぐ（錨の無い点は今の点を両 body の局所座標で錨にする）。
5. 準備：点の腕（tick の初め）、局所座標の腕、有効質量（法線・接線 2 本）、`adjusted = s0 − n·(rB − rA)`、法線の相対速度（反発用）。法線が回る組（基準が箱）では、局所座標の腕を 2 つの表面の点（中点 ∓ s0/2·n）に置き、法線を基準の箱の局所座標で持つ。soft の係数（静的な相手は 2 倍の Hz）。2 点以上の manifold は点の平均の腕と、その法線の有効質量。転がり抵抗のある組は接線 2 軸の角の有効質量。
6. substep ×4（h = 1/256 s）：
   - 速度：v += h(g + F/m)、ω += h I⁻¹τ。速さ・角速度の上限で切り詰めて数える。
   - warm start：蓄積した impulse を当てる。
   - 解（bias あり）：manifold ごとに、まず全点の s を一度だけ求める（pass の中で位置は動かない）。全点が投機（s > 0）なら、点の行の前に**平均点の行**を 1 回（平均の腕で法線の相対速度を目標へ。impulse を点の数で割って全点の蓄積へ足す、全点が 0 以上に残る範囲で）。s = n·((ΔpB + RB lB) − (ΔpA + RA lA)) + adjusted。法線が回る組は s = (R_ref n_local)·((xB0 − xA0) + (ΔpB + RB lB) − (ΔpA + RA lA))（速度の行は tick の初めの n と腕のまま）。s > 0 は投機（bias = s/h、硬い）。s ≤ 0 は soft：bias = max(biasRate·min(0, s + slop), −3 m/s)。法線 impulse は 0 以上に切り詰め。続けて転がり抵抗（相対角速度の接線 2 成分、角 impulse を 抵抗 × 半径 × Σλn で円に切る。J24c：続けて法線の周りの回転も、同じ上限で別に切る）、摩擦（円錐を円で切る、μ·λn）。錨のある組の摩擦は bias ありの解で soft な位置の行：e = (xB0 − xA0) + (ΔpB + RB fB) − (ΔpA + RA fA) の接線成分に biasRate を掛けて（±3 m/s で切る）目標にする。
   - 位置：p += h v、q を h ω で進めて正規化。
   - 作り直し：相対運動 (|vB − vA| + |ωA| rA + |ωB| rB)·dt が `ContactRefreshDistance`（既定 0.04 m）を超える組を、今の姿勢で狭域からやり直す（余白は 0.02 m＋運動×残りの substep、最後の substep でも 1 substep 分）。impulse・錨・転がりの角 impulse は特徴 ID で引き継ぐ。点の無かった組は manifold を後ろへ足す。組は鍵の順。
   - relax：同じ解を bias なしで（投機の分だけ残す。平均点の行は全点で行う）。relax の摩擦が円錐に当たった点は「滑った」とし、錨を保存しない。
7. 反発：近づく速さ > 1 m/s で接触した点に 1 回。manifold の全点が条件を満たすときは先に平均点の行（目標 −e × 平均の近づく速さ）。
8. impulse と錨を保存（次の tick の warm start。錨は止まっていて荷重のある点だけ）、めり込みを測る、力を消す、全 body の有限を検査。
9. 受理：二重の状態と組の集合を入れ替える。非有限なら捨てて `SOFT_INTERNAL_NONFINITE`（旧状態・統計・tick はそのまま）。

既定値：64 Hz、4 substep、接触 45 Hz（S1 は 30 Hz。substep の 1/4 で上限、静的な相手の 90 Hz は 64 Hz に切られる）、作り直し 0.04 m、減衰比 10、押し戻し 3 m/s、slop 0.005 m、投機 0.02 m（S7 から 0.005 m、§16.3）、AABB 余白 0.1 m（S6 から 0.02 m、§14.5）、反発の閾値 1 m/s、速さの上限 100 m/s、角速度の上限 0.25π×256 rad/s、世界の半径 16384 m。全て Save に入る。

## 3. 統計（保存しない、Load 後は 0）

`LastStatistics`：組の数、新しい組・消えた組、AABB の作り直し、manifold・点・投機の点・warm start できた点、速さ・角速度・位置の切り詰めの回数と切り詰め前の最大、**持ち越しためり込み**（tick の終わりに slop の 2 倍より深い点の数）と最大のめり込み、相ごとの時間（広域・狭域・準備・解・積分。狭域は作り直しを含む）、作り直した組の数と作り直しの時間（S2）。

## 4. Save（`PHYSOFT1`）

magic `PHYSOFT1`、契約 ID の SHA-256（S2：`engine.physics.softstep/v1 s2 float32 2026-12-18`。S1 の保存は `SOFT_SAVE_CONTRACT` で拒否）、設定 16 語（16 語目は `ContactRefreshDistance`）、tick、平面（材質に転がり抵抗）、body（id・形・静的・寸法・質量・逆質量・逆慣性・材質（転がり抵抗を含む）・姿勢・速度・保留の力と torque・太らせた AABB）、組（鍵・点の数・覚えた色（S4、1 byte）・点ごとの特徴 ID・法線 impulse・摩擦 impulse の vector・錨の有無（0／1）・錨 2 つ）。float は bit のまま。広域の順と id の照会は Load で一意な整列から作り直す（挿入整列と同じ結果）。`PHYDYN01`（今の solver）は `SOFT_SAVE_OLD_SOLVER`、他の magic は `SOFT_SAVE_MAGIC`、別の契約は `SOFT_SAVE_CONTRACT`、短い物は `SOFT_SAVE_TRUNCATED`、壊れた値は `SOFT_SAVE_INVALID`。

## 5. 入口の診断

`SOFT_BODY_ID_ZERO`、`SOFT_BODY_DUPLICATE`（body・平面で共通の id）、`SOFT_BODY_UNKNOWN`、`SOFT_BODY_STATIC`（静的な body への impulse）、`SOFT_SOLVER_UNSUPPORTED_SHAPE`、`SOFT_SHAPE_RANGE`（箱の半寸法 0.005〜100 m、球の半径 0.01〜100 m）、`SOFT_MASS_RANGE`（0.001〜1e6 kg）、`SOFT_MATERIAL_RANGE`（摩擦 0〜10、反発 0〜1、転がり抵抗 0〜1）、`SOFT_ROTATION_NOT_UNIT`、`SOFT_POSITION_RANGE`、`SOFT_VELOCITY_RANGE`、`SOFT_STATIC_VELOCITY`、`SOFT_INPUT_NOT_FINITE`、`SOFT_PLANE_NORMAL_NOT_UNIT`、`SOFT_SETTINGS_RANGE`。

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

### 7.1 S2 の追加と置き換え（2026-12-18 ユーザー決定。S2 の測定より前に書く）

**ユーザー決定（2026-12-18）**：摩擦 0 の場面（box1、box1rot、P2flat、P2、P1flat、P1、floor3000）には Q5 を当てず、Q5′ に置き換える（摩擦 0 では実際の物理でも横に滑り続けるため。Q5 の値は記録だけ）。摩擦のある場面には Q5 をそのまま当てる。Q1〜Q4・Q6・Q8 は緩めない。

S2 で正式に足す場面（全て 64 Hz・600 tick・4 substep、床は y=0 の平面（floor3000fric は −3.5）、床の材質は箱と同じ）：

| 場面 | 中身 |
|---|---|
| P2fric / floor3000fric | S1 の参考場面を正式にする（P2 / floor3000 と同じ式、摩擦 0.6、反発 0、重力 −5） |
| pyramid20 | 箱（半寸法 0.2 m、質量 1、摩擦 0.6、反発 0）を平らに積んだ 2D のピラミッド 20 段（下の段 20 個、上へ 1 個ずつ減る、210 個）。横の間隔 0.4 m（横どうしも接する）、段ごとに 0.2 m ずらす、高さ 0.2＋0.4×段。最初から接して置き、速度 0。重力 −9.81 |
| tower10 | 同じ箱を縦に 10 個、接して置く。重力 −9.81 |
| bounce-box / bounce-sphere | 箱（半寸法 0.2）／球（半径 0.2）を 1 個、反発 0.5、摩擦 0.6、最も低い所が床の 1.0 m 上で静止から離す（箱は平ら）。重力 −9.81、床の反発 0 |
| spheres | S1 の `spheres` と同じ物（球・静的な箱・4 段の球・箱への衝突・傾いた静的な箱、摩擦 0.6、重力 −9.81） |

基準の追加・置き換え（全場面で Q1〜Q3・Q7・Q8 は §7 のまま）：

| # | 項目 | 基準 |
|---|---|---|
| Q4（定義の追加） | 生成で重なった組を除く | 組が初めて点を持った tick が、2 つの body の若い方を足した tick で、その tick の狭域の分離（解く前）が −2 slop（−0.010 m）より深い組を「生成で重なった組」とし、その組が接触の集合に途切れずに残る間は Q4 の最大から除く。除いた組の最大は Q4b として別に記録する（基準なし）。理由：生成の式（J11b と同じ、変えない）が前の body と重ねて置き、その押し出しは §9 の挙動で、動きによる衝突のめり込みではないため。Q4 の値 0.05 m は変えない |
| Q5′ | エネルギーが増えない（摩擦 0 の 7 場面） | 全エネルギー E = Σ(½m\|v\|² + ½ωᵀIω + m·g·(y − 床))（probe が double で計算）について、全 tick t で E_t − E_{t−1} − （tick t の前に足した body の生成時のエネルギー） ≤ 1e-5·\|E_{t−1}\| + 1e-3 J（float の丸めの幅）。ただし生成で重なった組（Q4 の定義）が −2 slop より深く残る tick の増加は、§9 の押し出しの分なので Q5′b として別に記録する（基準なし） |
| Q5 | 静止（摩擦のある場面） | §7 のまま：P2fric、floor3000fric、pyramid20、tower10、bounce-box、bounce-sphere、spheres の tick 541〜600 の全 body の \|vy\| ≤ 0.05 m/s |
| Q6 | 傾き（摩擦のある場面にも当てる） | P2fric・floor3000fric は §7 の「他の場面」と同じ（箱の 95% 以上が ≤ 5°）。pyramid20・tower10・bounce-box は全ての箱が ≤ 0.5°。spheres・bounce-sphere は対象外 |
| Q9 | 積みが崩れない・沈まない・ずれない（pyramid20・tower10） | 最後の tick で、全ての箱の最初の位置からの横のずれ \|Δx\|・\|Δz\| ≤ 0.01 m、下がった量 ≤ 0.01 m ×（その箱の下の接触の層の数＝段＋1） |
| Q10 | 反発（bounce-box・bounce-sphere） | 最初に跳ねた後の最も高い所（最も低い点の床からの高さ、最初の接触から次の接触までの最大）が理論の e²·h₀ = 0.25 m の ±10%（0.225〜0.275 m） |

速さ（記録だけ）：S1 と同じ場面（P1flat、P1、floor3000）と floor3000fric の生成後の中央値・p95・内訳を、S1 の値と並べる。狭域のやり直しで増えた狭域・解の時間を書く。J14 の session が並行して CPU を使うので測定の時刻と CPU の性能％を記録する。

### 7.2 山になる摩擦の場面の基準と、平らに置ける摩擦の場面（2026-12-18 ユーザー決定。この節の測定より前に書く）

**ユーザー決定（2026-12-18）**：P2fric と floor3000fric は今の solver と比べるため、生成の式を変えない。この 2 場面は 1 m のます目に箱が何個も落ちて山になるので、Q5・Q6 を山の場面向けの次の基準に置き換える（S2 の 600 tick の値は §7.1 の基準で不合格のまま記録に残す）。Q1〜Q4・Q8 はそのまま当てる。

| # | 項目（P2fric・floor3000fric） | 基準 |
|---|---|---|
| Q5″ | 静止 | 1,200 tick 走らせ、tick 1,141〜1,200 の全ての箱の \|vy\| の最大 ≤ 0.05 m/s |
| Q6′ | 傾いた箱は寄りかかっている | 1,200 tick 目の終わりに 5° を超えて傾いた箱は全て、ほかの箱との接触点（tick の終わりの分離 ≤ 2 slop = 0.010 m）を 1 つ以上持つ。床だけに乗って傾いた箱、どこにも接していない傾いた箱は 0 |

Q1〜Q4 は 1,200 tick の全 tick で判定する。Q8 は 1,200 tick の全 tick の hash を 6 構成で比べる（300 tick で Save→Load して続けるのは §7 と同じ）。

新しい場面（摩擦があり、平らに置ける）：

| 場面 | 中身 |
|---|---|
| floor3000fric-flat | floor3000fric と同じ式（毎 tick 40 個、75 tick で 3,000 個、高さ 5〜5.5 m＋床 y=−3.5、初速 −3 m/s、回転あり、横に ±0.1 m ずらす、重力 −5、摩擦 0.6、反発 0）で、ます目だけを 24×24 から **55×55**（1 m のます、3,025 個）に広げる。ます目の番号は (k·337) mod 3,025 で、生成の 3,000 個（k = 40〜3,039 の続いた数）は全て違うます目に入る。箱どうしは生まれた時に重ならず（中心の間は 0.8 m 以上）、1 つのます目に 1 個なので山にならない |

floor3000fric-flat には §7 の基準を緩めずにそのまま当てる（Q1〜Q4、Q5 \|vy\| ≤ 0.05 m/s、Q6 箱の 95% 以上が ≤ 5°、Q7 記録、Q8）。600 tick で測る。600 tick で Q5 に届かない時だけ 1,200 tick でも測り、両方の値を記録する（その時の判定は 1,200 tick の最後の 60 tick）。

## 8. 測定の後に変えた所（2026-12-18）

基準（§7）は変えていない。最初の測定（P2 のめり込み 8.4 cm）の後、原因を見て次を足した。

- 辺の軸：辺と辺の 1 点だけでは、回りながら当たる箱の角が抜けた。支える面を辺の法線に沿って切り取る（最大 4 点）。
- 点の無い組：切り取りの点が全て余白の外のとき、他の面→辺と辺→最も深い頂点の順に代える（近い組で点が 0 になり、次の tick に深く入っていた）。
- 法線を回す：基準の箱が速く回ると、固定した法線では面が拘束から外れる（1 tick に 10° 以上）。深さの式だけ回る法線にした。P2flat の最後の 60 tick の |vy| が 0.65 → 1e-4。
- 試して戻した物：substep ごとに腕と法線を今の回転で作り直す（P2 のめり込みが悪化）、substep を 8・16 へ（P2 のめり込みはほぼ同じ）。残るめり込みは「tick に 1 回の狭域では、tick の中で回り込む角が点に無い」ことによる（S2 の課題）。

### 8.1 S2 の測定の後に変えた所（2026-12-18、基準 §7・§7.1 は変えていない）

- 速い組の接触の作り直し（作業指示 1 の (a)）。最初は回転の掃き (|ωA| rA + |ωB| rB)·dt > 0.02 m・最後の substep を除く形で入れ、P2 0.059 → 0.033、P1 0.072 → 0.030 m。残った floor3000 の最大（0.052 m）は 8.9 m/s で落ちた箱が角で当たって 22 rad/s で回る組で、並進も条件に入れ、最後の substep の後にも行う形（既定 0.04 m）にした。全組を毎回作り直す（0 m）と floor3000 の 1 tick が約 1.7 倍。(b) 回転で掃いた投機の点は採らなかった：tick の初めに無い角（回り込む角）は掃きの範囲を広げても点にならず、点の位置が tick の中で大きく変わる組では深さの式の誤差が残るため。
- 端の揃った面（積み）：点の ID が毎 tick 変わり warm start が外れていた（ピラミッドで 100 tick に約 1,600 回）。基準面の保持（0.002 m）と切り取りの余裕（0.005 m）で止めた。点の深さの下限は三つの族の最大にした。
- 平均点の行：点を順に 1 回解くと、平らに当たる箱に点の順の回転が残る（反発 0.5 の箱が 2.3 rad/s で回り、最も低い点の頂点 0.12 m）。剛な行（relax・全点投機・反発）にだけ入れ、0.231 m、塔の傾き 0.6° → 0°。
- 摩擦の錨：速度だけの摩擦では荷重の下で約 1 mm/s のずれが続いた（ピラミッドの横ずれ 0.016 m）。錨で 0.002 m。球を含む組には付けない（転がりを止めないため）。
- 接触 45 Hz：30 Hz では 9 個の荷重の下の点が 0.0104 m（Q3 の 0.010 を超える）。45 Hz で 0.0072 m。60 Hz も試し、P2flat のエネルギーの増加が出たので 45 Hz にした。
- 試して戻した物：点の解く順を逆・交互にする（積みのずれが場面で増減し、解決にならない）。

## 9. 重なって置かれた body（生成時の重なり、利用者に見える挙動）

- `AddBody` は他の body・平面との重なりを検査しない（拒否も移動もしない）。重なりは次の `Step` から接触として扱う。
- 重なった点は soft な接触で押し出す：1 substep の押し出しの速さは biasRate×（めり込み − slop）で、上限は `MaxPushOutSpeed`（既定 3 m/s）。relax でこの速さは消すので、押し出しの後に body が飛んで行く事はない。1 tick に離れる量は最大で約 3 m/s × 1/64 s ≈ 0.047 m（めり込みが深いほど上限に当たる）。0.2 m 重ねて置くと、離れるまでに数 tick かかり、その間は重なりが見える。
- 押し出しは位置を変えるので、上へ押し出された body の位置のエネルギーは増える（§7.1 の Q5′b）。
- 同じ規則は生成の時だけでなく、どの重なりにも当たる。生成を重ねないのは利用者の側の仕事で、SoftStep は場面の式を直さない（J11b の floor3000 の式は重ねて置く）。

## 10. S3：眠り・island、body の増減、session（2026-12-19。この節の基準は測る前に書く）

作業指示 `plans/physics-softstep-s3-workorder.md`。

### 10.1 眠りの既定値（`SoftWorldSettings`、Save に入る）

| 設定 | 既定 | 意味 |
|---|---|---|
| `SleepEnabled` | true | false で眠りを全て切る（S2 と同じ動き） |
| `SleepSpeed` | 0.01 m/s（初め 0.05、下の注） | body が「静か」：\|v\| ≤ SleepSpeed かつ \|ω\|·(外接半径) ≤ SleepSpeed |
| `SleepTime` | 0.5 s | island の全 body が静かな時間がこれ以上で、island ごと眠る（64 Hz で 32 tick） |

- 注（2026-12-19、測った後の設計の変更）：初めの既定 0.05 m/s（Box2D v3 の既定と同じ）では、tower10 が tick 77、pyramid20 が tick 89 に、まだ 0.02〜0.06 m/s でゆっくり立ち直っている途中で眠り、§10.2 S2 の Q6・Q9 が S2 より悪くなった（tower10 の横ずれ 0.024 m・傾き 0.97°、S2 は 0.00002 m・0°）。SoftStep の柔らかい接触は立ち直りに 3〜5 s かかるため。既定を Box2D v2 の線速度の許容と同じ 0.01 m/s に改めた。§10.2 の基準は変えない。
- island：tick の終わりに 1 点以上（投機の点を含む）を持つ manifold で結ばれた、動く body の集まり。静的な body と平面は island をつながない。
- 眠る時：island の全 body の速度・角速度を 0 にし、眠りの印と island の番号（その island の最も小さい body id）を持つ。接触の点と impulse・錨は残す（起きた時の warm start）。
- 眠った body：狭域・解・積分をしない。広域の順（(min x, id)）には残す。眠った body どうし・眠った body と静的な物の組は、前の tick の接触をそのまま持ち越す。
- 起きる：(1) 起きている body と眠った body の組が狭域で 1 点以上を持った（その tick の広域・狭域を、起きた island を含めてやり直す）、(2) 作者の impulse・力・速度の設定、(3) 接していた body の削除、(4) 静的な body の追加・削除（その AABB に重なる眠った island）。起きた island の全 body の静かな時間は 0 に戻す。
- 起きる・眠るは決まった順（body id の昇順）で行う。眠りの状態（印、island の番号、静かな時間）は Save に入れる。契約 ID は `engine.physics.softstep/v1 s3 float32 2026-12-19`、S2 の Save は `SOFT_SAVE_CONTRACT` で拒否する。

### 10.2 基準（全て満たして合格。届かなければ値を記録して報告し、基準は緩めない）

| # | 項目 | 基準 |
|---|---|---|
| S1 | 眠りなしは S2 と同じ | `SleepEnabled = false` で、15 場面（§7・§7.1・§7.2 の場面）の全 600 tick の状態の hash（id 順の姿勢・速度の bit と、覚えている接触点の数。probe の `stateHash`）が、S2 の library（commit `6620cad7` の probe で作った基準）と一致 |
| S2 | 眠りで悪くならない | 眠りありで 15 場面の Q1〜Q10（§7〜§7.2 の判定、P2fric・floor3000fric は §7.2 の Q5″・Q6′ を 1,200 tick で）が、S2 で合格した項目は全て合格のまま。眠った後に箱が沈む（最も低い点が下がり続ける）・浮く・傾いたまま固まる、が画像と数で無い |
| S3 | 全部が眠る | floor3000（摩擦 0）を除く場面で、全ての動く body が眠る tick を記録（基準は「1,200 tick までに全部眠る」：floor3000fric-flat・pyramid20・tower10・P2fric・spheres・bounce の 2 場面）。floor3000 は摩擦 0 で滑り続ける箱があるので、眠った数だけ記録 |
| S4 | 眠った後の費用 | 全部が眠った後の 1 tick の Step が、3,000 個（floor3000fric-flat）で中央値 1 ms 未満（目標。届かなければ値と内訳） |
| S5 | 一部だけ起きる | 眠った pyramid20 の上に箱を 1 個落とすと、その箱が触れた island だけが起き（起きた body の数を記録）、また眠る。触れていない island（別に置いた塔）は眠ったまま |
| S6 | 決定論 | §7 の Q8 と同じ 6 構成で、眠りありの 15 場面の全 tick の Save の hash が一致。加えて、眠っている最中の tick と、起きる途中の tick で Save→Load して続けた結果も一致 |
| S7 | E2 を接触ありで | J5 の E2 の生成（毎 tick 40 個、24×24 m、高さ 5〜5.5 m）を `SoftRigidSession` で、静的な傾いた床（箱と同じ材質、箱は床から滑り落ちて y < −4 で破棄）と箱どうしの接触ありで 600 tick 止まらない。tick ごとの `Save()` の hash が、bridge を通した実行（60 fps の alpha 列で `Apply`・`Write`）と ECS だけの実行で一致。tick の時間（中央値・p95）と生きている body の数を記録 |
| S8 | 入口の診断 | 変換できない作者の定義（capsule、Joint、CCD の指定）が `SOFT_SOLVER_UNSUPPORTED_<機能>` で止まり、session の Save の hash が前と同じ |
| S9 | 既存 | `MutableRigidSession` と今の物理の file・Save・probe、`EcsRenderBridge` を変えていない（diff） |

## 11. S4：速さ（彩色・決定論の並列、SIMD、session の上乗せ）（2026-12-19。この節の基準は測る前に書く）

作業指示 `plans/physics-softstep-s4-workorder.md`。

### 11.1 並列の決まり

- thread は engine の `JobScheduler`（Engine.Core.Jobs）。`SoftWorld.Scheduler`（保存しない）が null か worker 1 個なら呼んだ thread だけで解く。worker が W 個なら、1 tick に 1 回 W 個の job を出し、各 job が同じ手順を進め、段の間は全 job がそろうまで待つ。
- 仕事は決まった大きさの塊に切る（body 64 個、組 32 個、色の中の拘束 16 個）。塊の大きさは worker の数に依らない。塊は早い者勝ちで取るが、塊の結果は塊の入力だけで決まり、書く場所は塊ごとに別。数え上げ（整数の和、最大・最小）は順に依らない。よって結果は worker の数・取り方に依らず同じ bit。
- 拘束の彩色：tick ごとに、解く組（眠った body を含まず、両方が動かない組でない物）を組の key の昇順に見て、動く body を共有しない最初の色（0〜31）に入れる。静的な body と平面は色を占めない。入らない組は溢れとして、全色の後に 1 thread で key の順に解く。warm start・解（bias あり）・relax・反発の各段は色の順に解く。
- 1 tick の中で manifold の番号は組の番号（key の順）と同じ。substep の途中で点ができた組も同じ番号のまま。
- 点の無い組：広い判定の候補でも、狭い判定の後に点が無い組は色を占めず溢れに入れる（substep の途中で点ができればそこで解く）。解く段は組ごとの 1 byte の印で点の有無を見る。溢れの中は、点のある組（小さい色・色の不足）を key の順に、その後に点の無かった組を key の順に置く。点の無かった組は、作り直し（各 substep の relax の直前）の後に点のある物だけを key の順に一覧へ集めて解く（数万組の空の組を毎段なぞらない）。
- 続く色：組は前の tick に解いた色を覚える（接触の組に 1 byte、保存する。無い：255）。色を決めるときは、まず組の key の順に、覚えた色が両方の動く body で空いていればその色を取り、次に残りの組を key の順に最初の空いた色へ入れる。解かない組（眠り・点が無い）は覚えた色をそのまま残す。接触が変わらない間は解く順も変わらない（Box2D v3 と同じく色を続ける）。
- 摩擦の錨の強さ：錨の位置の行は接触の biasRate の半分で引く（`AnchorBiasScale` 0.5）。全量のままだと、session の wake 場面（平面 id 1000、ピラミッド 210 個）で色の順に解くと、静止したピラミッドの横の接触が少しずつ大きくなる揺れを続け、眠らなかった（S3 の順では眠った）。錨を止める・静的な相手だけにする・半分・4 分の 1 を試し、全場面の品質（§11.3 P4）を保つのが半分だった（静的な相手だけでは pyramid20 の Q9 が不合格）。
- 色の大きさ：組が `MinColorPairs`（64）より少ない色は溢れに入れる（段の待ち合わせ 1 回の方が、少ない組を並べて解くより高い）。決まりは組の数だけで決まり、worker の数に依らない。
- 広い判定：順の並べ替え（挿入 sort）は 1 thread。sweep と平面の判定は body 64 個の塊ごとに worker の手元の表へ書き、全部を組の key で並べる。key は重ならないので、並べた結果はどの表に入ったかに依らない。各 worker は自分の表を key で並べ、併合は key の範囲 64 個（上位の語を、id で並べた body の 64 等分の id で切る）に分けて worker が書く（各範囲の書き出し位置は範囲より下の個数の和）。眠った body がある tick は、同じ段で前の tick の組を 512 個の塊に分け、両方が止まっている（持ち越す）組かを判定する。持ち越しの差し込みと前の組との突き合わせは 1 thread。並べた結果は 1 通りなので、範囲・塊の分け方は結果を変えない（hash は分ける前と同じ）。
- 解く間の body：速度・逆質量・逆慣性を 1 body 64 byte（cache の 1 行）の写しに置き、各段の前後で列と写しを行き来させる（値は同じ bit）。1 つの拘束が触る行は 2 本になり、別の worker が同じ行を書き合わない。静的な body（と眠った body）の写しは書かない。
- 解く順が S3（組を作った順）から色の順に変わるので、結果の bit は S3 と変わる。契約 ID を `engine.physics.softstep/v1 s4 float32 2026-12-19` に上げ、S3 の Save は `SOFT_SAVE_CONTRACT` で拒否する。

### 11.2 新しい場面 drop10k（測る前に決める）

- 床：平面 y = 0（摩擦 0.6、反発 0）。囲い：静的な箱 4 枚（半分の大きさ 12.9×1×0.2 m、内側の面が x・z = ±12.5 m、高さ 2 m、同じ材質）。
- 生成：floor3000 と同じ式（1 m の格子 24×24、毎 tick 40 個、位置・高さ 5〜5.5 m・回転のばらつき、初速 −3 m/s）を 250 tick で 1 万個。0.4 m の箱、質量 1、摩擦 0.6、重力 −9.81 m/s²、64 Hz、600 tick。
- 速さは tick 201〜350（body が最も多く、起きている）の中央値・p95。

### 11.3 基準（全て満たして合格。届かなければ値を記録して報告し、基準は緩めない）

| # | 項目 | 基準 |
|---|---|---|
| P1 | E2 の速さ | §10.2 S7 の E2（session 全体）を worker 6 個で、体がある tick（21〜540）の中央値 15.6 ms 以内（目標）。worker 1・2・4・6・12 個の中央値・p95・内訳（物理の段と session の部分）を記録 |
| P2 | floor3000・drop10k の速さ | 同じく worker 1・2・4・6・12 個の中央値・p95・内訳を記録。目標は worker 6 個で中央値 15.6 ms 以内 |
| P3 | 決定論 | §7 Q8 の 6 構成（CoreCLR Vector128／scalar、NativeAOT portable／x86-64-v3、CoreCLR 300 で Save→Load、AOT v3 scalar 120 で Save→Load）に worker 1・2・6・12 個を掛けて、15 場面と drop10k の全 600 tick の Save の hash が一致。E2 は worker 1・2・6・12 個と、bridge／ECS だけで tick ごとの Save の hash が一致 |
| P4 | S3 との関係 | 状態の hash（probe の stateHash）が S3 と一致するかを記録（彩色で順が変わるので一致しない見込み。一致しない最初の tick と理由を書く）。品質：15 場面の §7〜§7.2 の Q1〜Q10 と §10.2 の S2・S3・S5 が、S3 で合格した項目は全て合格のまま |
| P5 | 確保 | tick ごとの確保：物理の Step は worker 1 個で 0 B（目標）。worker 2 個以上で残る物は `JobScheduler.Schedule` の分だけ（量を記録）。session を含めた E2 の tick の確保を記録し、ECS の公開 API を変えずには減らない物は、理由と量を書く |
| P6 | NativeAOT の session | SessionProbe を NativeAOT で build し、E2 を 600 tick。Save の hash が CoreCLR と全 tick 一致 |
| P7 | 既存 | 今の物理・ECS・JS の project と Engine.Core（`JobScheduler`）を変えていない（diff） |

### 11.4 session の上乗せ（2026-12-19）

- 次の tick の物理の世界は、1 つ前に受け入れた世界を `SoftWorld.CopyStateFrom` で上書きして使う（Fork で毎 tick 作らない。配列と tick 中の作業用の表が残る）。失敗した tick の世界は捨てる。
- 続けて並んだ破棄の命令は `SoftWorld.RemoveBodies` 1 回にまとめる。結果は 1 個ずつ `RemoveBody` したのと同じ（起こす島の集合が同じで、残る body・組の順も同じ）。id の表は追加・削除のたびに sort し直さず、差し込みと詰めで並びを保つ。
- 姿勢の写し：姿勢の component は session だけが書く（系の Writes と命令は入口で拒否）。そこで session が最後に公開した姿勢の値を collider ごとに持ち、物理の結果と比べて違う行だけを書く（ECS の行を毎 tick 読まない）。読み込んだ直後など手元に値が無い collider は、1 回だけ ECS の行を読む。手元の値は tick を公開した時に更新する。
- `EcsRenderBridge` 用の差分（`StepChanges`）は変更ごとに `EcsComponent` が要る（`EcsStepChangesResult.ComponentChanges`）。ECS の公開 API を変えないので、この確保は残る（量を記録する）。

## 12. S5：物理の session を速い ECS へつなぐ（2026-12-19。この節の基準は測る前に書く）

作業指示 `plans/physics-softstep-s5-workorder.md`。S4 の E2 の約 9 MB/tick の確保は、古い ECS（`Engine.Simulation`）の `EcsComponent` を姿勢の変更ごとに作る所から来る。そこで SoftStep を速い ECS（`Engine.Simulation.Fast`）の上で動かす `SoftFastSession`（project `Engine.Physics.SoftStep.Fast`）を足す。`SoftRigidSession` と古い ECS は変えない。

### 12.1 つなぎ方

- 体の表：ゲームが宣言する速い ECS の表に `SoftFastBodies.Declare` で列 `soft.*` を足す。行 1 つが体 1 つ。`soft.body`（collider id）は session が行を作る時だけ書く。姿勢（`soft.px/py/pz`、`soft.qx/qy/qz/qw`）と速度（`soft.vx/vy/vz`、`soft.wx/wy/wz`）は物理の system だけが書く。任意の力の列 `soft.fx/fy/fz` はゲームの system が書き、物理が読む。
- 物理は速い ECS の system 1 つ（名前 `softstep`、ゲームの system の後）として登録する（「1 つの列を書く system は 1 つ」に合う。Fast の step の外から session が列へ写す方式は採らない：写しの書込み口を速い ECS に足すことになり、`Previous()` の補間と tick の全か無かを別に作り直す必要がある）。
  - Prepare（1 thread）：受け入れた物理の世界を写しへ `CopyStateFrom` し、待っている命令を入れた順に入れ（体を作る、消す、速度、撃力。続く消すは `RemoveBodies` 1 回）、力の列が 0 でない行を行の順に `ApplyForce`、物理を step（worker は `Scheduler`、S4）。
  - chunk（512 行）：各行の体の姿勢・速度を列へ書く。この tick で消した体の行は値を残す。
- 速い ECS の step が受け入れられたら、写しが物理の世界になり、命令の順に行を変える：消した体の行を消し、作った体の行を作る（姿勢は tick の後の物理の値、ゲームの列は `QueueCreateBody(...).Set` の値）。
- 失敗した tick（ゲームの system の例外、非有限の値、物理の誤り）は、速い ECS の古い状態・古い物理の世界・命令の列を残す。
- 体の表の行は session だけが作る・消す（ゲームが消すと `SOFT_FAST_ROWS`）。
- 保存：`SOFTFST1`、契約 id `softstep-fast-session/v1 s5 physics-system fifo 2026-12-19` の SHA-256、速い ECS の Save（`ECSFAST1`、宣言の指紋入り）と物理の Save（`PHYSOFT1`）。命令が残っている時は保存しない。Load は同じ宣言の session へ。
- 決定論：速い ECS の決まり（chunk の大きさ・順は固定）と SoftStep の float32 の決まりを両方守る。session の code も `SOFT_NUMERIC_RULE` の検査を受ける。

### 12.2 E2 相当（測る前に決める）

- S4 の E2（§10.2 S7、`SoftE2`）と同じ数・配置・設定：毎 tick 40 個、同じ hash、同じ Q32.32 の値を `SoftAuthoring.ToSoft` と同じ変換で float へ（確認用に両方で作って比べる道を probe に置く）、35 度の床、y < −4 で消す、540 で全部消す、上限 4,000 個、`Gravity` −5、眠りあり。
- 見た目の選択（S4 の page の 'select'）は物理に関係しないので、同じ tick（100、150、…、450）に game が表の行を選んで `look` を 2 にする。
- 速さは S4 と同じく体のある tick 21〜540 の中央値・p95。`step` はゲームの 1 tick（破棄・生成の命令と session の step）。

### 12.3 基準（全て満たして合格。届かなければ値を記録して報告し、基準は緩めない）

| # | 項目 | 基準 |
|---|---|---|
| F1 | 速さ | E2 相当を worker 6 個で中央値 15.6 ms 以内。worker 1・6・12 個の中央値・p95・内訳（物理、速い ECS の step、列への写し、行の変更）を、S4 の `SoftRigidSession` の E2 と交互に 2 回ずつ測って記録 |
| F2 | 確保 | 体のある tick の session の確保（全 thread）が worker 1 個で中央値 0 B。worker 2 個以上で残る物は `JobScheduler.Schedule` の分だけ。ゲームを含めた tick の確保も記録。表・配列が伸びる tick（場面が大きくなる間）は回数と量を書く |
| F3 | 決定論 | worker 1・2・6・12 個で、600 tick 全ての session の Save の hash が一致。300 tick で Save→新しい session へ Load の後も一致 |
| F4 | 物理の結果 | 同じ場面で、物理の世界の Save の hash が S4 の session の物理の世界と全 tick 一致（違えば最初の tick と理由） |
| F5 | NativeAOT | SessionProbe を NativeAOT で build し、E2 相当の hash が CoreCLR と全 tick 一致 |
| F6 | 全か無か | 失敗した tick（ゲームの system の例外、物理の誤り）の後、tick・速い ECS の Save・物理の Save・命令の数が前と同じ。直した後の tick は失敗が無かった場合と同じ hash |
| F7 | 既存 | S4 の決定論の 16 場面を少数の構成で回して hash が変わらない。`SoftRigidSession` の E2 の hash が S4 と同じ。js-ecs-fast template の既定の画像が前と同じ。古い ECS・`SoftRigidSession` を変えていない（diff） |
| F8 | 描画 | `FastRenderBridge` で体の姿勢を渡す。js-ecs-fast template に箱が落ちる最小の例を足し、GPU で 1 枚撮る |

## 13. J24c：止まらない球、drop10k、P1flat の Q6（2026-12-20）

### 13.1 球が眠らない

- 原因：SoftStep の既定は減衰も転がり抵抗も 0。平らな床の球は転がり続ける（spheres 場面は 1,200 tick でも 3 個が起きている）。`SoftMaterial.RollingResistance`（S1 から有る、既定 0）で止まるが、法線の周りの回転（その場の spin）は止めなかったので、転がりが止まった後も回る球が残って眠らなかった（抵抗 0.05 の spheres で 1 個）。
- 直し方：転がり抵抗の行に、法線の周りの回転を同じ上限（抵抗 × 半径 × Σλn）で止める行を足した。抵抗 0 の組には何もしない（16 場面・E2・fe2 の hash は全 tick 同じ）。この impulse は tick の中だけで、保存には入らない（保存の形は同じ）。
- 既定は変えない：C# の既定（減衰 0、転がり抵抗 0）を変えると、16 場面・E2 の決定論の基準と、それを使う保存・JS のデモの hash が全て変わる。止まり方は game の選ぶ物（転がり続ける玉の game もある）なので、C# では材質の `RollingResistance`（と `ScaleVelocities`）で明示に選ぶ。
- JS の入口（cannon-es の形）は、cannon-es と同じ意味の `linearDamping`・`angularDamping`（既定 0.01：速さが毎秒 (1 − 0.01) 倍）を J24 から tick ごとに掛けている。転がり抵抗は cannon-es に無いので JS の入口には足さない。既定の減衰の球は ln(0.1)/ln(0.99) + 1 ≈ 230 s で眠りの速さ 0.1 m/s に届いて眠る（JS の検査で 230.8 s）。cannon-es と同じく、早く止めたい page は減衰を大きくする。
- 確認：spheres 場面で抵抗 0 → 1,200 tick でも 3 個起きている（前と同じ hash）、0.05 → tick 528 で全部眠る。spin 0.05 の自己試験：5 rad/s の回転が 0.83 s（理論 0.82 s）で止まり眠る。抵抗 0 は回り続ける。転がる球（probe `roll 0.05`）は 5.69 s・5.675 m（理論 5.71 s・5.71 m）。

### 13.2 drop10k（基準 P2：worker 6 で 15.6 ms、未達）

- 今（CoreCLR、tick 201〜350 の中央値）：worker 6 で 44.4 ms（S4 は 51.2／47.6）、8 で 37.2、12 で 31.7。内訳（worker 6）：解 20.7、広域 10.1（sweep 6.2）、狭域 6.2、準備 3.9、作り直し 3.1、彩色 1.7。
- 量：起きている体 9,997、広域の組 17.5 万（太らせた箱の重なり）、manifold 3.07 万、点 7.2 万のうち投機の点 5.2 万。
- 直した物：sweep が箱を体の番号で飛び飛びに読んでいたのを、並びの順に詰めた写しから読むようにした（組の集合と順は同じ、350 tick の hash が全て同じ）。sweep 6.2 → 5.0 ms、全体 44.4 → 43.0 ms。
- 残る原因：解（点ごとの scalar の行、4 substep）と、投機の点・太らせた箱の多さ。解の wide 化、投機の距離・箱の太らせ方の見直しは計算の結果（hash）を変えるので、基準の hash を更新する判断と一緒に別の作業にする。

### 13.3 P1flat の Q6（基準：600 tick で 5° 以内 950 個、未達）

- 今：600 tick で 922 個（S4 の記録は 942）。650 tick 961、700 tick 973、800 tick 988、1,000 tick 995。摩擦なしの山が落ち着くのが S3 より 50〜100 tick 遅い（S4 と同じ：彩色の解く順）。
- 直していない：解く順を変えると全場面の hash が変わる（13.2 と同じ判断が要る）。基準は緩めていない。

## 14. S6：drop10k の速さと P1flat の Q6（2026-12-20。この節は変える前・測る前に書く）

作業指示 `plans/physics-softstep-s6-workorder.md`。

### 14.1 ユーザーの決定（2026-12-20）

- 質問：drop10k と P1flat の Q6 を直すため、SoftStep の決定論の baseline（全場面の hash）を新しい結果に更新してよいか。答え：「よろしく」。
- よって、SoftStep の hash（16 場面の全 tick、E2、fe2、J24 系のデモと API の確認の hash）は新しい値に置き換える。古い値と新しい値の表を報告（`artifacts/js-physics/report-s6.md`）に残す。
- 判定の基準（§7〜§7.2 の Q1〜Q10、§10.2、§11.3 の速さの目標）は緩めない。
- 古い solver（`RigidDynamicsWorld`、`PHYDYN01`）は凍結のまま、bit も変えない。

### 14.2 基準（全て満たして合格。届かなければ値と残る原因を記録して報告し、基準は緩めない）

| # | 項目 | 基準 |
|---|---|---|
| D1 | drop10k の速さ | §11.2 の drop10k を worker 6 個（CoreCLR、§11.3 P2 と同じ測り方）で tick 201〜350 の中央値 15.6 ms 以内。worker 1・6・8・12 個の中央値・p95・内訳を記録 |
| D2 | P1flat の Q6 | 600 tick の最後の tick で、5° 以内の箱が 950 個以上（§7 の Q6：95%） |
| D3 | 他の判定を落とさない | 15 場面と drop10k、円柱・凸多面体の自己試験で、§7〜§7.2 の Q1〜Q10（Q4 のめり込み・速い衝突を含む）、§10.2 の S2・S3・S5 が、変える前（engine `79da6b9a`）に合格した項目は全て合格のまま。変える前と後の値を並べる |
| D4 | 決定論 | 15 場面と drop10k の全 600 tick の Save の hash が、CoreCLR と NativeAOT、worker 1・6・8 個で一致。300 tick で Save→Load して続けた結果も一致 |
| D5 | 速さが悪くならない | E2（§10.2 S7、worker 6）の中央値と、J24c の 1 万個が崩れるゲームの frame の p99（NativeAOT、J24c で 19.1〜19.7 ms、基準 20 ms）が悪くならない |
| D6 | 保存 | 下の 14.3 のとおり。古い保存を黙って違う結果で続けない |

### 14.3 古い保存（PHYSOFT1〜3）の扱い（2026-12-20 決定）

- 解き方が変わるので、同じ保存から続けた結果は S4〜J24c の build と bit 単位で違う。契約 ID を `engine.physics.softstep/v1 s6 float32 2026-12-20` に上げる。
- 既定では、前の契約（s4）で書かれた保存は今までどおり `SOFT_SAVE_CONTRACT` で止める（S2・S4 と同じ。message に書いた契約と、読む方法を書く）。
- 呼ぶ側が明示した時だけ（`SoftWorld.Load(bytes, SoftLoadOptions.ContinueOlderContract)`）、s4 の保存を読み、新しい solver で続ける。その時は world の `LoadedContract` に元の契約 ID を残す。結果は新しい solver の物で、前の build の続きとは違う（それを呼ぶ側が選んだ物とする）。
- 書く形（PHYSOFT1〜3 の byte の並び）は変えない。新しく書く保存は新しい契約 ID を持つ。
- 実装（2026-12-20）：`SoftSave.OlderContractIds` に s4 の ID だけを置く（s2・s3 は byte の並びが違うので入れない）。`SoftLoadOptions.None`（既定）では s4 の保存の message に書いた契約 ID と `ContinueOlderContract` を書いて止める。知らない契約は option があっても止める。`LoadedContract` は保存しない（新しく書く保存は s6）。`Fork` は写す。session（`SoftRigidSession`・`SoftFastSession`）の保存は、中の物理の保存が s4 なら `SOFT_SAVE_CONTRACT` で止まる（session には option を足さない）。自己試験 `contract-older-default`・`contract-older-continue`・`contract-unknown-with-option`。

### 14.4 接触を解く順（P1flat の Q6）

- 各 pass（warm start・bias・relax・反発）で、overflow（色に入らなかった組と、点の無い組）を先に 1 worker で鍵の順に解き、その後で色を **後ろから前へ**（色 11 → 0）解く。各色の中は今までどおり決まった block で並列。
- 理由：今来た組（箱が柱に落ちる）は overflow か後ろの色に入り、その下の組は前の色に入る。前から解くと、落ちた箱の impulse が下の箱へ届くのは次の pass で、その間に摩擦の無い柱が傾いて倒れた（P1flat の Q6 が 942／1,000 以下）。後ろから解くと同じ pass の中で下まで届く。
- 試して捨てた物：深さで色を並べ直す、重心の行を柔らかくする、傾きを止める行、点の順を pass ごとに入れ替える。P1flat は直るが、P2flat の柱が倒れずに立ち、押し戻しの位置エネルギーで Q5′ を落とした。

### 14.5 広域の箱の余白（drop10k の速さ）

- `SoftWorldSettings.AabbMargin` の既定を 0.1 m から **0.02 m** にする（投機の距離と同じ）。drop10k の広域の組が 17.6 万から 9.0 万に減り、狭域・refresh・彩色・準備が軽くなる。保存された world は保存した値で続く（設定は Save に入る）。
- 試して捨てた物：tight な箱が余白より離れていれば狭域を飛ばす（0.25 ms しか速くならず、SAT の軸と世界の軸の差で点が変わる）。投機の点を近づく速さで間引く（P2flat の Q5′ が混沌として落ちる）。4 本の manifold を Vector128 の lane で同時に解く版（scalar と bit が同じことを 15 場面で確かめたが、4 本ずつ値を集める手間が計算の節約と同じで速くならない。速くするには tick の初めに SoA（lane ごとの並び）へ詰め直す必要がある）。

### 14.6 結果（2026-12-20）

- D2 P1flat の Q6：922 → 995／1,000 で合格。D3：変える前に合格した項目は全て合格のまま（600 tick の 15 場面＋drop10k、1,200 tick の 8 場面）。floor3000fric の 1,200 tick の Q5″ は不合格（0.153）から合格（0.012）へ。drop10k の Q4 は 0.034 → 0.042 m（基準 0.05 m の内）。drop10k の Q3・Q5・Q6 は前と同じく不合格。
- D1 drop10k（worker 6 個、tick 201〜350 の中央値）：41.8 → 24.1 ms で未達（目標 15.6 ms。worker 12 個で 18.0 ms）。残る原因は解（1 worker で 47 ms、点ごとの scalar の行）、投機の点（7.1 万点のうち 5.1 万）、伸びない準備・彩色。次の手は、tick ごとに lane ごとの並び（SoA）へ詰めて解く事。
- D4：16 場面 × 9 構成（CoreCLR Vector128／scalar、NativeAOT portable、worker 1・6・8、CoreCLR・NativeAOT の 300 tick の Save→Load）の 144 run が全 tick で一致。体の状態の hash は box1・box1rot・P2flat・P2・P2fric・tower10・bounce-box・bounce-sphere・spheres で前と同じ。Save の hash は契約 ID を含むので全て変わる。
- D5：E2（worker 6 個）14.8〜15.0 → 12.8〜13.0 ms、fe2 9.2 → 7.35 ms。1 万個のゲームの frame の p99（NativeAOT）は 19.0〜19.9 ms（基準 20 ms）。
- D6：s4 の保存は既定で `SOFT_SAVE_CONTRACT`、`ContinueOlderContract` で続ける（自己試験 3 つ）。
- 新しい hash の表と測定の詳細は `artifacts/js-physics/report-s6.md`、回帰の基準は `artifacts/physics-soft/s6/baseline`（どちらも repository の外）。

## 15. 凸多面体と箱のすり抜けの修正（2026-12-20）

- 誤り：凸多面体の組の辺の検査（`HullHullGeneral`）が使う箱の辺の表（`SoftHullEdges.Box`）が間違っていた。`SoftHullEdges.FromFaces` は隣の面が同じ辺を逆向きに回ると仮定したが、`BuildBox` は向かい合う面の頂点を同じ順に並べる。12 本のうち 2 本が抜け、2 本が重なり、隣の面の違う辺があった。支えない辺の組を分離軸とみなし、深く重なる組を「離れている」として捨てていた（まれに、離れた組を触れているとした）。円柱と凸多面体の表は正しい。箱どうし・球・平面はこの表を使わない。
- 修正：辺の 2 つの面を、回る向きによらず求める。弧の交差の検査は 2 つの面の順によらない。
- 保存：凸多面体のある world（`PHYSOFT3`）だけ結果が変わるので、その保存だけ契約 ID を `engine.physics.softstep/v1 s6 convex2 float32 2026-12-20`（`SoftSave.ConvexContractId`）にする。s6・s4 の ID を持つ `PHYSOFT3` は既定で `SOFT_SAVE_CONTRACT`、`ContinueOlderContract` で読む。`PHYSOFT1`・`PHYSOFT2` の契約 ID と byte は変えない。
- 自己試験：`convex-no-fall-through`（4 形を 32 向き・id の順 2 通りで、箱・円柱・凸多面体の上へ落とす。箱を凸多面体の上へも）、`convex-sensor-all-axes`（約 6,000 姿勢で sensor の答えを、全ての面の法線と辺の外積の分離軸と比べる）、`convex-contract-older-*`。
- 結果と測定：`plans/physics-softstep-convex-box-fix-progress.md`。

## 16. S7：drop10k の速さ（2026-12-20。基準と変え方は hash を変える前・その判定の前に書く）

作業指示 `plans/physics-softstep-s7-workorder.md`（ユーザーの指示「drop10k の速さもよろしく」）。hash を変えない改善を先に入れ、その後で hash を変える変更を §14.1 のユーザー決定の範囲で入れる。

### 16.1 基準（全て満たして合格。届かなければ値と残る原因を記録して報告し、基準は緩めない）

| # | 項目 | 基準 |
|---|---|---|
| E1 | drop10k の速さ | §14.2 D1 と同じ測り方（CoreCLR、worker 6 個、tick 201〜350 の中央値）で 15.6 ms 以内。段ごとの内訳と、変更ごとの効果を記録 |
| E2 | 他の判定を落とさない | 15 場面と drop10k（600 tick）、1,200 tick の 8 場面、円柱・凸多面体の自己試験で、S6（engine `f476b449`）に合格した項目は全て合格のまま。drop10k の Q4 は 0.05 m の内 |
| E3 | 決定論 | 16 場面の全 600 tick の Save の hash が、CoreCLR（Vector128 と scalar）と NativeAOT、worker 1・6・8 個で一致。300 tick で Save→Load して続けた結果も一致 |
| E4 | 速さと確保が悪くならない | E2（worker 6）、fe2、1 万個が崩れるゲームの frame の p99（NativeAOT、基準 20 ms）が S6 より悪くならない。1 tick の確保 0 B（NativeAOT を含む） |
| E5 | 保存 | §14.3 の規則で契約 ID を決める。前の build の保存を黙って違う結果で続けない |
| E6 | 他 | SoftStep の自己試験と回帰、JS の API の確認、js-three・js-ecs-fast の template の画像が前と同じ |

### 16.2 接触の解き方の並び（hash を変えない）

- 色ごとの組を 4 本ずつ **lane の組（group）** にして、field ごとの配列（manifold 40 語、整数 9 語、点 26 語、それぞれ lane 4 本）へ tick ごとに詰め、`Vector128` で 4 本を同時に解く。各 lane の計算は scalar の行と同じ演算を同じ順に行う（FMA なし。lane を書かない所は足し算でなく選択で元の値を残す。max・min は比較と選択、符号は bit の反転、平方根は `SoftMath.Sqrt`）。色の中の組は動く body を共有しないので、色の中の順と lane の割り当ては結果を変えない。
- 色の中の組は、点の数（1〜4）ごと、その中は鍵の順に並べる（転がり抵抗のある組は最後。その組と overflow・反発は今の scalar の行）。4 本の点の数がそろい、空の点の行が減る。
- refresh で作り直す組は、lane の impulse を点の配列へ戻してから作り直し、詰め直す。最後の relax の後に全ての lane を点の配列へ戻す（反発・記憶・診断は点の配列を読む）。
- `SoftWorld.SimdMode = Scalar` では lane を使わず S6 の行で解く（同じ bit）。
- 一人で動く段を減らす（どれも結果は同じ）：彩色の間に他の worker が manifold を組の順のまま準備する。前の tick の組の番号は狭域の block ごとに二分探索で求める。overflow の遅れて点を得た組は refresh の block ごとに挙げる。worker の候補の整列は基数整列（鍵は一意）。持ち越す組（眠る body どうし）は block ごとに数え、挿す位置を二分探索して間を丸ごと写す。眠りの判定は、静かさを tick の終わりの body の block で数え、眠れる body どうしの辺だけで島を結び、眠れない body に触れる島に印を付ける（眠る島・島の番号・数は同じ）。
- 投機の距離を変えた後に足した物（どれも結果は同じ）：z の帯の箱の数え・詰めを block ごとに並列にする。組の分類（眠る・点が無い・彩色する）を狭域の block の中で行い、彩色は彩色する組だけを回る（点の無い組の置き場は block ごとの数の累積で、並列に書く）。点のある組の manifold を、狭域の block の先頭から詰めた slot に書く（点の無い組は manifold を書かない）。claim の block の大きさを段ごとに変える（積分・refresh 256、狭域・組の準備・終わり 128、lane の詰め 32 group、lane の解き 8 group）。

### 16.3 投機の距離（hash を変える）

- `SoftWorldSettings.SpeculativeDistance` の既定を 0.02 m から **0.005 m**（slop と同じ）にする。組の余白は今までどおり「投機の距離＋相対運動×dt」なので、近づく組は運動の分だけ先に点を持つ。離れて止まっている組の点だけが減る（drop10k の投機の点 5.1 万 → 3.9 万）。
- 保存された world は保存した値で続く（設定は Save に入る）。新しく作る world だけが変わる。
- 試して捨てた物：作り直しの距離（`ContactRefreshDistance`）を 0.06／0.08 m にする（refresh は 2.2 → 1.0 ms だが、0.06 m で spheres の Q5、0.08 m で P2flat の Q5′ と 1,200 tick の floor3000fric の Q5″ を落とした）。広域の余白を 0.005 m にする（1,200 tick の floor3000fric の Q5″ を落とした）。
- 契約 ID（§14.3 の規則）：解き方は §16.2 のとおり bit を変えず、投機の距離は保存された値を使うので、S6 の保存は S7 の build で S6 の build と bit 単位で同じに続く。よって契約 ID は s6 のまま上げない（前の build の保存を違う結果で続けることにならない）。これは S6 の build で書いた 300 tick の保存を S7 の build で読み、600 tick まで続けた hash が S6 の build の物と一致することで確かめる。

### 16.4 結果（2026-12-20）

- E1：drop10k（CoreCLR、worker 6 個、tick 201〜350 の中央値）は S6 の 24.1 ms → **約 15.0 ms**。S6 と交互の 8 回の中央値は S6 25.5、S7 15.4 ms（S6 が静かな時の 23.4〜24.1 ms と並ぶ回で S7 は 15.0〜15.1 ms）。他の session の負荷がある回は 15.7〜19.4 ms。worker 1・8・12 個は 63.2・13.5・11.6 ms（S6 98.7・21.4・18.9 ms）。
- 段ごとの効果（worker 6 個、静かな回）：lane の解きと準備・前の組の調べ方など 24.1 → 20.2、眠りの並列化 → 19.0、投機の距離 0.005 m → 16.6、block の大きさ → 15.9、帯の並列化と組の分類 → 15.6、manifold の slot 詰め → 15.2、lane の詰めの claim → 15.0 ms。
- 内訳（静かな回）：広域 1.5、狭域 3.7、refresh 2.0、彩色 0.7、準備 2.4、解 6.1（終わり 0.8 を含む）、眠り 0.02、積分 0.5 ms。組 7.9 万、manifold 2.7 万、点 5.8 万（投機 3.9 万）。
- E2：S6 に合格した項目は全て合格（600 tick の 15 場面と drop10k、1,200 tick の 8 場面）。drop10k の Q4 は 0.042 → 0.032 m。drop10k の Q3・Q5・Q6 は前と同じく不合格。
- E3：16 場面 × 9 構成の 144 run が全 tick で一致（CoreCLR Vector128・scalar、NativeAOT、worker 1・6・8、Save→Load）。
- E4：E2（worker 6）14.2〜14.6 → 11.7〜12.7 ms、fe2 7.5〜7.9 → 6.3〜6.9 ms（交互に 3 回）。1 万個のゲームの frame の p99（NativeAOT）は公開 SDK 19.0〜20.0、S7 19.0〜19.6 ms（物理の step 4.1 → 3.3 ms）。`falloc` は CoreCLR・NativeAOT とも 0 B。
- E5：S7 の build に投機の距離 0.02 m（S6 の保存が持つ値）を入れて 300 tick で Save→Load して続けた結果が、16 場面の全 tick で S6 の build と一致（CoreCLR worker 6、NativeAOT worker 1）。契約 ID は s6 のまま。
- E6：自己試験（CoreCLR・NativeAOT）、回帰（新しい基準 36 OK）、JS の検査 75/75（両 runtime）、js-three・js-ecs-fast の template の画像は公開 SDK と byte 単位で同じ。
- 未確認：ARM64（Mac）の Vector128 の bit。x64 の Vector128 と scalar が同じ bit であることは確かめた。
- 残る原因：解（約 6 ms。色ごとの barrier の待ちが約 0.6 ms、body の集めは lane の転置が要る）、狭域の箱どうしの切り取り（点のある組で約 490 ns）、refresh で毎 tick 約 7,900 組を作り直す事。
- 新しい hash の表と測定の詳細は `artifacts/js-physics/report-s7.md`、回帰の基準は `artifacts/physics-soft/s7/baseline`（どちらも repository の外）。
## 17. J24d：凸多面体・円柱の山が眠らない（2026-12-20）

- 症状：岩（24 点の凸包）200 個の山は、3,000 tick たっても 156〜179 個が眠らない（4 配置。Mac で見つかった台形の石の 154 個と同じ問題）。円柱の山も配置により眠らない。箱・台形の石の山は眠る（probe `pile`）。
- 原因 1（点の減らし方）：平面・凸多面体・円柱の接触を 4 点へ減らす時、面積だけで選んだ。地面の近くに頂点が 5 個以上ある岩は、浮いた投機の点（+0.013 m）を残し、荷重を受けてめり込んだ点（−0.006 m）を他の 3 点の三角形の内側にあるとして落とした。落ちた点が沈んで次の tick に最も深い点になり、組が数 tick ごとに入れ替わって揺れ続けた。
- 原因 2（ほぼ同じ選択の入れ替わり）：凸多面体どうしで、辺の軸と面の軸、2 つの incident face、平らに重なる面の上の点、最後の手段の頂点が、ほぼ同じ値の間で数 tick ごとに入れ替わった。入れ替わるたびに特徴の id が変わって warm start が切れ、法線も少し変わった。
- 修正 1：最も深い点から 0.01 m（既定の linear slop の 2 倍）以内の点を「支え」とし、4 点は支えから先に選ぶ（深さ・遠さ・面積の順は前と同じ）。支えが 4 点に足りない時だけ投機の点で埋める。
- 修正 2：組の前の点の特徴（最大 4 個）を凸多面体・円柱・平面の当たりへ渡す（`HeldFeatures`）。前の基準面・辺の軸（hold 0.002 m）、incident face（法線の cos の差 0.01）、点（深さ 0.001 m、遠さ・面積は 1.1 倍）、最後の手段の頂点（0.002 m）は、他がそれ以上よくならない限り残す。箱と箱・箱と平面・球は前の code のまま（S6 の 16 場面の hash は全 tick 同じ）。
- 変えた所：`SoftHull.cs`（点の減らし方、組の選択）、`SoftWorld.Step.cs` は `Collide` に前の特徴を渡す 3 か所だけ（解く処理・broadphase は変えない）。
- 保存：凸多面体か円柱がある world は結果が変わるので、契約 ID を `engine.physics.softstep/v1 s6 hull3 float32 2026-12-20`（`SoftSave.ConvexContractId`）にする。円柱の world（`PHYSOFT2`）もこの ID を書く（読む時は体の記録を読んでから契約を決める）。前の ID（convex2・s6・s4）の保存は既定で `SOFT_SAVE_CONTRACT`、`ContinueOlderContract` で読む。byte の並びは変えない。箱・球だけの world の ID と byte は変えない。
- 自己試験：`convex-pile-sleeps-rock`・`-frustum`（40 個の山が 900 tick までに眠る。修正前は岩が 11 個起きたまま）、`convex-contract-convex2-*`、`cylinder-contract-*`。
- 結果：`artifacts/js-physics/report-j24d.md`。箱だけの「柱」の配置（5×5 の柱に 8 段、少し傾けて置く）は修正の前後とも 3,000 tick 眠らない。箱と箱の経路の別の問題で、直すと S6 の baseline が変わるので残す。

## 18. J24d：静的な三角形メッシュと高さの場（2026-12-20）

- 入口：`SoftMeshShape.CreateTrimesh(vertices, indices)`・`CreateHeightfield(heights, sizeX, sizeY, elementSize)`（形。何個の `SoftMesh` に使ってもよい）、`SoftMesh(id, shape, position, rotation, material)`（`MaterialClass`・`FilterGroup`・`FilterMask`）、`SoftWorld.AddMesh`／`RemoveMesh`、`Meshes`。静的だけ：動かすのは取って足し直す（`SetPose` などは `SOFT_BODY_STATIC`）。sensor にはできない（`SOFT_MESH_SENSOR`）。id は体・平面・メッシュで一意。
- 高さの場：点 (x, y) は local の (x·elementSize, y·elementSize, heights[x·sizeY + y])、表は local の +z。格子の 1 区画は (x,y)(x+1,y)(x,y+1) と (x+1,y+1)(x,y+1)(x+1,y) の 2 つの三角形（cannon-es の `Heightfield` と同じ分け方）。
- 三角形の立体：三角形メッシュの三角形は、体の中心と反対の側に厚さ `TrimeshThickness`（0.1 m）の板（両面が固い）。高さの場の三角形は、最も低い点の `HeightfieldDepth`（1 m、要素の大きさ以上）下までの柱（上へ押し出す）。外周の柱の横の壁は、横から来た体を横へ押し返す。中心が面より下で三角形の外にある体は、その三角形では押し上げない（外周の壁か隣の柱が受け持つ。これが無いと、外周に頂点だけで接する三角形が壁の横の体を 1 m 押し上げた）。三角形は SoftStep の一般の凸の組（面の法線と辺の外積の分離軸、`SoftHull` の `GeneralAxes`・`ContactOf`）で当て、球は最も近い点。
- 内側の辺で引っかからない：組の法線が三角形の面の法線でない時（辺・頂点の領域）は、その辺が外の辺（隣が無い、3 枚以上で共有）で外向きか、隣の三角形が向こうへ折れる凸の辺で、法線が 2 つの面の法線の間の弧にある時だけ認める。それ以外は三角形の面を基準面にして点を作り直す。隣は頂点の座標（bit で同じ）でつなぐので、three.js の index の無い geometry もつながる。向きの揃わない隣は法線を裏返して比べる。
- 組：三角形ごとの組（key の上位は `MeshTriangleIds`＝0xF0000000 から上の三角形の番号）。broadphase は体ごとに三角形の箱の木（中央値で分ける、葉 4、同じ値は番号で決める）をたどる。`CopyTouchingPairs` は同じメッシュの三角形の組を 1 つ（メッシュの id）にまとめ、点を合わせる（span が全ての三角形の組を入れられる時。足りなければ三角形の組の数を返す）。
- ray：メッシュごとに最も近い 1 点。三角形メッシュは両面、高さの場は表からだけ。
- 上限と理由（超えたら作る時・足す時にその名前で止まる）：
  - `SOFT_MESH_VERTEX_COUNT`：三角形メッシュの頂点 3〜262,144（2^18）、高さの場は 1 辺 2〜4,096 点。`SOFT_MESH_TRIANGLE_COUNT`：1 つのメッシュの三角形 1〜262,144。理由：形を作る時間とメモリ。最大の高さの場（363×363 点、262,088 三角形）を作るのに 123〜150 ms・46.6 MB、同じ数の三角形メッシュは 112〜129 ms・73.0 MB、2 つを world に足すのに 527〜595 ms・100.9 MB（CoreCLR、自己試験 `INFO mesh-limits` の 2 回）。それ以上は 1 frame の中の作り直しが 1 秒を超えるため、分けて足す。
  - world 全体の三角形は 1,048,576（2^20）まで、メッシュは 1,024 個まで（`SOFT_MESH_TRIANGLE_COUNT`・`SOFT_MESH_COUNT`）。理由：三角形の組の key に予約した id の幅（0xF0000000 から上）と、足す時のメモリ（上の値の約 4 倍）。メッシュのある world の体・平面の id は 0xF0000000 未満（`SOFT_BODY_ID_RESERVED`）。
  - `SOFT_MESH_INDEX`（頂点でない番号）、`SOFT_MESH_DEGENERATE`（面積のある三角形が無い。面積の無い三角形は捨て、残りで作る）、`SOFT_SHAPE_RANGE`（座標・高さが ±100,000 m の外、要素の大きさが 0.005〜100 m の外、高さの場の 1 辺が 100,000 m を超える）、`SOFT_INPUT_NOT_FINITE`。
- 保存：メッシュのある world だけ `PHYSOFT4`（`PHYSOFT3` と同じ並びの後ろにメッシュの表：id、種類、最初の三角形の番号、姿勢、material、filter、形の入力そのもの）。契約 ID は凸多面体と同じ（`SoftSave.ConvexContractId`）。読む時に同じ検査で形を作り直す。メッシュの無い world は前と同じ byte（`PHYSOFT1`〜`3`）。
- 変えた所（S7 の作業と重なる所）：`SoftWorld.Step.cs` は 5 か所だけ（平面の broadphase の最後に `MeshBlock`、持ち越す組の平面の判定を `PairPlane`、filter、`Collide` の三角形の枝、manifold の material と `Anchored`）。解く処理（`Solve`・`SoftSolverData`）と体どうしの broadphase は変えない。メッシュの無い world は S6 の 16 場面・fe2 の hash が全 tick 同じ。
- 自己試験：`mesh-*`・`heightfield-*`（箱が平面と同じ高さで眠る、箱・円柱・岩が継ぎ目を平面と同じに滑る（浮き上がり 0）、球・箱・円柱が高さの場の外周の壁で静的な箱の壁と同じに止まる（`heightfield-wall-*`）、球が高さの場を転がる、山が眠る、取ると起きる、保存・続き・壊れた保存、1 と 6 worker で同じ byte、ray の両面・表）。

## 19. J24d：joint（2026-12-20）

### 19.1 入口

- `SoftJoint(id, kind, bodyA, bodyB)`：`SoftJointKind.Point`（玉継手：A の local の `AnchorA` と B の local の `AnchorB` を world で同じ点に）、`Hinge`（点に加えて、A の local の `AxisA` と B の local の `AxisB` を平行に保つ。`MotorEnabled` なら (ωA − ωB)・軸 を `MotorSpeed` にする行を足す。`MotorMaxForce` で切る）、`Distance`（2 体の重心の距離を `Distance` に保つ。押しも引きもする）、`Lock`（点に加えて、B の向きを A の向き × `Relative` に保つ）。共通：`MaxForce`（既定 1e6）、`CollideConnected`（既定 true。false ならその 2 体の組は narrowphase で点を作らない）、`Enabled`。
- `SoftWorld.AddJoint`／`SetJoint`（種類と 2 体は変えられない：`SOFT_JOINT_CHANGE`）／`RemoveJoint`／`Joints`／`ContainsJoint`／`GetJointForce`（前の tick の行の力。点の行は world の軸で B に掛かる力、Distance は X が A→B の向きの行、Hinge の角の 2 行は X・Y、Lock の角は world の軸、motor）。
- 止める符号：`SOFT_JOINT_ID`（0）、`SOFT_JOINT_DUPLICATE`、`SOFT_JOINT_UNKNOWN`、`SOFT_JOINT_KIND`、`SOFT_JOINT_BODY`（無い体、同じ体、平面・メッシュ）、`SOFT_JOINT_RANGE`（anchor・距離が world の半分の大きさの 2 倍の外、力が 0 以下、motor の速さが角速度の上限の外、Hinge の軸・Lock の向きが 0）、`SOFT_INPUT_NOT_FINITE`、`SOFT_JOINT_COUNT`。
- 上限：world に 65,536 個（`MaxJoints`）。理由：joint は 1 つの worker が id の順に解く。4,096 個（64 本の 64 個の鎖、全て起きている）で 1 tick 約 5〜8 ms（CoreCLR、自己試験 `INFO joint-limits` の 3 回：4.97・6.20・7.74 ms。他の build と重なった回は遅い）。65,536 個ではそれだけで 1 tick が 80 ms を越えるので、それより多い物は止める。
- 体を取ると、その体の joint も取る（相手が眠っていれば起こす）。足した joint と変えた joint は 2 体を起こす。

### 19.2 解き方

- 行は contact と同じ soft step の中で解く：tick の始めに準備（anchor・軸を world へ）、substep ごとに warm start → bias 付き → 積分 → relax。joint は 1 つの worker が id の順に、各 pass の contact の前と、bias と relax の pass では contact の後にもう一度解く（後の回で、着地した体の contact の impulse が同じ pass の中で相手へ届く。Lock の 2 体が 3 m 落ちて角で着地した時の誤差が 3.6 cm → 0.9 cm）。worker の数によらず同じ順なので、結果は worker の数で変わらない。
- 硬さ：hertz は substep の速さの 1/4（64 Hz・4 substep なら 64 Hz）、減衰比 5。値は自己試験（振り子の周期、鎖、扉）で決めた。motor の行は bias 無しの硬い行。
- 行の組み立て：点は 3 行を 1 つの 3×3 の有効質量で（Cramer で解く）、Hinge の角は A の軸に直交する 2 軸 b×p・b×q を 2×2 で、Lock の角は 3 行を 3×3 で。Distance は 1 行。
- maxForce：行ごとの累積 impulse を ±MaxForce·h（h は substep の時間）で切る。impulse は substep と tick をまたいで warm start する（二重の buffer を tick の受理で入れ替える。候補の tick が拒否されても前の値が残る）。
- 島と眠り：joint は 2 体を同じ島にする（動的な体どうし。静的・kinematic の相手とはつながない）。眠った島の体が、起きた体と joint でつながる時は tick の前に起こす。
- collideConnected = false：2 体の id の組を並べた配列（二分探索）。narrowphase と、tick の途中の組の点の作り直しで弾く。
- 変えた S7 の所：`SoftWorld.Step.cs` 6 か所（tick の前の `WakeJointed`、受理で impulse の buffer を入れ替える、準備の後の `PrepareJoints`、`SolveColorsCore` の始めの `SolveJoints`、bias・relax の後の `SolveJoints`、narrowphase と途中の作り直しの no-collide の検査）、`SoftWorld.Sleep.cs` 1 行（島に joint の辺）、`SoftWorld.Remove.cs` 1 行、`SoftWorld.Fork.cs`（複製）、`SoftWorld.cs`（`Describe` の joints）。joint の無い world では、どの所も今までと同じ計算（S7 の回帰 36 場面が全 tick 同じ）。

### 19.3 保存

- joint のある world だけ `PHYSOFT5`（`PHYSOFT4` を含む：その並びの後ろに joint の表）。1 つ 128 byte：id、種類、2 体の id、anchor・軸、`Relative`、距離、MaxForce、3 つの flag、motor の速さ・力、8 行の累積 impulse。読む時は数（1〜65,536）、id の昇順、2 体が在ること、値の範囲を検査し、違えば `SOFT_SAVE_INVALID`。joint の無い world は前と同じ byte。
- 保存→読む→続ける、`Fork`、`CopyStateFrom` は続きが bit で同じ（自己試験 `joint-save-*`）。

### 19.4 無い物

Hinge の角度の限界、距離の限界、ばね（cannon-es の `Spring` は page が力を掛ける）、ragdoll、joint の break（page が `GetJointForce` を見て取る）。

### 19.5 円錐とねじれ（`SoftJointKind.ConeTwist`、2026-12-26）

- 点の 3 行に、振れ（A の軸と B の軸の開きが `SwingLimit` 以下）とねじれ（`Relative` からの軸の周りの回りが ±`TwistLimit` 以内）の行を足す。限界に届いた時だけ押す片側の行。限界 0（0.001 rad 未満）は両側の行で保つ。π 以上は自由。範囲は 0〜2π（`SOFT_JOINT_RANGE`）。
- `GetJointForce` の Angular は X が振れ、Z がねじれ（振れの限界 0 では X・Y が 2 行）。

## 20. 1 つの体の複数の形（`SoftShapeKind.Compound`、2026-12-26）

- `SoftCompoundShape.Create(parts)`（`SoftCompoundPart(shape, halfExtents, offset, rotation)`：箱・球・円柱・凸多面体、`MaterialClass`・`IsSensor` は形ごと、1〜1,024 個）と `SoftBodyDefinition.Shapes(id, shape, mass, material)`。形は何体で共有してもよい。体の位置が重心、慣性は全ての形を包む箱の値（cannon-es と同じ）。凸多面体の offset はその重心の位置。
- 当たり：broadphase は体ごとの箱、届いた組だけを形ごとの箱で絞り、形の組ごとにいつもの narrowphase を使う。形の番号は `0x40000000` から取るので、体の id はそれより小さい（`SOFT_BODY_ID_RANGE`）。
- `CopyTouchingPairs` は体の組ごとに 1 つ（`PartA`・`PartB` は最初に触れた形）、`Raycast` は当たった形ごとに 1 つ（`SoftRayHit.Part`）。
- 保存：複数の形の体か ConeTwist がある world だけ `PHYSOFT6`。無い world は byte も計算も前と同じ（P2fric・spheres・tower10・floor3000fric の 200 tick の hash が一致）。
- 自己試験 `compound-*`・`cone-*`。
