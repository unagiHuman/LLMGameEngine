# 固定terrainの単一Large Capsule Controller v37

2026-10-09。[数千Body計画](../plans/physics-large-world-plan.md)の工程6.3。明示Test1024／Test4096のWorldで、単一のupright Capsule actorと固定Sphere／Box・Planeを試す。実装・必要な確認の結果は[進捗](../plans/physics-large-world-progress.md)へ記録する。

## 明示入口と対応範囲

```csharp
var controller = CapsuleControllerWorld.CreateLargeWorld(worldAtTickZero,
    new CapsuleControllerSettings(actorBodyId));
controller.SetInput(new(new PhysicsVector3(xRaw, 0, zRaw), jump));
var result = controller.Step();
byte[] save = controller.Save();
var resumed = CapsuleControllerWorld.Load(save);
```

`CreateLargeWorld`は明示Large flagを持ち、WorldのTest1024／Test4096を要求する。actorは唯一のkinematic、Geometry Capsule、固定の直立姿勢・角運動量0とする。その他のBodyはStatic Sphere／Boxで、rawまたは対応するGeometryを使う。Plane・filter／Materialを維持する。他のkinematic、Dynamic、CCD、Joint、Sleep、Mesh、安定化・高度Joint・特殊Controller政策は初回で対応させない。

完全な現在Stateから再構成する場合は`ResumeLarge(world, settings, state, pendingInput)`を明示的に使う。ground、step certificate、速度・履歴・保留入力を検査し、不整合を補修して受理しない。旧constructorと`Resume`は従来のScale拒否を維持する。

Query用Worldと、一時的にsupportを除外するcollision設定にも、新経路の元World profileを引き継ぐ。64Body／96filterの旧既定容量へ戻さない。これを一般ShapeCastの全target探索の高速化と区別する。

## 所有と保存

new flagは成功Step、受理状態の独立copy、Load、同Tick topology更新へ引き継ぐ。topology更新はScale一致、Settings・Tick・actor等の検査を行い、必要な再probeでstep certificateを破棄する。Restoreはflag／profile／Settingsと完全World topologyを確認し、失敗時は元World・State・pending inputを保持する。

|新経路の容量|Test1024／Test4096|
|---|---:|
|Body|1,024／4,096（actorを含む）|
|World子payload|16MiB|
|Controller全体|16MiB＋512bytes|
|Query hit／移動hit／Slide／StepTicks|8,192／32,768／4／64（従来どおり）|

`LargeWorldEnabled`／`ScaleProfile`／`BodyCapacity`／`WorldSnapshotByteCapacity`／`SnapshotByteCapacity`で選択と実上限を取得する。新`PHYCTL37`はversion37、44byteからprofile・Body容量・World子bytes・全体bytesの4値を保存する。Settingsの開始は60byte、保留なし・step certificateなしの固定payloadは212byte、digest込み244byte。追加の保留入力とstep certificateを含めても既存の数百byte範囲内である。専用契約のbase hashと全宣言値のexact little-endian値をfingerprintへ含める。

子は同じprofileの`PHYSCL37`として全検査し、Loadではheader／profile／limits／child長、完全Stateとcanonical reencodeを確認する。旧`PHYCTL09`のwriter／fingerprint／子容量と拒否順は維持し、`PHYKIN08`の上限を一般拡張しない。

新形式の最小は634bytes（唯一のCapsuleを含む子390byte＋固定244byte）。保留入力25byteとstep certificate84byteを加えたController metadataの最大は353byteで、512byte予算内に収まる。

## 必要な確認と後続

旧小sceneの完全bytes・移動と拒否、大規模Sceneの同じ近傍terrainによる小scene参照、ground／wall／step／pending、独立所有と同Tick再probe、完全保存再開・profile／flag／header不一致の状態保持を確認する。新1,000／4,000 terrainの短窓は新ownerだけを測り、存在しない旧大規模Controllerとの性能比を作らない。

一般Controller Castは既存の全target探索が残る。Dynamic／回転床／Joint／複数Controller、Mutable wrapperと一般ECS／Game／Lab／Console／SDKへのこのControllerの直接接続は別工程。固定terrainの容量対応を一般の移動床や大規模64Hzの完成扱いにしない。

## 限定された空の位置反復

工程6.3.1では、Large2/3の全BodyがIsStaticである通常serial position phaseに限り、初回の完全ContactsForが成功して空なら残り15passを省略する。kinematicはIsStaticとして物理接触から除かれるが、移動のAdvanceKinematicと厳密なBody検査は従来どおり各substepで先に行う。両Staticのphysical pairとStatic対Planeは既存builderで除かれるため、Joint／Activity／CCD／特殊policyがない同一入力への残りpassは無作用になる。4substepごとに証明し直し、Tickを越えて接触空の証明を保存しない。

旧profile／Legacy preparation／scheduler付き／Sleep／Joint／Mesh／CCD／manifold／安定化／高度Joint／JP64／特殊Controller政策・回転rateは元経路。最初のContactsForの検査順、logical16、終端ContactsForの残差・後続全State／kinematic・Triggerを維持する。Triggerはphysical contact空でもEnter／Stayを生成するため省略しない。

LastStaticEmptyPositionIterationCountは正常Tickで残りpassの省略数を公開し、4substepなら60になる。公開World Forkは派生観測値を引き継ぎ、idle shortcutは0、失敗Tickは前の公開値を保つ。Save／fingerprintには含めない。ControllerのWorld getterは既存の完全codecによる独立copyで、派生counterをauthorityへ変換しない。
