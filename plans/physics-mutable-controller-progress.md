# 可変地形とCapsule ControllerのSession進捗

2026-10-05、ユーザーの「次の作業にはいってください」で、[可変地形・Body編集の制作接続](physics-mutable-authoring-development-progress.md)の次工程へ進んだ。原104週W43〜45、[v9 Controller](../spec/physics-controller-v9.md)、[RIGSES14](../spec/physics-mutable-authoring-v14.md)、[今回の限定契約と公開C#例](../spec/physics-mutable-controller-v15.md)を参照する。

## 実装した範囲

`MutableControllerSession`／完全保存 `MUTCTL15` を追加した。唯一のRIGSES14がPhysicsと一般ECSを持続して所有し、Controllerは設定・State・nullable inputの値として持つ。私有候補でFIFO→Controllerの64Hz Stepを1回→pose mirror→ECS Systems→inner／outer完全Save検査を行い、成功後に全層を交換する。旧Rigid driverやPHYCTL09／PHYSES10／RIGSES12〜14のcodecは変更していない。

単一pinned UUID／完全handle／ColliderIdのidentity直立kinematic Capsuleとstatic／並進kinematic地形が対象。Body64、Plane16、Mesh16、Collider96、構造FIFO64と既存slide／step／carry／Jumpの予算を保つ。dynamic追加、Joint、actor削除・Capsule以外への変更、actorへの外部target、回転floor targetは拒否する。Capsule寸法／質量と地形Body定義のraw CAS、所有Cook済みMesh・Planeの追加／削除を扱う。

Groundと段差TargetはUUID／index／generation／ColliderId／kind／定義hashに結合する。同じ数値bytesの削除→再生成でも、完全ownerが変われば再probeし旧段差証明を解除する。実効変更は履歴Displacement／CarryとBody速度を保ち、現在のGroundを再確認する。true no-opと非物理ECS変更は段差証明を保持する。overlapを押し出して修復せず、候補を拒否する。

保留床targetも元UUID／完全handle／ColliderIdをouterに保存し、位置／姿勢はnested数値Worldだけを権威とする。Loadはsupportとtarget ownerを現在値へ自動補正しない。`PendingCount`／`ClearCommands` は構造FIFOだけを扱い、入力・床targetは別の所有値として残す。後段SystemがRNGを使ってから失敗しても、全State・入力・FIFO・target・RNGを保持して再試行できる。

## 限定受入の原本

最終原本は `artifacts/physics-mutable-controller/acceptance-v1/report.json`。status `passed`、SHA256 `4412025260bd4a52b8a162e43cd90535a6918e7d921c605efbd06cd472c3eb30`。

|Windows x64|main|repeat|mixed別PID128Tick|段差別PID128Tick|
|---|---:|---:|---:|---:|
|CoreCLR|1,658|1,658|393|391|
|NativeAOT|1,658|1,658|393|391|

8 reportの合計8,200検査。repeatは同じfixtureの再実行で、8,200の独立要件を意味しない。42件の全bytes比較・10,578,530bytesが一致した。checks／case保存、mixedと段差のpending／128個の完全State／contact・impulse・trigger・構造owner event・query hitの全field／最終保存を比較した。個別report・process receiptは同ディレクトリへ保存している。

CoreCLR producer PID52540→mixed51524／段差58644、NativeAOT producer59348→mixed43040／段差48072の4別PID再開で、実128Tickと完全結果を確認した。mixedはpending Plane／Mesh生成・Capsule質量CAS・Score Set・入力・並進床targetを持つ。再開後は地形の寿命交代、質量変更、床carry、Jump、mirror読取とSystem RNGを続ける。段差保存はStepProgressと完全Target owner・pending入力・地形生成FIFOを含む。

代表保存は両Runtime全bytes一致。

|保存|bytes|SHA256|
|---|---:|---|
|mixed pending|5,464|`80b924c05a99f9a0f61fa47fbd9d2cb47cab18a0225a7c30407338d0c97f7e3c`|
|mixed final|6,017|`25dd4b007d55c7a4625b2b47b509d9c0bf9acf0a53a13e56ffca0c670465242f`|
|段差 pending|4,884|`77ba6986668e83e65e6ea008f1a2787445125aaba386de730eb5d06357d62e10`|
|段差 final|4,904|`7bd9665527fcd4fb5ebd7f7068c676d46b725d18abaa85941a8415913f80f69c`|

実行中の宣言83入力、共有lock、私有製品・解決済みassets等51件は変更0。別の読み取り監査 `artifacts/physics-mutable-controller/source-audit-v1/report.json` は、旧v14受入記録との共通70 source全件のサイズ／SHA一致と、追加8 sourceを確認した。監査SHA256 `0963c8484e1f0e88d4e9fac664af3499acbaf550724ceee34260a7eb0a18eaa0`。読み取りレビューと実行中のfreezeを別の証拠として扱う。旧全suiteを今回再実行した認証ではない。

## 失敗と修正の記録

初回 `preflight-v1/run/report.json` はfixtureのBox半寸法・Capsule半径を既存下限より小さく指定し、`SHAPE_DIMENSIONS` でfailed。下限内のBox縮小／Capsule半segment縮小で接地が外れる配置へ直した。`run-v2` は1,651検査passedだが後の追加fixtureを含まない。

追加Trigger fixtureのBuildで存在しない型名 `ColliderPair` を使い、CS0246を検出した。既存Pairの実field比較へ修正した。これはtool出力のBuild失敗で、独立compiler log fileは保存していない。`run-v3/report.json` は再生成Enterをnumeric eventに期待してfailed。既存地形境界の仕様を確認し、旧owner構造Exit＋新owner構造Enter＋numeric Stayを検査するよう修正した。旧数値／Trigger実装は変更していない。`run-v4` とfresh最終受入は1,658検査passed。失敗reportはそのまま残し、最終受入へ混ぜない。

## 再現と次工程

```powershell
eng/verify-physics-mutable-controller.ps1 -OutputDirectory artifacts/physics-mutable-controller/<new-run>
```

専用CPU probeを私有Buildし、CoreCLR／NativeAOT・repeat・4別PID128Tickを実行する。既存SDK7／Game3／Lab14のdynamic Actor／Joint sceneへControllerを混在させた確認ではない。

後続の新Controller sceneの可視Lab／ゲーム側Sample／SDK Consoleは[専用進捗](physics-mutable-controller-development-progress.md)へ進めた。Ground／段差TargetのUUID・完全handle・定義hash、地形変更と途中経路解除、完全保存／Replay／Reload／候補失敗時の旧owner・画像保持の実装と検証状況はそちらを参照する。次は現在状態証明の重複削減・実操作性能測定、その後にdynamic押し返し・回転床、長期性能、ARM64／他Target、全旧回帰／G5／CI／正式保存点を進める。このSession v15工程自体ではGPU・表示・一般性能・他Targetを実行していない。
