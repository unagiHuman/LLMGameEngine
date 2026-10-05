# 可変RigidBodyと一般ECS Session v12

2026-10-05「つぎよろ」。W44のBody生成・削除、ID再利用、pending commandの完全保存を進める限定契約。既存Capsule専用PHYSES10／ECSPHY11とSDK v4は保持し、一般RigidDynamicsWorldを所有する別の`MutableRigidSession`を追加する。実装予定と検証結果は[進捗](../plans/physics-mutable-session-progress.md)で区別する。

## 所有と構造境界

初期Tick0の全Body／Plane／MeshへEntity UUIDを一対一登録し、既存Binding／Pose schemaを使う。Bodyは生成・削除でき、Plane／Mesh登録は固定。Bodyは最低1体を維持し、最後のBodyの削除は`TOPOLOGY_EMPTY_BODY`で拒否する。ColliderIdは作者指定のuint、Entity slot／generationはEcsWorldが所有する。新しいBodyの初期raw状態、CCD指定、任意filterとゲームComponentをFIFOで保留する。最大64 command。生成結果のhandleはStep成功後にUUIDで解決し、未生成Entityへのhandle操作は提供しない。

構造commandを候補上でFIFO適用し、Physics Step、pose鏡像、宣言したECS Systems、ECS Tick更新、完全保存検証を完了して交換する。同Tick内の削除→同ColliderId再生成も新しいEntity handle／lifetimeとして扱い、同slot再利用時はgenerationを増やす。Jointに接続したBodyの削除は拒否する。Joint／Plane／Meshの動的編集、既存Bodyの直接pose／shape置換、Capsule controllerの地形編集は今回の範囲外。

Body変更は旧Worldを変更しない`WithBodyChanges`で候補を作る。同batchの同ID削除／再追加は拒否し、FIFOの別commandとしてのみ再利用する。残存Bodyのraw状態、JointState、無関係なwarm contactを保持する。削除Bodyに属するcache、filter、disabled pair、CCDと保留kinematic targetを除去する。構造変更時は全dynamic Islandをwakeしてquiet countを0へ戻し、速度・角momentumは維持する。変更なしは全Saveを維持する。

Tick>0のtrigger pairは新geometryで再計算し、構造Enter／Exitを構造変更前の現在Tickで返す。削除前UUIDとgenerationをeventに結合し、ID再利用後の新Entityへ古いExitを付け替えない。Tick0は既存Worldの空trigger履歴を維持する。構造eventはStep結果の観測であり、未実行commandはSnapshotへ保存する。構造境界のeventと次TickのDynamics triggerは分けて返す。

## 保存・失敗保持

`RIGSES12`／version12、契約fingerprint、初期lineage、固定Plane／Mesh対応、完全ECSWRL01、完全PHY*、全FIFO command、SHA256を保存する。最大16MiB。保留BodyはcanonicalなTick0・Body1個の既存World Saveで持ち、異なるsolverの保存や任意C# objectを受理しない。

Loadは件数／長さ／UUID／handle／保護schema／全collider coverage／Pose鏡像／固定登録／nested canonical bytesを検査する。Restoreは初期lineage、schema／seed、settings／sleep／Plane／Mesh／Jointの固定契約が一致する場合に可変Body・allocator・pending全体を復元する。Plane／MeshとJoint接続BodyのEntity UUID／handleは維持する。lineageは初期ECS＋Physics完全SaveのSHAである識別値で、任意の改竄履歴を初期状態から再証明する機構ではない。旧World.Restoreの「topology同一」契約は変更しない。

列挙途中例外、重複ID、Joint依存削除、古いhandle、数値拒否、Solver失敗、System失敗、保存予算超過はTick、ECS、物理cache、全pending、RNGを保持する。公開World／Physicsは独立した完全copy。SystemはBinding／Poseへ書けず構造操作もできない。GPU／floatはSimulation authorityへ戻さない。

## 受入

独立raw Body／cache／JointState比較、構造triggerとgeneration、kinematic pending、sleep wake、geometry／CCD、late failure保持、改竄Save拒否を確認する。両Windows Runtime・repeatで全payload bytesを比較し、構造変更とID再利用を含む別PID128Tickを全Save／event／最終Snapshotで比較する。旧ECS v11の固定SHAを確認する。

SDK v4の可変Body Console／Reload、一般Joint編集、複数controller、parallel／性能、他OS／ARM64、原W29〜48／G5全受入、全旧suite／Clone／CI／正式保存点は別の受入範囲。
