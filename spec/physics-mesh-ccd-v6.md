# 静的Mesh CCDとCapsule外周配置 v6

2026-10-04の依頼「Mesh CCDとCapsuleの一部境界配置に対応して」の実装・事前検証契約。長期計画§9、W35/36/42/43/44/47、物理分岐A6/A11の限定追加。実測結果は別の進捗へ記録する。

## 公開範囲

`RigidShapeSweep.AgainstMesh` / `AgainstMeshCandidates(ContactBody, RigidStaticMeshCollider, durationRaw)` は静的translation-only MeshへのSphere、Box、Capsule、flat Compoundの回転sweep。GeometryなしSphere/Boxも受理する。Cook/BVH/1024 Triangle・16 collider・64 body・64 Jointの既存上限は保持する。dynamic/回転Mesh、kinematic、filter、一般ECS、Mesh対Meshは対象外。

`RigidDynamicsWorld(..., meshes: ..., continuousBodies: ...)` はMesh CCDを有効にする。dynamic Joint closureとimpact target wakeへ接続する。Meshはzero DOFで、静的Meshを共有するだけではIslandを連結しない。Meshなしの旧CCD・Snapshot契約を維持する。

## 数値と失敗境界

全authoritative計算はQ32.32/BigInteger。有限zero-thickness Triangleへのsupport/GJK距離を用い、曲面には有限segment/triangleの有効なwitness上界を使う。距離下界は独立support planeから得る。非回転supportで、guard1024rawを越す固定平面の分離と非closing並進を証明できる場合は全残経路を除外する。COM経路＋全姿勢のradial boundでBVHを検索し、全child/triangle候補をWorld closing検査まで保持する。内部辺/頂点への横向きcurve normalは丸め前の有理difference×planeで除外し、近乎平行のdot閾値によるghostを防ぐ。`AgainstMesh(..., continuousSeams: true)`はこのCCD用の継ぎ目検査を公開し、既定の離散経路は従来値を保持する。

curveのconservative advancementは、現在の固定support方向に対する並進・centreline端点の回転射影に、全残時間の`|omega|²*supportRadius*remaining`と既存guardを足した速度上界も使う。normalized Eulerの固定軸角速度は`|omega|/(1+|omega|²*t²/4)`以下であり、全方向の既存速度上界との小さい方で進める。丸め誤差の証明は速度項だけでなく、距離下界から引いた1024rawの空間marginを合わせて使う。Boxの探索とMeshなしの全経路は既存上界を保持する。

既存CCDのGJK64 / conservative advancement64 / bisection32、guard1024raw、ProximityBand4096raw、fraction bracket・最小時間・8 impact batch・固定4substep/12velocity/16position、速度/角速度/Impulse予算を保持する。返すTOIは数値的な近接帯候補で、厳密physical first-touchではない。FrontOnlyは有限witness側を検査し、初期背面の全経路除外は証明できた場合だけ行う。背面候補後の前面到達を証明できない場合は`MESH_SWEEP_SIDEDNESS_PATH`で拒否する。CCD指定/Joint closureのcurveで、非回転support・純winding外向き並進・現normal非closingを証明できる場合は背面から出る際の誤った位置排出を省く。Boxと非CCD bodyにはこの除外を適用しない。未証明の回転非closing近接、rank/反復/深い初期重なりは既存の明示拒否を維持する。

同時接触は有限manifoldを回収し、機械的に同じ行を統合する。最大32 normalを超える場合は拒否。Jointでprojectした対称metricから固定順のpositive独立basisを選び、解いた後で元の全normal行にrestitution速度の不等式を確認する。省略した依存行も検証し、未成立は`MESH_CCD_FULL_NORMAL_RESIDUAL`で拒否する。basis外の摩擦行は加えない。normal応答が成立しても一般摩擦の厳密解・全姿勢の可解性は約束しない。

Mesh CCDではMesh支持位置のtargetを2048raw、activationを0にし、旧離脱帯と整合させる。Meshなし/CCDなしのtarget/activationは保持。Jointの有無によらず全dynamic位置Applyの累積translation＋回転boundを1/4096m/substepまで監視する。これは厳密な角/辺の非貫通証明ではない。予算超過は`JOINT_CCD_POSITION_PATH`。失敗したStep/RestoreはTick・body・cache・JointState・SleepStateを全て保持する。

Mesh CCDのSleepは、速度ゼロ後の有限Mesh接触にも位置target2048raw以内を要求する。片面を背面から退出するために外向き速度の証明が必要なbodyは、この数値停止帯に到達するまでquietを成立させない。Save/Load/Restoreでもquiet counterがnonzeroの島へ同じ条件を検査し、不成立は`ACTIVITY_MESH_STOP`で拒否する。

## Capsuleの外周

旧coplanar patchの被覆されたendpoint projection経路を保持する。従来拒否していた外周をまたぐ配置には、有限segment/triangle prismのfacet witnessを列挙する。内側継ぎ目を外周facetにしない。全patchのMinkowski頂点に対するsupport条件と、実際に丸めた退出translationの`A>=0 && A²>=radius²|M|²`を確認する。convex patch外周と証明可能な一部concave配置が対象。埋もれたfacet/穴の局所nearestを退出方向として無条件採用しない。証明のない配置は`MESH_CAPSULE_PATCH_SUPPORT`で拒否する。

## 保存・互換

Mesh worldは`PHYMESH6`/version6。Cooked Mesh、全body/geometry/cache/Joint/continuous IDs/Sleepを従来同様に含む最大3MiBのcanonical SHA付き保存。Cook形式は変更しない。旧`PHYMESH5`は歴史的fingerprintと全canonical検査でCCDなし保存を受理し、再Saveはv6へ移行する。旧5と再Saveの全bytes一致は約束しない。Meshなしの旧payloadは固定SHAで回帰検査する。

## 検証方針

有限面/辺/頂点/穴、parallel Capsuleの複数Triangle同時応答、Joint closure、外周の独立幾何oracle、旧5の実保存読取、新6の完全復元と128Tick別PID suffix、失敗保持をWindows CoreCLR/NativeAOT/repeatで確認する。raw同値と物理・幾何goldenを別に判定し、oracle budgetや反復を失敗に合わせて拡大しない。新しい専用出力へ原本を保持する。可視Labは実Vulkanの表示/入力Save/Replayを限定確認し、性能/物理Present/他CPU/OS/G5/全旧回帰/正式保存点の認証とは区別する。
