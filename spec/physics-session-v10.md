# Fixed Entity Physics Session v10

2026-10-04「次よろしく」。W44の固定Entity登録・入力・3D pose・完全保存を持つ限定Session。旧60Hz/一軸`DeterministicWorld`、旧GameSave、controller/Worldの数値と保存契約を維持する。一般ECSの全State保存やW44全体の完成とは区別する。

## 所有と登録

新`Engine.Physics.Session`は`Engine.Physics`と`Engine.Contracts`へ依存する。`PhysicsSession(CapsuleControllerWorld,IEnumerable<PhysicsEntityBinding>)`がcontrollerを完全cloneし、既存の`EntityId`（有効なlowercase D UUID）と全Body/Plane/Mesh root ColliderIdを固定一対一登録する。最大96、UUID文字列Ordinal順に所有し、重複・無効UUID・欠落・余剰colliderを拒否する。ChildId/TriangleIdをEntityとして登録しない。

controllerは1体、terrainはstatic/並進kinematic、64Hz Q32.32。v9のskin/step/carry/初期overlap拒否・失敗条件を継承する。旧world-local `EntityHandle`を別Worldへ転用せず、今回allocator、生成削除、RNG、新しいSystem実行器、SDK/Consoleは追加しない。登録変更と旧Save移行は別契約で扱う。

## 入力と結果

- `Bindings`、`Controller`、`Poses`、`PendingKinematicTargets`は独立コピー。`ControllerEntity`とnullable `GroundEntity`は固定対応表から導く。
- `SetInput(EntityId,CapsuleControllerInput)`はcontroller Entityだけに適用する。`SetKinematicTargets(IEnumerable<PhysicsEntityKinematicTarget>)`はterrainの並進kin Entityだけに適用し、同一Entity重複を拒否、batchを所有して全置換する。未知Entity、controller自身のtarget、静的Body/Plane/Mesh targetは拒否する。
- pending入力とtargetはnested controllerへ一元化し、公開viewだけをEntity宛に写像する。外側に二重のpending authorityを保存しない。入力順に依存せず、UUID順に検査し、既存WorldのCollider固定順へ渡す。
- `GetEntity(uint)`と`GetColliderId(EntityId)`で明示変換する。`GetPose`/`Poses`はBodyと有限Meshの位置・姿勢・速度・kind・kinematic flagをUUID順に返す。Meshは固定位置/identity姿勢/速度0。Planeには一意なCOM姿勢がないためpose要求を明示拒否する。
- `Step`は完全controllerの候補で進め、`PhysicsSessionStepResult`のcontroller raw結果・独立pose配列・Entityへ写像したTrigger配列を確保後にcommitする。Triggerは既存のCollider pair/event順とA/B対応を保持する。新しいEntity順へ左右を勝手に入れ替えない。raw hitのTargetId/ChildId/TriangleIdは保持し、root TargetIdは`GetEntity`で取得できる。

外部列挙・入力/target検査・geometry proof・nested Step・結果構築・Restoreで失敗した場合は、Tick、対応表、controller全State、両pendingを保持する。失敗による登録変更や入力消費は行わない。single-thread直列呼び出しの限定契約である。

## 保存

`PHYSES10` magic8 / uint version10 / fingerprint32 / uint bindingCount / uint nestedLength（header52）、UUID36 ASCII + ColliderId uint LEの登録40bytes×N、完全`PHYCTL09`、外SHA256 32bytes。最小795bytes、最大controller snapshot budget+4096bytes。fingerprintは`physics-session-fixed96-entityuuid36-controller64-pending-fullsave-v10`とv9 controller契約を結合する。UUIDのGuid混合endianやlocaleには依存しない。

Loadはhash、版、fingerprint、長さ、件数、UUID表記、strict順序、一対一/全collider参照、nested controller全検証、canonical再保存を検査する。Sessionの再帰nested保存は許可しない。Tick、pending、ground、段差途中経路はnested authorityから読む。Restoreは対応表exact一致とcontroller topology/settings一致をprivate clone上で検査して最後に交換する。Loadから別Sessionを作ることと、既存Sessionへの別登録Restoreを区別する。

## 事前受入

- 登録順の違いで全Saveが一致し、UUID/Colliderの重複・欠落・余剰・defaultを拒否する。
- Entity宛の歩行/Jump/移動床targetでv9への直接入力と位置・ground・raw結果/Saveが一致する。静的/Plane/Mesh宛target、別Entity inputを拒否する。
- Body/Mesh poseとPlane診断、GroundEntity、Trigger A/B対応、公開コピー隔離、途中失敗時の全pending保持を検査する。
- pending接地/移動床入力と段差途中から別PID128Tickの全Save/event/final一致、CoreCLR/NativeAOT/repeatを確認する。
- hash破損と再hashしたUUID/順序/参照/長さ/入力・段差状態改竄、異なるmapping/topology/settings Restoreを拒否する。
- 旧v9のraw基準と数値予算を保持する。Windows主要経路の成功をARM64/他OS、一般ECS/SDK/Console、長期性能/G5、全旧回帰/Clone/CI/正式保存点の認証としない。
