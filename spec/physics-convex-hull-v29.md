# 決定論的 ConvexHull v29

2026-10-08の続きで[Controller・Compound Hull v30](physics-hull-controller-v30.md)を追加した。以下は単体Hull29の契約と当時の限定範囲を記録する。

2026-10-07。テスト制作向けの単体凸剛体。Managed C# / Q32.32 と整数有理演算を使い、Sphere／Box／Capsule／Plane／静的Triangle Meshとの既存物理へ接続する。Cylinder・Heightfield・動的凹Meshは今回の対象外。

## 制作API

```csharp
long s = Fix64.Scale;
PhysicsVector3[] points = [new(s,0,0), new(0,s,0), new(0,0,s), new(-s,-s,-s)];
var hull = RigidConvexHull.Cook(points);
var geometry = RigidGeometry.ConvexHull(hull);
// 作者の原点を置きたい位置＋元頂点の質量中心。BodyのPositionはCOM。
var body = RigidShapeMassProperties.CreateBody(1, s, geometry,
    new PhysicsVector3(0,2*s,0) + hull.SourceCenterOfMass);
var world = new RigidDynamicsWorld([body], [new(100,PhysicsVector3.UnitY,0)],
    new DynamicsSettings(new(0,-2*s,0),0,s/2,true));
var query = RigidQueryShape.FromBody(body);
var hits = world.Queries.OverlapAll(query, RigidQueryFilter.Excluding(1));
world.Step();
var restored = RigidDynamicsWorld.Load(world.Save());
```

入力は4〜32点（重複・内部点を含む）、作者座標とCOM中心化後の座標は各成分±4m、外接半径≤8m。raw整数の厳密な支持平面検査・平面内凸境界から閉じた多面体を生成する。入力順と重複に依存しない頂点・面・実edge順を固定し、内部点と面内の不要点を除く。浮動小数点やAABBによる形状代用は行わない。

体積積分でCOMを求めてRNEで中心化し、uniform densityの全3×3慣性と逆慣性を生成する。退化体積、閉鎖性、範囲、正定値・既存逆行列残差の不成立は具体的な拒否コードを返す。極端に薄い形状を全て受理する契約ではない。Body質量1〜16kg・速度／角速度等の既存上限は維持する。

`Vertices`／`Triangles`はコピー。元の配列・公開コピーを変更しても形状は変わらない。`SourceCenterOfMass`はCook入力から差し引いた作者向けoffsetで、形状の等値判定・Simulation Stateへ含めない。保存は中心化済み頂点を所有し、復元したHullのこのoffsetは0。`FromCanonicalVertices`は中心化済み・昇順・境界頂点のみを検査して復元し、再中心化しない（COM残差は各成分64raw以内）。

## 接触・Query・保存

`RigidConvexHull.Save()`／`Load(bytes)`は独立Assetの`PHYCVXA1`（最大816bytes）。Cook契約fingerprintと中心化済みcanonical頂点を保存する。Queryだけの形状には`RigidQueryShape.ConvexHull(center,hull,orientation)`も使える。

Hull同士／Boxはfaceと実edgeのSAT・面clipping、Sphere／Capsuleは有限凸境界を使う。Plane／静的Meshの接触、full tensorの角Impulse・摩擦・warm cacheを既存Solverへ接続する。接触featureはcanonical Hull要素に基づく。Hullは閉じたsolidで、静的Meshの表面だけの意味と区別する。

RaycastはHullの平面境界、Overlapは実凸形状を扱う。既存All／Try／Any／Write、filter・Entity所有者への接続は同じ。純並進short Castは各成分±1/8m・姿勢norm8raw・4096rawの近接帯という既存契約を維持する。Hull supportと外接半径を既存限定CCDへ接続し、既存iteration／certification失敗を明示拒否する。任意長距離・全角運動のTOIを保証しない。

Hullを含む内側shape保存は`PHYCVX29` version29。Cook／接触／Query／Sweep契約を専用fingerprintへ追加し、中心化済み頂点からmass・face・edgeを再構築する。Hullを含まない`PHYSHAP2`と旧fingerprintは維持する。Hull頂点32点のgeometry payloadは800bytesで既存最大値内。全State／cache／Joint／Sleep／filter／material等は既存外側保存へ接続し、canonical再保存を検査する。

一般`MutableRigidSession.QueueCreateBody`でHullのpending生成を所有し、Step境界でECS世代／Pose／Queryへ接続できる。source SDK9も同じ公開Engine.Physics APIを参照する。既存primitive CAS編集とControllerのprimitive限定profileはHullを具体拒否する。CompoundのHull子は未対応で拒否する。

高速な平面衝突は`contactManifoldCcd:true`で面の複数接触を応答へ使う。J11b 以前の単一点CCDには角で大きな角Impulseを生み、32m/sの小Hullで角速度上限を超えてStepを拒否した記録がある。2026-12-18 ユーザー決定（J11b）。作者入力だけで 16 rad/s を超える場合は入口で拒否する。solver・積分の結果は [回転 v0](physics-rotation-v0.md#j11b) に従って 16 rad/s 以内に切り詰める。上限を緩めず、モードと確認範囲を明示する。初期の回転接触が離れる一方で別頂点が接近する条件は、全頂点の速度上界を検査し、継続を解けない場合にSHAPE_SWEEP_INITIAL_ROTATION_PROXIMITYで原子拒否する。一般Hullのこの近接継続回復は後続。

## 可視Lab

```powershell
pwsh -NoProfile -File eng/engine.ps1 physics lab --output artifacts/my-hull-play --scenario ConvexHull
```

専用シナリオでCook済みtetrahedronの実triangleを表示する。固定Stateから描画へ一方向に変換し、Pause／Step／Impulse／Save／Load／Replayは既存ordinary Lab操作を使う。汎用Hull頂点エディタ、Controller上のHull支持面・移動床、Compound子への対応は後続。

検証記録は[進捗](../plans/physics-convex-hull-progress.md)。テスト利用の確認と出荷／他CPU認証は区別する。
