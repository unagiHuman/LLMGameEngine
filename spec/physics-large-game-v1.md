# Large Mutable Game・一般ECSの制作契約

2026-10-09。[数千Body計画](../plans/physics-large-world-plan.md)の工程7.1b。独立したLarge Gameと一般ECSのCPU確認済み。93focused・55hash・6拒否を確認した。Lab／Consoleの可視接続は工程7.2で行う。結果と性能の限界は[進捗](../plans/physics-large-world-progress.md)を参照する。

## Profile・Scene

旧PhysicsMutableGame／MUTGAME1・2・3と独立した公開Gameを使う。large1000はWorld Test1024／ECS Test2048、large4000はWorld Test4096／ECS Test8192へ対応する。GameのBody容量はそれぞれ1024／4000、既定の初期総Body数は1000／4000。初期総数は保護Static Body1を含み、Plane床1はCollider・Entity・表示instanceへ数えるがBody枠へ数えない。4,000 Body＋Plane1の表示は既存4,096instance枠内に収める。

Burst recipeは共有のraw Sphere／Box、ゼロ重力・初速、WarmStart／Sleep／CCDなし。NaturalSleep recipeはSleepSettingsを明示し、通常の物理Stepからquiet／Sleepへ移行する。診断の保存patchや私有state変更を作者入口にしない。これは限定Sceneの制作接続であり、一般Joint・Controller・Hullの制作範囲や密接触の性能保証を追加するものではない。

位置は有限gridの空slotを再利用し、長時間増え続けるbirth ordinalを座標へ使わない。UUIDにはSceneの世代とbirth ordinalを反映する。collider番号を再利用してもUUIDと完全ECS handleで旧寿命を区別する。

## 操作・所有

同期batchは128／512／1000個のDynamic Bodyを一度に受け付け、次の固定Tickで全件実行する。明示splitだけは全予約を保存し、各Tickで最大256件を追加する。同期batchを黙って分割しない。予約時に全件のslot・容量を確保し、削除予約中のslotは成功Stepまで空き扱いにしない。

削除・選択・ImpulseはUUID、完全handle、colliderを照合する。削除予約と同じ寿命へのImpulse、およびImpulse予約後の同じ対象の削除は競合拒否する。純粋なWakeのAPIは設けず、外乱を与える操作はnonzero Impulseとして扱う。

Executeは受理済みGame／Sessionの私有Forkで受付・物理・ECS・logic callback・保存予算を検査し、成功後に全状態を公開する。失敗時にはTick・RNG・FIFO・予約・入力・選択・ordinalを保持する。通常StepはECSのStepChangesを使い、描画側の差分と完全保存を混同しない。

resetでGameのTick・操作数・birth ordinalを巻き戻さない。Sceneの世代を変え、新しいUUIDを作る。物理Sessionの局所Tickは新Sceneから始まり、Game Tickとは別に表示する。

## 保存・Inspect

新Gameは現在の完全RIGSES37と外側のrecipe・seed・単調clock・世代・寿命・保留操作・split予約・入力だけを保存する。全操作tapeや初期SessionをGame保存へ複製しない。専用Game予算は12MiB、旧外側のGame16MiB・checkpoint64MiB・control48MiB・wire66MiB・reply metadata512KiBは維持する。array確保前にcountとchecked longの総長を照合する。

専用LMUTGM01はversion1、payload固定196bytesと末尾SHA32bytes。live寿命44bytes、pending Create／Destroy48bytes、split予約44bytes、完全対象＋Impulse／Offset76bytesを持つ。総長は `228 + 44×live + 48×pending + 44×backlog + 76×inputs + childLength`。profile／recipeと容量表のfingerprintを照合する。

Session／Gameの公開 `MeasureSnapshotLength()` は既存の正確な計数を使い、snapshot byte配列を生成しない。Game Executeの12MiB受入検査もこれを使う。明示Saveは完全childと全外側状態を生成し、計数値と実長の一致を検査する。Game Loadは同じprofile／recipe／seedを要求する。保存から独立ownerを作る公開 `PhysicsLargeMutableGame.FromSave()` は全外部検査を行う。

外部Loadはchildの完全検査、profile・recipe・lineage・固定資産・raw Body定義・寿命・予約と入力の意味を照合する。外側のpending記録から公開Queueを再構成してchildのFIFOと完全一致を確認し、最後にGame canonical bytesを照合する。accepted Fork／通常Stepを外部Loadへ迂回させない。

工程7.3では、完全なSave writer・保存長・SHA検査が成功した結果だけを私有のimmutable byte列として再利用する。公開Saveは毎回独立した配列を返し、accepted Forkは私有結果を共有できる。すべてのExecute候補はApply前に再利用を失効させるため、選択・RNG・入力・生成予約などPoseを変えない操作も新しい完全保存を作る。失敗した候補は元ownerの結果を変更しない。外部Loadは従来の完全意味検査とcanonical照合を行い、callerの保存配列を再利用の証明にしない。

`SaveCacheBuildCount`／`SaveCacheHitCount`／`SaveCacheByteCount` は派生の読取り統計で、保存・fingerprint・標準Inspectへ含めない。Jobsや表示準備など保存外の設定は権威ある状態を変更しない。正確な保存長計数は従来経路を維持する。この再利用は同じ受理状態の繰り返しSaveのwriter費用を減らすもので、Tickごとの新状態、返す配列のcopy、外側hostのhash／checkpoint／wireを省かない。保持する最大約3.8MBのGame保存もメモリへ数える。

既存hostのbounded historyへ接続し、64Tick／64操作またはresetで保存した単調checkpoint sequenceを進める。明示Saveは現在の完全状態であり、再開に必要なFIFO・予約・入力を含む。

標準Inspectは集計と選択した1体。容量・総Body／Dynamic／Static／Sleep数、Plane／Entity数、保留／予約／入力、Game／物理Tick、workerと採用状況、変更件数を区別する。全Entityの詳細JSONを毎reply生成しない。表示は最初の全状態から開始し、以後のdestroyed→created→同寿命component changeを完全handleで反映する。

物理Step、Game受付、Save／Load、host checkpoint・wire、描画は別に観測する。短い正常確認や受理件数だけで64Hzを保証しない。Lab／Console／SDKは工程7.2／7.3の後続である。

## 最小の作者C#

```csharp
using Engine.Core.Jobs;
using Samples.PhysicsMutable;

using var jobs = new JobScheduler(4);
var game = new PhysicsLargeMutableGame(
    PhysicsLargeMutableProfile.Large1000, initialCount: 1);
game.UseJobs(jobs); // poolはcaller所有。保存しない。
static long Logic(long value, long delta) => checked(value + delta);
game.Execute(new("spawn-split", ["1000"]), Logic);
game.Execute(new("step", []), Logic); // 保護Body1＋生成256、予約744
byte[] saved = game.Save();
var resumed = PhysicsLargeMutableGame.FromSave(saved);
resumed.UseJobs(jobs);
for (int i = 0; i < 3; i++) resumed.Execute(new("step", []), Logic);
// 総Body1001。同期のspawn-batchは次Tickで1000全部を実行する。
```

`CurrentBodies` はUUID／handle／collider／slot／birth ordinalを持つ寿命値、`ImpulseCommand`／`LifetimeCommand` はその完全対象をcommandへencodeする。`Session` は独立したtrusted Forkを返し、getterから元Gameを編集できない。`LastStepChanges` は防御copyの表示用差分。一般の完全状態取得は明示getter／Saveで行う。
