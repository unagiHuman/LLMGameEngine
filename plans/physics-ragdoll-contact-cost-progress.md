# 接触集中区間の重複幾何・Joint準備の削減

2026-10-08「接触集中時の約41ms/Tickの改善」の対象。前工程のConverged Solver・残差上限・決定性を保ち、現在の接触pairの重複準備を削減した。64Hzの1Tick予算15.625msにはまだ達していない。

## 実装

- `RigidContactWorld.BuildContacts`の現在の`Pairs(bodies)`で両root AABBの重なりが成功した時だけ、内部`BetweenOverlappingRoots`へ渡す。Geometry付きの単体Sphere／Box／Capsule同士はroot boundsとleaf boundsが同じなので、後者の再計算・再比較と2つのLeaf arrayを省く。
- 公開`RigidShapeCollision.Between`は元のleaf bounds検査を維持する。内部入口も両Bodyの検査、同ID拒否、ID正順、Skin64raw、child0、pair256上限とSortを保持する。Compound／Hull／Geometryなしのpairは従来経路へ戻る。Plane／CCDの専用collectionは変更しない。
- rootのLeaf生成を共通化し、Capsule半長0→Sphere、Dimensions.Xのみ、現在Pose、子IDとHull参照を保持する。前反復や前TickのAABBを持ち越さない。
- Joint FrameはGeometryに既存の完全Quaternion一致・成功した行列memoを使う。Geometryなし／Legacy診断は従来経路、A行列→A anchor→B行列→B anchorの順を維持する。memoは検査結果や保存authorityではない。

反復上限、PGS順、誤差上限、接触生成の数値式、Scene、保存schema、旧／新modeの選択は変更していない。一般Joint位置の並列化や反復数を減らす変更ではない。

## 必要な確認

Windows x64、SDK10.0.401／CoreCLR10.0.12、Sampleと必要な依存のみRelease Build、警告0／error0。

[専用接触oracle](../artifacts/ragdoll-contact-cost/contact-oracle/report.json)は110確認passed。公開Between／AgainstPlaneの全接触recordとWorldの全接触を直接比較し、6primitive組合せ、ID逆順、一般3D回転、64／65／129raw境界、Capsule半長0、Compound／Hull／null／Plane fallback、Static検査、Test256のindex64以降のpairを確認した。入口はSample DLLの`--verify-contact-broadphase --output <new>`。

[集中窓](../artifacts/ragdoll-contact-cost/late-after/report.json)は受理済みTick112から113〜114をwarm、115〜122の8Tickを計測、raw World／共有ECS Session／Gameの逐次・4workerで175確認passed。全Tickの数値保存・接触／Trigger eventと受理済み原本が一致。Gameのeventは取得できず比較対象外。[旧mode短窓](../artifacts/ragdoll-contact-cost/compatibility-old/report.json)も受理済みTick64から同じ6route・175確認passed。

[混在Scene](../artifacts/ragdoll-contact-cost/scene-after/report.json)の既存128Tick確認は581確認passed。前工程の受理済み原本と全128のstate／event hashが一致し、逐次／4worker／途中再開・ECS失敗元pair保持、Joint残差上限・全反復1886／最大99も一致した。失敗guardや許容値を緩めていない。

今回のKernel変更を対象に上記CPU確認だけを実施した。成功済みの旧mode全446確認、可視Lab／Console／GPU、全旧回帰・Native／CI・soakは反復していない。

## 同条件の短い性能比較

改善前Productは開始commit `7f92b49`の3Physics sourceを私有directoryへ取り出し、Engine.PhysicsのCompile itemだけ置換してBuildした。改善後は通常のSource Build。ほかのEngine依存・設定は同じ。両ProductのDLL／設定hash、baselineのsource blob／override条件を保存する。既存の全Legacy準備flagによる比較ではない。

Tick112の同じcheckpointから、別processを逐次実行し`DOTNET_TieredCompilation=0`で2warm＋8timed。Stepには数値World・ECS mirror・所有pair検査／encodeを含む。外側のSave／event encode／hash／disk／GPUは時間外。raw routeだけphase timingが有効。[改善前](../artifacts/ragdoll-contact-cost/late-before/report.json)／[改善後](../artifacts/ragdoll-contact-cost/late-after/report.json)。

|対象|前 中央値ms|後 中央値ms|前 最大ms|後 最大ms|
|---|---:|---:|---:|---:|
|共有World＋ECS、逐次|36.30140|30.13395|41.9662|32.3120|
|共有World＋ECS、4worker|36.29910|28.55365|47.2400|32.2188|

この短窓の中央値は逐次約17%、4worker約21%減。8Tickのall-thread managed割当は逐次83,540,728→81,721,760bytes、4worker84,766,536→82,947,656bytesで各約1.82MB減。単一大IslandのJoint位置は逐次で、worker一般速度改善を認証しない。rawの位置phase平均は24.3363125→18.7899625ms、内訳Joint9.4368125→7.284925／geometry10.16385→7.62280ms。平均を全Step中央値へ加算しない。

通常tieredのSceneは32warm後のTick33〜128を記録した。今回の改善後は逐次中央値8.55500／最大37.0363ms、4worker中央値8.42370／最大36.5301ms。改善前runは中央値28.12025／18.74035、最大114.6517／134.7472msと大きく変動し、前工程の約41msを再現しなかった。そのrunから大幅な性能比率を主張しない。前工程最大41.4938／41.2434msと今回の最大値は別runの観測であり、直接の改善率ではない。短窓の固定JIT比較、通常tieredの集中96Tick、描画／IPC込みの長期64Hzを分けて読む。

## 記録・整理と残る費用

原本は[比較](../artifacts/ragdoll-contact-cost/comparison.json)、[Source](../artifacts/ragdoll-contact-cost/source.json)、[Products](../artifacts/ragdoll-contact-cost/products.json)、[整理](../artifacts/ragdoll-contact-cost/cleanup.json)、[完了](../artifacts/ragdoll-contact-cost/completion.json)。今回のBuild／obj／CLI／baseline source overrideと、元の受理済み原本と同一の重複checkpointは削除する。共有工具・NuGet供給、元の受理済みcheckpointと小さいreport・比較結果は保持する。

解決済み削除範囲とreparse、8つの重複checkpointのSHAを確認し、744 file／199,929,593 bytesを削除した。比較に大きな時間変動が出た改善前reportもそのまま残し、結果を選別して改善率を大きく見せない。

次の主費用はJointと接触の位置連成、残るCapsule接触計算と割当。Capsule Segmentの成功行列peek再利用はread-only候補で、Leaf struct増加の費用があり今回未採用。安定実時間64Hz、任意rig／複数ragdoll、長期／描画込み、Native／他Targetは未達・未確認のまま扱う。
