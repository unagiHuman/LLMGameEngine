# Large WorldのCapsule／Hull／Compound確認範囲

2026-10-09。[数千Body計画](../plans/physics-large-world-plan.md)の工程6.4。[容量37](physics-large-scale-v37.md)のPHYSCL37は、既存のCapsule・ConvexHull・CompoundとHull子を保存できる。新shape APIやcodecを追加せず、実際の混在Step・完全保存・資産予算を確認した。[結果](../plans/physics-large-world-progress.md)に試した構成と未達範囲を残す。

## 作者入力と容量

RigidGeometry.Capsule、RigidConvexHull.CookとRigidGeometry.ConvexHull、RigidShapeChild配列によるRigidGeometry.Compoundを共有immutable資産として使う。RigidShapeMassProperties.CreateBodyでBodyを作り、Worldに明示Test1024／Test4096を渡す。Hull頂点32、Compound子8、子ID・nesting・重心の既存検査を維持する。Body数を増やして資産上限や容量を黙って広げない。

```csharp
var hull = RigidGeometry.ConvexHull(RigidConvexHull.Cook(vertices));
var bodies = Enumerable.Range(0, 1000).Select(i =>
    RigidShapeMassProperties.CreateBody((uint)i + 1, Fix64.Scale,
        hull, positions[i]));
var world = new RigidDynamicsWorld(bodies,
    scaleProfile: RigidWorldScaleProfile.Test1024);
byte[] saved = world.Save();
var resumed = RigidDynamicsWorld.Load(saved);
```

配置と速度・角運動量、各assetとglobal contact／candidate／保存の独立予算は従来どおり検査する。World子16MiBはBody4,096を受理できるという理由だけで増やさない。例のvertices／positionsは合法な作者入力が必要で、重い密集や4,000 Hullの64Hz性能を意味しない。

## 確認した構成

小6Body＋Planeで、Dynamic Capsule対Static Sphere、Dynamic cube Hull対Static Box、Dynamic Hull2子Compound対Static SphereとCapsule床接触を独立配置した。公開Between／AgainstPlaneの全対象を列挙するoracleとWorldの全contact struct・順を照合し、2Tick、完全Load、Fork一方の変更、worker1／2／4のSave／event一致を確認した。

大きいSceneはSphere、Box、Capsule、8頂点cube Hull、Sphere2子Compound、Hull2子Compoundの共有6形状を2m間隔・Y4mへ周期配置した。1,000／4,000は全Dynamic、重力・速度・角運動量0、無接触の各1正常Tickと完全codecを確認し、保存は340,123／1,361,123bytes。小oracleを4,000の全対narrowphase再実行へ拡大していない。

32頂点prism Hull8子を共有する最大Compoundは1Bodyで7,330bytes。親1Bodyへ2,355Bodyを追加する候補2,356Bodyは16,781,995bytesとなり、16MiBを超えるためWORLD_SCALE_SNAPSHOT_LENGTHで拒否した。親のTick・1Body・Geometry参照・完全bytesを保持する。大きい成功Loadやdense Solverを実行して容量拒否を検査する必要はない。

## 残る境界

Hull33頂点、Compound9子、nested Compound、65rawの不正重心の旧拒否を保持した。Large RagdollはWorld全Bodyの既存profile検査でHull／Compoundを拒否するため、骨へ対応させない遠隔Static HullもRAGDOLL_WORLD_PROFILE_UNSUPPORTEDとなる。今回これを黙って広げない。

大規模密接触・一般CCD・大規模ControllerのHull terrain・RagdollのHull混在、Game／Lab／Console／SDKでの全形状制作、一般64Hzは別工程。工程7の初回大量生成GameはSphere／BoxとPlaneを対象にする。
