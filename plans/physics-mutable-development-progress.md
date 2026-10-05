# 可変Bodyの可視Lab／SDK Console接続

2026-10-05。ユーザーの「次は可変Bodyの可視Lab／SDK Console接続」に対応する追加工程。[契約](../spec/physics-mutable-development-v1.md) と [基盤v12](physics-mutable-session-progress.md) を参照する。

現在: Windows x64の新Profile統合 `acceptance-20261005-v4`、公開SDK CLI再検証、旧Lab／歩行Console回帰はpassed。それぞれの原本と範囲を分けて記録する。

## 実装

共通 `PhysicsMutableGame` は公開 `MutableRigidSession` を唯一の物理／ECS所有者とし、Sphere／Box／Capsuleの生成・完全handleによる削除、ColliderId再利用、作者Field／RNG、保留入力を含む完全 `MUTGAME1` を追加した。Body64／Session FIFO64を維持し、ゲームのScore更新1枠を予約してユーザー保留を63件に制限する。Scoreは削除禁止の床が所有する。任意C#の過去の式を自動証明する契約ではなく、過去logicの結果ledgerと、現在branchの実logic再実行を区別する。

12番目Lab `MutableBodies` は同じゲームSourceをCompile Linkし、3形状の生成、削除、同ID再利用、古いhandle拒否、完全 `PHYLAB12` を実controlsへ接続した。描画は保護ECS Poseからの一方向変換で、UUIDとslot／generationを出所とHUDへ表示する。構造Triggerには削除前／生成後の所有者を保持する。HUDは動的Body先頭4件、構造Trigger先頭1件の限定表示で、Sleep／Islandは色と減光で表す。

SDK5 `PhysicsMutableDevelopment`／`physics-mutable-v1` は8 C# Sourceと専用csprojを生成し、汎用ConsoleのEntity／Field Inspect、Body生成／削除／再利用、Save／Load／Replay、Restart／Method／Buildへ接続する。CoreCLRは同PID／MVIDの実Method更新、NativeAOTは実publishと新PID候補交換を使う。旧SDK3／4と歩行Profile、既存保存codecは別のまま維持する。

## 新Profileの受入原本

原本: `artifacts/physics-mutable-dev/acceptance-20261005-v4/report.json`。36実commandはexit0、18 raw reportの合計1,828検査はpassed。

|対象|実結果|
|---|---|
|Sample／SDK × CoreCLR／NativeAOT|各main203＋別PID再開136検査。各128Tickの全State／event／final一致|
|可変Lab CoreCLR／NativeAOT|各CPU171＋別PID再開1検査、128Tick全保存／event一致|
|実GPU Lab 各Runtime|各4検査、129 controls／113 Step／130 Frame。保存・最終画像の全bytes一致|
|実Console Sample／SDK × 両Runtime|各30検査／38 controls。最終完全保存・画像の全bytes一致|
|全bytes比較|47件、180,523,423 bytes。SHAだけでなくReadAllBytes／SequenceEqualで照合|

正常Lab各RendererはCreated233／Destroyed233、正常Console計14 Runnerは各101／101、live／allocationBytes0。CoreCLR計6 Runnerのmodule unload／登録0も確認した。非隣接のNative RunnerでOSがPIDを再利用した場合は別のプロセス寿命として扱い、候補交換は直前の現Runnerと比較する。

関連Source212と共有依存155の実行中変更0、Console各操作窓367入力の変更0。private製品／解決済みassets等451件も前後の全inventory一致。原reportの `productChanges:null` は空結果のPowerShell式による表示であり、前後451件と現在fileのlength／SHAを独立照合して変更0を確認した。`verifier-metadata-review.json` は、原reportを変更せず、集計の1代入だけを直して空配列 `[]` を保持する事後監査。451file／253,305,591bytes、47全bytes比較の再照合、メモリ内1byte改変の拒否、逆置換による旧script SHA一致を確認し、Build／fixture再実行とは分ける。Repository全体の正式freeze、全旧Physics suiteやG5の認証とは区別する。

## 補足の公開入口と旧回帰

`artifacts/physics-mutable-dev/public-cli-lifecycle-v1/acceptance-v4-retry1/report.json` は45検査passed。公開 `project open --path <SDK> --runtime <CoreCLR|NativeAOT> --save <DEVHOST1>` を順に使い、実Console／Runner PIDと可視HWND所有者、Tick6／保留2、Ready・正常終了保存33,666bytes、GPU RGBA262,144bytesの全一致を確認した。識別したHWNDへのWM_CLOSE後、事前に保持したPID確認済みWin32 handleから両プロセスの実終了コード0を取得した。各Renderer101／101・live／allocation0、Core module unload、private CLI／SDK入力の変更0。CLIとConsole hostはCoreCLRであり、ゲームの両Runtimeを検査した。

`artifacts/physics-mutable-dev/legacy-lab-acceptance-v1/report.json` はpassed。既存 `eng/verify-physics-lab.ps1` のrestoreをRuntime別private graph・offline cacheへ直し、linkedゲームSourceとDevelopment／Simulation等を監査へ加えた。両Runtime各1,004 CPU検査、旧10シーンの286行固定SHA `ac8fa1974337cc3d1e40955b9897bf6de25d734d8d8088625b70399347fa0004`、11番目EntitySessionの通常／段差途中4別PID128Tick、13全bytes比較8,537,177bytes、実行中242入力変更0を確認した。この回帰はGPUなしで、新LabのGPU原本と分ける。

`artifacts/physics-mutable-dev/legacy-console-v1/acceptance-v1/report.json` は旧PhysicsWalkDevelopmentのCoreCLR Console1ケース、22検査／28 controls passed。共通Consoleの変更後も、実Method／再起動／Build失敗・再試行、旧3 Runner各Renderer89／89・live／allocation0、module unloadを確認した。関連367入力の操作窓は変更0。旧Walk全CPU suite、旧Native Consoleの再検査ではない。

## 失敗・修正の原本

- `artifacts/physics-mutable-development/preflight-v1` のC# compile失敗は、Labのlocal名・未使用定数、uint集合のliteral型を修正した。最初の失敗ログを保持した。
- `acceptance-20261005-v1` は削除tokenのレビューで意図的に中断した。`read-only-token-review-20261005-v1` では、nested Game bytesを変えずに削除tokenだけを生存actorへ差し替えて再SHAした保存が旧実codecで受理されることを実際に確認した。tokenを保留／適用済みの実削除履歴と完全照合し、stale試行を独立候補へ隔離した。ConsoleのLoad／Resetも削除shortcutをクリアする。正常保存形式は維持し、関連CPU／実controls検査を追加した。同じ保存を最終v4製品の外部Resumeへ渡す追加確認は `fixed-v4-codec-rejected/report.json` に保持し、`LAB_MUTABLE_DELETED_TOKEN`／期待したexit1を確認した。
- `acceptance-20261005-v2` は共有描画の編集途中に存在しなかったreadback容量helperでBuild失敗。物理側から共有描画を変更せず、原本と共有差分8件を保持した。
- `acceptance-20261005-v3` は最初のConsole再起動の期待値が、ホストの記録するPause／Revision+1を含んでいなかった検査不具合。実candidate保存と全owner bytesを比較し、Pause前後のGame bytes不変・Revision差を別に検査するよう修正した。完了CPU／Lab原本と共有差分6件を保持し、全工程成功には数えない。
- `public-cli-lifecycle-v1/acceptance-v4` は公開SDK起動・保留復元・正常WM_CLOSEまで実行したが、後から取得したProcessのExitCodeがnullでhelperが失敗。初版 `original-v1.ps1` と失敗原本を保持し、alive時に識別済みWin32 handleを取得して実終了コードを検査するhelperへ修正した。上記retry1が成功原本であり、終了コード未取得の初回を成功に読み替えない。

## 起動と確認

```powershell
eng/engine.ps1 physics lab --scenario MutableBodies --output artifacts/physics-lab/<new>
eng/engine.ps1 physics console --profile mutable --output artifacts/physics-mutable-dev/<new>
eng/engine.ps1 project create --template PhysicsMutableDevelopment --name MyPhysics --path games/MyPhysics
eng/engine.ps1 project open --path games/MyPhysics --save <save.devhost>
eng/verify-physics-mutable-development.ps1 -OutputDirectory artifacts/physics-mutable-dev/<new> -Gpu
```

LabとConsoleは既存Vulkan rendererのColorを読み出してWin32へ表示する。GPU直接Present／通常画像CPU転送0や、timer16msによる実時間64Hz・安定60FPSの認証ではない。動的3形状の追加接続であり、一般Joint／Plane／Mesh編集、Capsule地形編集、parallel／長時間性能／他Target／ARM64／原W29〜48・G5／全旧suite／Clone／CI／正式保存点は後続。数値Session基盤は今回変更しておらず、[v12受入](physics-mutable-session-progress.md) と本追加の結果を分ける。実行後の仕様へのLab操作範囲1文・既存UUID-only destroy aliasの表1行追加は説明だけの差分として記録し、検証中242入力の変更0と区別する。aliasは現在寿命をUUIDで解決する入力であり、古いhandleを拒否する入力／実Console controlsには完全handleのcommandを使う。
