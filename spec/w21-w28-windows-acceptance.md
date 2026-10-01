# W21〜W28 Windows Reload Alphaの試験前受入

2026-10-01、ユーザーのW21〜W28実行依頼に対する事前基準。W20保存Source `bae20ca11bbaf8cc0b1c4b8ac85cb2bcbd45a07e`を基点とし、原計画・既存golden・W20 Frame/Checkpoint契約を変更しない。新しい限定Gameplay Host契約を使用する。Windows x64でCoreCLR/NativeAOTを測り、他CPU/Platform、一般ECS World Snapshot、任意C#編集、watcher/UI体験を完了扱いしない。

## Host State / Data / Schema

Hostが安定Entity/Component ID、整数FieldId付きraw値、SchemaVersion/descriptor、Tick、入力cursor、revision、CodeEpoch/SimEpoch、branch親/変更Tickを所有する。Reload可能な処理は固定static `long Step(long stateRaw,long deltaRaw)`でStateを持たない。永続Host Stateへreload AssemblyのType/instance/delegate/generic storageを置かない。Q32.32/checked加算を使用し、描画floatを戻さない。この限定Hostは乱数・allocator・jobを持たず、汎用World Snapshotと呼ばない。

Data transactionはexpectedRevision、reason、最大16のFieldId/new raw、TxIdを持つ。queue時は稼働State不変、次Tickの処理直前に候補copyを検証して全交換する。理由・全旧値/新値・適用Tick・revision・拒否理由を保存する。Undoも新しいtransactionとして境界適用し、対象revision不一致を拒否する。途中invalid、unknown/duplicate FieldId、stale、overflow、stale Undoで全値/epoch/稼働コードを保持する。例外となったGameplay TickもStateを半更新しない。

LayoutはFieldId identityと名前/layoutを分離。renameは同FieldIdの値保持、addは明示default、removeは失われるField一覧を記録する。型/数値契約/schema不一致は明示migrationまたは明示Resetのみ。全buffer/schema/candidate codeの検証完了前に稼働版を交換しない。途中migration失敗で旧State/descriptor/code/epochを保持する。Snapshotは全限定Host Stateと入力binding/content hashを持ち、schema/FieldId/numeric/input/hashの破損を拒否する。

## CoreCLR Code / ALC / Restart

固定SDK10.0.401のRoslynを使用。限定body変更は実EmitDifference/MetadataUpdater.ApplyUpdate、PE/PDBと全delta/diagnosticsを保存。同PID/MVID/更新直前State保持、次Tickで新処理の結果を確認する。compile失敗とshape非対応は別分類。shape非対応の有効候補は実assembly交換または実Runner再起動経路へ送り、旧コード継続を更新成功として返さない。

Assembly交換はcollectible ALC、実行停止点、callback/delegate登録解除、弱参照、最大2秒のunload確認を持つ。通常unload成功と故意に外部delegateを保持した失敗対照を実測。失敗時は処理を停止してrestart-requiredを返し、実別RunnerへSnapshotを渡して復帰する。無限待ちしない。処理所有参照と保持leaseをreportへ列挙する。Code成功時CodeEpoch/SimEpoch増加、parent/changeTick/code hashを持つReplay branchを作る。別logicのsuffixを旧branchの決定性破綻と数えない。

CoreCLR/NativeAOTのRunnerを実build/publishし、異なるcompile-time Gameplay sourceの2版を保存する。NativeAOTではdynamic load/updateを実行しない。互換Snapshotはcandidate processで検証してからaccepted Runnerを交換し、異PID/異Build SHAと同State、同入力suffixを記録する。100回の再起動は事前buildした2版を交互に使用し、100回のcompiler invocationと称さない。Build/publish時間と再起動時間を分離する。破損Snapshot/候補の失敗でaccepted版を保持する。

## Asset / Shader / GPU lifetime

新しい限定rendererでclip-space XY/UV mesh、RGBA8 nearest texture、固定ABI vertex/fragment SPIR-Vを実GPU描画する。Mesh/Texture/Shader各100回成功交換し、それぞれ新resourceを実drawへbindする。Texture/image/view/sampler/descriptor、vertex buffer、pipelineを新旧所有で管理し、旧resourceを使った実submissionのFence完了を確認してからdestroy/freeする。RenderEpochは成功交換だけ増加する。invalid mesh/texture/SPIR-V、固定Slangのcompile失敗で旧fullRGBA/asset SHA/epochを保持する。

GPUのfloatはPresentation限定。各resource typeのcreated/destroyed/live、submitted/completed serial、retirement fence、管理対象allocation bytes/peak、Dispose後live=0を保存する。managed heap/RSSは観測値として記録し、driver内部の全memory leakゼロを主張しない。known shader ABIの限定検証であり、任意SPIR-Vの全面検証とは扱わない。

## G4連続試験と判定

`tests/reload/alpha-v1.json`を実装前に凍結する。CPUの100cycleは各cycleにData更新＋Code更新＋Tick、GPUは同一run内でMesh/Texture/Shader各100回。CoreCLRは100実method適用、NativeAOTは100実別process再起動とする。全cycleの連番・入力・raw State・Code/SimEpoch/branch・変更・失敗・Build/asset hashを保存し、独立oracleで照合する。通常ALC交換と強参照失敗対照、layout追加/削除/改名/失敗を別検査する。固定cycle25/50/75のcompileまたはsnapshot/migration失敗注入でState保持を確認する。既存W1〜W20も回帰する。

hard correctnessと体験目標を分離する。Data200ms/Asset2000ms/対応Code5000ms/再起動15000msは原計画のp95目標を保持する。p50/p95/max、queue/compile/apply/fence/restart/buildの測定範囲を記録し、未達は未達のまま。W20のlog負荷≤5%とG2実LLM/token/人間時間は未達/未測定を引き継ぐ。fresh clone実GPU、同Sourceのhosted CPU CI、Source/Build/全State/画像の保存物照合を区別する。

参考: [Microsoft Hot Reload](https://learn.microsoft.com/en-us/visualstudio/debugger/supported-code-changes-csharp?view=vs-2022)、[協調的ALC unload](https://learn.microsoft.com/en-us/dotnet/standard/assembly/unloadability)、[NativeAOT制約](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)。
