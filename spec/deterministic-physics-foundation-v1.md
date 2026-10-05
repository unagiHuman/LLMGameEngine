# 決定論的複数Sphere Physics — 最初の限定実装

作成日: 2026-10-03。実測前に定める範囲。原P4 W29〜48全体の完成条件を代替しない。

## 対象と所有境界

独立したC#のtranslation-only Worldで、最大64動的Sphere、64静的軸平行Boxと任意の水平floorを扱う。既存の1sphere `SpherePhysics` とGravity GateのSave契約は変更しない。数値は既存Q32.32型、Int128中間、nearest ties-to-even、checked overflow、整数sqrtを使い、float・GPU・時計をSimulationへ入れない。

BodyIdは非zero UInt32でSphere/Box共通、重複禁止。floorは予約ID 0。入力順に依存せずID順に正規化する。Body topologyはWorld寿命中固定。同期のTick入力は一括検証・候補実行後にcommitし、拒否・範囲超過・未解消接触では旧Worldを保持する。

位置は各軸±1024、速度各軸±32、Sphere半径1/8〜8、質量1〜16、反発・摩擦0〜1。dt=1/64秒、固定4 substep、各8 velocity iterationと最大16 position iteration。全接触の貫通が2raw以下なら、残る位置反復は移動0なので決定的に打ち切る。変更前の固定16反復との全Tick raw一致を確認する。重力各軸±16。離散接触のため高速薄障害の貫通は未対応で、CCDを主張しない。

## 順序とSolver

BroadphaseはX最小値/BodyId順のsweep-and-prune、AABB全3軸判定、静的同士を除いた一意なpairを小ID/大ID順で返す。独立した全探索oracleと照合する。Sphere–Sphere、Sphere–水平Plane、Sphere–AABBを処理し、同心Sphereは+X、Box内部は-X/+X/-Y/+Y/-Z/+Z順の最短面を選ぶ。

半解析的定加速度積分（位置 += velocity×dt + acceleration×dt²/2、速度 += acceleration×dt）後、固定順序の蓄積normal impulseとtranslational Coulomb frictionを解く。反発係数は組合せの最大、摩擦は最小。法線の一致を確認して前substepのImpulseをwarm-startし、非負normal impulseとfriction上限を守る。位置を質量逆数で分配して修正し、残る貫通が1/4096を超える場合はTickを拒否する。Sphereの回転・角運動量はないため、一般剛体のrolling frictionとは呼ばない。

中心差の整数lengthが1/4096m未満の正規化では、最大成分で先に尺度を拡大してから整数lengthを求め直す。微小な斜め差を丸めたlengthで直接割り、非unit法線を生成する経路を避ける。ゼロ距離の+X規則は維持する。この追加は受理済みTickのSaveが自分のLoadへ通らない実不具合の修正。

## Snapshot

versioned little-endian binaryで契約ID、設定、Tick、全Sphere/Box定義、位置・速度、接触のBody/feature/normal/point/penetration/normal・tangent impulseを保存する。末尾SHA-256と長さ・件数・範囲・順序・接触参照を検証し、再encode同一を要求する。公開配列・bytesは所有コピー。内部状態はpadding、pointer、clockを含まない。Sleep、Joint、RNG、ID再利用、pending queueはこのWorldに存在しない。

`Load`は別Worldを生成できる。既存Worldの`Restore`は、Settings、static Box定義、SphereのID/半径/質量/材質が同じSnapshotに限定し、別topology/profileを`PHYSICS_SNAPSHOT_TOPOLOGY`で拒否して旧Stateを保持する。

## 読み取りQuery

Sphere overlapと最初のRay hitをQ32.32で返す。queryのoriginはWorld位置範囲、radiusは1/8〜8、ray directionは長さ1の誤差4raw以下、最大距離は0〜1024。SphereとAABB・floorを対象とし、同距離はBodyIdの小さい方を選ぶ。Rayが形状内部から始まる場合は距離0、Sphere/Boxの法線は-direction、floorは+Y。Raycastは離散読取で、CCD/Sweepとは区別する。解析可能な軸方向・斜め・内部・tie・missを確認し、query前後の完全Save同一を確認する。

## 主要経路と事前基準

- 解析解の定速・自由落下：正確なdyadic fixtureのraw一致。
- Sphere二体の弾性衝突：対称・運動量保存、既知軸方向の速度交換をraw許容64以内で確認。
- Narrowphase：軸方向・接触直前・同心・Box内部の定義済み接触。
- Broadphase：seed固定の多物体AABBを全探索と内容・順序照合。
- floor静止、摩擦滑り、3sphere縦積み：256 Tickで範囲内、貫通≤1/4096。安定性とraw再現性を別判定。
- 中断/完全Snapshot再開・公開コピー隔離・壊れたSaveと不正入力の失敗保持。
- Windows x64 CoreCLR/NativeAOTで各TickのSnapshot hash/raw bytes同一。ARM64・他OSは未検証。
- 性能は64sphereの限定fixtureで測定して記録する。将来の汎用Solver予算を今回の実装へ合わせて決めない。

通常確認は `eng/verify-physics-foundation.ps1 -OutputDirectory <new-workspace-directory>`。CPUのみ。全旧回帰・fresh clone・hosted CI・正式G5認証は今回の通常確認に含めない。

## 後続

一般vector/quaternion、角運動・慣性、回転Box/SAT、Capsule/Compound/Mesh、一般Manifold、Joint/Limit/Motor、Island/Sleep、filter/Sweep/CCD、World command/ID再利用、ゲームConsole連携、ARM64・長時間・性能認証を残す。
