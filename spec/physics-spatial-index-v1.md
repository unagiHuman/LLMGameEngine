# 物理Bodyの空間索引

2026-10-09。[数千Body計画](../plans/physics-large-world-plan.md)の工程3。索引は受理Bodyから再構築できる派生状態で、Saveへ保存しない。旧64／Test256の数値順・保存形式・容量は維持する。

## 接触候補

静的Bodyと移動Bodyを別のAABB treeへ置く。kinematicは移動側のproxyを持ち、通常物理のStatic同士除外は従来のIsStaticで判断する。初期構築は最長軸の中央値、同率はBodyId。小さい移動はfat boundsの内側でtight boundsだけを更新し、外へ出たleafは祖先をrefitする。各treeの一定回数のrefit後に、Sync1回当たり各tree1回まで決定論的に再構築する。

leafの証明はBody定義・位置・回転・所有Geometry参照・Static／kinematic属性で照合し、呼出元の配列参照やTickだけを使わない。Forkは受理索引を共有し、最初の変更で双方の書込を分離する。全Bodyの数値検査は従来どおり行い、索引の証明で速度や角運動量の検査を省かない。

fat boundsは探索用であり、返すpairは従来と同じSkin付きtight AABBの閉区間重なりで判定する。BodyId順へ整列した後にNarrowphaseへ渡す。layer／mask／Triggerは候補時に照合し、Joint連結と明示disabled pairだけを疎な除外集合に保持する。全Colliderの組合せで禁止pairを作らない。Plane／Meshの既存ループと各phaseの接触順・拒否診断を維持する。

## QueryとTrigger

Query側は既存のexact rational leaf boundsを外向きに丸めてunionする。物理用のSkin／丸めを流用しない。Raycastは有限線分のbounds、Overlapはsource全leafのboundsから候補BodyIdを取り、既存のexact判定・hit上限・整列規則を適用する。QueryのSourceId、自身の扱い、filter、Compound childとMesh triangleのhitを維持する。

TriggerのBody候補はStatic同士も含む。root pairだけを重複除去し、従来のBody–Plane／Body–Meshを加えてTick終端のEnter／Stay／Exitを生成する。Plane–Meshなどの新しい対象は追加しない。索引へ一時候補のposeを入れた後も、次の問い合わせで受理poseと照合する。

ShapeCast／Controller CastとCCDの全走査は今回は維持する。これらの保守的swept boundsと既存の証明拒否を確認してから工程6で個別に接続する。Queryの索引化をCCDの完了とはしない。

## 確認と残務

全探索によるtight AABB oracle、旧／新の接触・完全Save・event・途中再開、同Xの疎配置、skin境界、回転形状、Static Trigger、Fork双方の移動、生成削除後のproxy更新を小さいfixtureで確認する。索引の実branch／leaf検査数は診断として観測し、返したpair数だけで全対走査回避を主張しない。

現在の索引はSyncの全witness照合、first-writeの索引配列copy、tree traversalと最終sortを行う。Sleep代理／active集合、全Bodyの検査receipt、swept CCD、大規模profileの独立candidate予算は後続。結果と短い性能比較は[進捗](../plans/physics-large-world-progress.md)へ記録する。
