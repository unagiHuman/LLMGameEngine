# ECS・Bodyの受理ページと変更分Step

2026-10-09。[数千Body計画](../plans/physics-large-world-plan.md)の工程2初回。公開Forkの独立性、旧保存schemaと数値順、完全状態検査を維持する。

## ECSの所有

component sparse setを32slot/pageとする。Storage候補はallocator／Entity ID索引／世代／free slot／FIFO／RNG／Tickを従来通り私有copyし、component page tableだけをcopyする。ページ内のimmutable EcsComponentは共有し、最初の書込み前にその32slot配列を私有化する。copy元も後で書けるため、copy時に両ownerの書込みtokenを分離する。

Setはhandle・component・presenceの検査後に値を比較し、同値ならページを書き換えない。Sleep中の同値PoseはComponent自体の新規生成とSetComponentsも省く。Destroy／Removeは該当slotを私有ページから消し、最後の値が消えれば私有page tableからページを外す。poolは使用しない。

Jobsのwave候補は全Job開始前にownerごとに分離する。各workerは自分のpageだけを書き、Complete後にsystem宣言順・component順でmergeする。失敗時もcallbackをdrainし、受理Worldへ結果を反映しない。保存receiptの既存失効、全allocator／参照／registry／保存長検査は維持する。ページ共有だけを根拠に全体不変条件を省略しない。

## 公開の変更分Step

ECSとMutable Sessionに、既存Step／StepJobsと同じ入力・実行・検査を行う明示APIを追加する。

```csharp
EcsStepChangesResult ecsChanges = ecs.StepChanges(invocations);
EcsStepChangesResult jobChanges = ecs.StepChangesJobs(scheduler, invocations);
MutableRigidStepChangesResult sceneChanges = session.StepChanges();
MutableRigidStepChangesResult sceneJobChanges = session.StepChangesJobs(scheduler);
```

ECS結果はTick、CreatedEntities、DestroyedEntities、ComponentChanges。createdは新しい最終Entityの名前・full handle・全component。destroyedは旧EntityIdと旧full handle。component changeは同じ寿命のEntityId・full handle・ComponentId・最終Componentを持ち、nullはcomponentの削除を表す。EntityId順・ComponentId順で返す。

これは受理前と受理後の最終差分である。途中で作成して破棄したEntityは最終差分へ残らない。同じUUIDの削除・再作成では旧世代のdestroyedと新世代のcreatedを両方返す。利用側は旧寿命の破棄、新寿命の作成、同寿命のcomponent更新の順で適用する。構造eventの途中順はMutableのTopologyEventsに従来通り残る。

Mutableの差分は保留構造変更・物理Pose同期・game systemをすべて含む。通常Stepの完全EcsStepResult.Entitiesを内部で作ってから縮める経路ではない。Job完了、全候補検査、子と外側の正確な保存容量検査、差分生成の後でWorld／ECS／FIFO／Joint寿命を同時に受理する。完全結果が必要な既存Step／StepJobsは維持する。

差分は描画・表示同期用で、RNG・warm cache・Sleep等を含む完全保存ではない。権威ある保存・再開には従来のSave／Loadを使う。Game／Lab／Consoleの利用経路は後続の制作接続で選択する。

## Physicsの受理ページ

受理Bodyは32Body/pageの独立した小配列へ凍結し、Forkはページとdense読取adapterを共有する。StepのSolverは従来順の独立dense候補を作り、全検査後に旧ページとraw値を照合して変更ページだけを保持する。完全同値なら旧dense adapterも再利用する。ページは大きい旧Solver配列のsliceを保持しない。

Body、Plane、Mesh、CCD／kinematic ID、material、contact cache、Trigger、pending target、topology索引は受理後に読取または全体差替えするため共有する。現在も配列要素へ直接書くJoint定義・Joint warm state・Sleep stateはForkでcloneする。scratch／CCD cursorは新規ownerへ初期化する。公開配列は従来通り防御copyを返し、SaveJointTypesのtransport候補や編集から親Worldを書き換えない。

LastBodyPageStatisticsは受理ページの件数・変更／共有件数を示す診断値で、保存しない。dense candidateの全copy、全ページの比較、page＋denseの二重保有、全数値検査は残る。今回の基盤を全Stepのactive数に比例する処理や完全なBody COW Solverとは扱わない。

## 確認

旧／新の完全保存・event・再開を同seedで照合する。32slot境界をまたぐFork両側の変更、同値ページ共有、世代再利用、外部Save所有、worker1／2／4のwave merge・失敗drain、Bodyの変更ページ・Joint transport保存を小さいfixtureで確認する。短い性能結果と残務は[進捗](../plans/physics-large-world-progress.md)へ記録する。

## 受理済みMutable Sessionの公開Fork

工程7.1aで `MutableRigidSession.Fork()` を追加する。入口で既存の再入検査を行い、受理済みSessionからだけ独立ownerを作る。外部byte列を受理するLoad／Restoreや公開Saveの完全検査は変更しない。

ECS／Physicsはそれぞれの公開Forkを使い、Tick・RNG・allocator世代・Body／Joint状態と受理ページを既存の所有契約で引き継ぐ。固定Binding・lineage・Joint寿命辞書・保留FIFOとBody payloadは新しいcontainerへcopyする。保留commandの順序、Entity定義、全profile／容量、Joint／authoring／controller flags、次のJoint世代を保持する。immutable component値だけを共有し、cloneの再入状態は未実行から始める。

このaccepted専用入口はSave→Loadや外部decoded constructorを呼ばない。外部からの未検査状態や別lineageを内部Forkとして扱う入口は設けない。Fork後のQueue・RNG・Stepによって親のFIFOや完全保存は変わらず、親側の変更もForkへ伝播しない。Game側でこのAPIを使っても、hostの完全checkpoint生成やGame全体の保存費用がなくなるわけではない。

## 受理済みSessionの正確な保存長

工程7.1bの公開 `MutableRigidSession.MeasureSnapshotLength()` は入口で再入を検査し、既存の外側計数writer・ECS受理済み子の正確な長さ・Physicsの公開計数から、保留FIFOを含む完全保存の長さを返す。byte配列やSHAを生成しない。新Large Gameの候補はこの値と外側の固定長／寿命／予約／入力の実件数から12MiB受入を検査する。外部Loadの意味検査とcanonical照合、公開Saveの完全生成・長さ一致検査は維持する。計数値を未検査byte列の受理証明へ使わない。
