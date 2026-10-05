# 可変RigidBodyと一般ECS Session

2026-10-05「つぎよろ」。一般ECS／SDK Console接続の次として、W44のBody lifetime、ID再利用、pending構造変更の完全Snapshotを進める。[事前契約](../spec/physics-mutable-session-v12.md)、長期計画§8／9、W44〜48を参照した。

## 実装

`RigidDynamicsWorld.WithBodyChanges`が独立候補を返す。残存Bodyのraw pose／velocity／角momentum、JointStateと無関係なwarm cacheを保持し、削除Bodyのcache／filter／disabled pair／CCD／kinematic targetを整理する。変更時は全dynamic Islandをwakeしてquiet countを0へ戻す。Jointに接続したBody、Plane／Mesh、最後のBodyの削除は具体的に拒否する。変更なしは完全Saveが一致する。

`MutableRigidSession`は一般RigidDynamicsWorldとschema ECSを所有する新profile。旧Capsule専用Session、ECSPHY11、SDK v4は保持する。BodyとゲームComponentの生成・削除を同じ64件FIFOへ保留し、Physics Step／pose鏡像／ECS Systems／完全Saveの候補検証後に交換する。ColliderIdは作者指定、Entity slot／generationはEcsWorldが所有する。保護Binding／Poseへゲーム側から直接書かない。

構造triggerのEnter／Exitは現在Tickで別に返し、削除前のEntity UUID／handleを含める。削除→同ColliderId再生成でも古いExitを新Entityへ結合しない。通常Dynamics triggerは次Tickの結果として返す。

`RIGSES12`は完全ECSと既存PHY*、初期lineage、固定Plane／Mesh登録、全FIFO commandを16MiB以内で保存する。保留Bodyはcanonicalな単体authoring World Saveを所有する。Restoreは初期lineage／schema／seedと固定kernelが一致する場合に可変Bodyを復元し、Plane／MeshとJoint接続BodyのUUID／handleを維持する。旧World.Restoreの意味を変えない。

## 制作と検証

公開C# APIを使う。生成したBodyのhandleは成功したStepの後にUUIDから解決する。

```csharp
using Engine.Contracts;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;

const long S = Fix64.Scale;
var floor = RigidShapeMassProperties.CreateBody(100, S,
    RigidGeometry.Box(new(4 * S, S / 8, 4 * S)), new(0, -S / 8, 0), isStatic: true);
var floorEntity = EntityId.Parse("74000000-0000-4000-8000-000000000100");
var actorEntity = EntityId.Parse("74000000-0000-4000-8000-000000000001");
var session = new MutableRigidSession(
    new RigidDynamicsWorld([floor], settings: new(new(0, -8 * S, 0), 0, S / 2, true)),
    [new(floorEntity, 100)]);
var actor = RigidShapeMassProperties.CreateBody(1, S,
    RigidGeometry.Sphere(S / 8), new(0, S, 0));
session.QueueCreateBody(new(actorEntity, "Actor"), new(actor, Continuous: true));
byte[] pending = session.Save(); // まだ未生成のBodyも完全保存される。
var resumed = MutableRigidSession.Load(pending);
var result = resumed.Step();
resumed.TryGetHandle(actorEntity, out var actorHandle);
resumed.QueueDestroy(actorHandle);
resumed.Step(); // 床Bodyは残る。古いactorHandleは再利用できない。
```

通常検証:

```powershell
eng/verify-physics-mutable.ps1 -OutputDirectory artifacts/physics-mutable/<new>
```

この検証はprivate obj／製品を使い、Buildを逐次実行する。共有package lockを変更せず、固定bundled SDKとworkspace offline cacheから解決したassets／dgspec hashを保存する。共有lockの変化は別ledgerで観測し、全Source保存点と混同しない。

## 検証状況

2026-10-05、[限定受入の原本](../artifacts/physics-mutable/acceptance-20261005-v1/report.json)がpassed。CoreCLR／NativeAOTとも各1,155検査・182 payload行／1,299,256bytesが成功し、各repeatとRuntime間で全bytes一致した。payload SHAは`d43ae2ef4a7d50c2201077adce978cc6eabba805ea6dae9bcad563f41151c27c`。

|対象|結果|
|---|---|
|Body変更|既存raw Body／非zero warm・JointState維持、削除依存整理、kinematic target継続、Sleep wake、Capsule CCDの壁位置上限を確認|
|ECS lifetime|旧handle拒否、FIFO削除→同ColliderId生成、旧／新UUIDとgenerationの構造event、未解決Reference拒否と先行clear後の成功を確認|
|失敗保持・codec|列挙例外、数値／Solver／System失敗、pending上限、最後のBody／Joint接続削除、再SHA済み長さ／UUID／UTF-8／mirror／protected owner破損の全State保持|
|可変Sessionの別PID再開|各RuntimeでTick32の保留2構造commandから128Tick、Tick160までの全Save／接触・Trigger・構造event／最終Save一致|
|旧ECSPHY11|両Runtime各341検査・163行、旧SHA `524c0344069dbac5df08ea43d98fa95d07a4d722dc6c9ac467718cc8883c6f22`を維持。各別PID128Tickも全Save／最終Save一致|

10個別report・14実process commandが全exit0。26件の全byte比較は13,630,709対象bytes。新Session2件＋旧ECS2件の計4別PID再開で、main／resumeの実PIDと128 payload行を確認した。イベントはTSVに加え、全Contact raw／ChildId／Impulse／Trigger／UUID・handleを独立のprimitive binary `MUTEVT01`へ記録する。Harness時間／allocationは物理の性能受入とは扱わない。

実行中の関連107入力とprivate製品／解決済みassets・dgspec計59fileは前後変更0。共有package lockは別ledgerへ分離し、全repo／SDK／描画の保存点認証を追加していない。検証後の文書結果追記と、generationがColliderIdではなくslot単位である表現の明確化は文書確認として分ける。

原本集計の`comparedBytes`はOrderedDictionaryに対するMeasure-Objectが値を拾わず0と表示された。各26比較の全bytes検査自体は成功しており、原本を保持して[読み直した集計とhash証拠](../artifacts/physics-mutable/acceptance-20261005-v1/reviewed-summary-post-docs.json)へ正しい13,630,709bytesを記録した。通常verifierの総数計算だけを明示foreachへ修正し、検証時script SHAとの差と、実scriptの集計ASTで5＋9＝14となる証拠を保存する。初回の[読み直し](../artifacts/physics-mutable/acceptance-20261005-v1/reviewed-summary.json)は検証後spec表現変更を検出してfailedとして保持し、変更1文を逆置換したSHAが検証時の原本と一致することを別reviewで確認した。現在の残る105入力は変更0、事後差分は集計scriptとspecの世代表現だけ。物理／ECS／Probeコードの変更やfixture再実行とは扱わない。

CoreCLRの初回preflightは最終境界fixture追加前の製品で1,120検査が成功。初回locked Restoreは並行Buildの共有Contracts／Simulation lockとAOT設定が一致せずNU1004で失敗した。原本は[初回Restore失敗](../artifacts/physics-mutable/preflight-v1/restore-failure.txt)、続くprivate lock無生成のRestoreとBuildは成功した。

## 範囲

1〜64 Body、最大64 pending、single-threadの直列呼び出し。Joint／Plane／Mesh定義は固定、最低1Bodyを維持する。任意の改竄履歴を初期状態から証明する機構ではない。SDK v4／歩行Consoleに可変Bodyを表示・Reloadする接続、Capsule地形編集、一般Joint編集、parallel／長期性能、他Target／ARM64、原W29〜48／G5全体、全旧suite／Clone／CI／正式保存点は別工程。
