# 可変地形・Body編集のGame／Lab／SDK接続 v3

2026-10-05。ユーザーの「次よろしく」による[数値／Session v14](physics-mutable-authoring-v14.md)の制作接続。原104週W40〜48、[拡張順](physics-mutable-authoring-extension-plan.md)を参照する。以下は今回の実装・検査契約で、結果は専用進捗へ記録する。

三値 `PhysicsMutableProfile` の1 LegacyBodies／2 Joints／3 Authoringを持つ。既存bool ctorのfalse→1／true・既定→2を維持し、fresh制作factoryは3を明示する。MUTGAME3／RIGSES14／PHYLAB14／SDK7を追加し、旧Game1／2、Lab12／13、SDK5／6は元profileでSave／Load／Fork／Reset／Replayする。ライブRestoreではProfile／Contract／TickHzをexact照合する。

新primary commandは `terrain-spawn [UUID,id,Plane,nx,ny,nz,offset]`、`mesh-spawn [UUID,id,x,y,z,chunk0,chunk1]`、`terrain-destroy [UUID,index,generation]`、`body-edit [UUID,index,generation,oldKind,oldDx,oldDy,oldDz,oldMass,newKind,newDx,newDy,newDz,newMass]`。rawはlocale非依存十進数、primitive KindはSphere／Box／Capsule。Meshはcanonical PHYMESH1のBase64で最大103,880文字。2chunkは最初65,536文字、残り最大38,344、短い場合chunk1は空。wireの32引数・各64KiBを保ち、外部pathを権威tapeへ残さない。

`terrain-preset [UUID,id,Wall|Flat|Ramp]` は所有primaryへ展開してGame tapeへ保存する。Wallは+X normal／x=-2m、2triangle Flat／Rampは(-2m,1/4m,-2m)の空いたlane。Game床100／Trigger200の削除・編集をpinned方針で拒否する。Body定義のCASは値比較で、編集revisionを導入しない。UIはUUID＋完全ECS handleを保持し、同UUIDの別寿命や選択消失では解除する。

Inspectは各Bodyのraw定義／慣性・flags、Plane normal／offset、Mesh Cook hash／triangle数／local bounds／translationをcompact JSONで返す。Mesh全頂点やCook bytesをmetadataへ入れない。通常commandも実serializeで512KiBのmetadata予算をCapture前に検査し、容量不足の旧owner／image保持を確認する。Console全command入力の新profile上限は256KiBとし、wire全体／per-arg上限とは分ける。

表示Assetは保存Physicsの寸法／Cook hash／recipeから生成し、実vertex／index bytesのhashを持つ。Planeの衝突は無限、表示はhalf2mの有限quad。FrontOnlyは衝突契約で、現Rendererの片面Cullを追加したとは扱わない。GPU floatを権威Simulationへ戻さない。

Asset集合が変わる場合は独立Renderer候補でfull Captureする。metadata／最終packet／checkpointとoperationのpending書込が成功した後に、Renderer reference／owner／cached imageを公開する。未commitの孤立候補失敗は候補だけを回収し、旧owner／image／checkpointを保持して継続できる。Asset固定の位置更新は既存Rendererを使うため、Capture開始後の不確実な失敗は旧poison契約を保つ。Commit／file promotion以降、cleanupの不確実な失敗、IL Apply開始後もpoisonとする。diskとnative referenceの交換を単一crash transactionとは扱わない。

主要受入は形状・寸法・質量編集と慣性、地形生成／削除／再利用・古いfullhandle／CAS拒否、任意Capsule／実Mesh表示とRenderer交換、metadata前拒否、isolated失敗の全owner／image保持と回収、完全pendingから両Runtime別PID128Tick再開、実Console／Lab操作、CoreCLR Method／NativeAOT再BuildとSDK生成ゲームを対象にする。長期性能／安定60、controller／dynamic push／回転床、他Target、全旧suite／G5／正式保存点は別工程。

## 公開C#の最小例

Sampleのnamespaceは `Samples.PhysicsMutable`、生成SDKは `Generated.<project name>`。`Execute` はGame側のcommand入口で、DevelopmentRunner経由の制作では候補ownerとCapture交換をRunnerが管理する。直接Game APIを使う場合は作者がFork候補を成功後に採用する。

```csharp
using Engine.Contracts;
using Engine.Development;
using Engine.Physics;
using Samples.PhysicsMutable;

var candidate = new PhysicsMutableGame(PhysicsMutableProfile.Authoring);
var actor = EntityId.Parse("76000000-0000-4000-8000-000000000001");
var wall = EntityId.Parse("79000000-0000-4000-8000-000000000001");
var platform = EntityId.Parse("79000000-0000-4000-8000-000000000002");
const long one = 4294967296; // Q32.32 raw
static long Logic(long score, long delta) => checked(score + delta);

candidate.Execute(candidate.BodyEditCommand(actor,
    new(RigidGeometryKind.Capsule, new(one / 8, one / 4, 0), 2 * one)), Logic);
candidate.Execute(candidate.PlanePresetCommand(wall, 501), Logic);
candidate.Execute(candidate.MeshPresetCommand(platform, 502, ramp: true), Logic);
byte[] pending = candidate.Save(); // owned Cook / fullhandle / raw CAS included
candidate.Execute(new DevelopmentCommand("step", []), Logic);
byte[] completed = candidate.Save();
```

Body editの旧定義はcommand作成時に読み、queue時とFIFO適用時に一致を検査する。意図した編集後の別定義への戻しは新しいcommandを作る。同Body lifetimeへ同時に2件目を保留しない。Presetは配置の便宜であり、任意の接触・Joint構成の次Step成功を保証しない。

実行結果・起動例・残作業は[制作接続の進捗](../plans/physics-mutable-authoring-development-progress.md)を参照する。
