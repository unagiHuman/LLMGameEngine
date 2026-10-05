# 可変地形・Body定義の数値／Session

2026-10-05、ユーザーの「順番に進めていってください」の第二工程。[実装順](../spec/physics-mutable-authoring-extension-plan.md)、[v14契約とC#例](../spec/physics-mutable-authoring-v14.md)、[受入済みJoint制作接続](physics-mutable-joints-progress.md)、長期計画§8〜11/15、原104週W40〜48を参照する。

現在: Plane／Static Meshの生成・削除、Sphere／Box／Capsuleの形状・寸法・質量編集を、数値APIと一般ECS Session v14へ接続し、Windows x64のCoreCLR／NativeAOTで限定受入した。後続Game3／SDK7／PHYLAB14の制作接続は[別の統合進捗](physics-mutable-authoring-development-progress.md)の5,400検査・実GPUまで確認済み。この文書のCPU受入へConsole／GPU、controller、長期性能、他Target、全旧回帰・G5・CI・正式保存点を含めない。

## 実装

`RigidDynamicsWorld.WithTerrainChanges` はPlane／Static Meshの所有候補を作り、Body raw、Joint定義とwarm、kinematic Bodyと保留target、無関係contact cacheを保持する。削除対象のcache／filter／disabled pairを整理し、実変更時に全dynamic島をwakeする。現在Tickの構造Trigger Enter／Exitを返す。既存Plane16／Mesh16／Collider96、Mesh Cook・FrontOnly・1024triangle・固定姿勢の並進配置を維持し、kinematic Meshの新規生成は扱わない。

`WithBodyDefinitionChanges` は最大64 Bodyのraw定義CASを検査する。primitiveのKind／dimensions／massを変更し、COM pose／Quaternion、linear velocity、angular momentum、static／kinematic、CCD／filter／targetを保持する。新慣性から角速度を再検査し、接触cacheとendpoint Joint warmのうち関係するものだけをcoldにする。Compound編集を拒否し、無関係warmとJoint定義／寿命を保持する。空／全no-opは旧Geometry=null primitive、Sleep、warmを含む全bytesを維持する。Mass変更でVとLを保持する作者操作であり、linear momentum／energy保存は約束しない。

`MutableRigidSession(..., authoringTopology: true)` はJoint能力を含むv14を選ぶ。Plane／Mesh生成、完全handle付きTerrain削除、完全handle＋raw定義CAS付きBody編集を64 FIFOへ追加した。Terrain寿命はECSのUUID／slot／generation、Joint寿命は既存ulong表で所有する。RIGSES14は全Physics／ECS／RNG／寿命／pending、所有Plane・Cook済みMesh payloadを保存し、長さ／SHA／canonical Cook／filter／fullhandle／CASを検査する。同Body lifetimeの2件目pending editを拒否する。CASは現在値比較であり、独立した編集revisionは持たない。

全FIFO→数値Step→Pose mirror→ECS Systems→完全Saveを独立候補上で終え、成功後だけ公開する。構造Exitは削除前、Enterは追加後のUUID／完全handleへ対応する。旧v12／13のKind1〜8、fingerprint、固定Terrain Restore制約を維持し、新v14だけ可変Terrain ownerを復元する。数値APIの成功は任意の侵入やJoint構成で次Stepも成功する保証ではなく、既存CCD／接触／残差ガードを適用する。

## 新v14の受入原本

最終原本は `artifacts/physics-authoring/acceptance-v4/report.json`、passed。確認入口は次のとおり。

```powershell
pwsh -File eng/verify-physics-authoring.ps1 -OutputDirectory artifacts/physics-authoring/<new>
```

|対象|結果|
|---|---|
|CoreCLR／NativeAOT main・repeat|各873検査、check TSV SHA `44e569085d41f38ccc175212d88f2d411655172bae77d5999fdf80283a41eded`|
|両Runtimeの別PID128Tick再開|各268検査、Tick1→129、全State／全raw event／最終Save一致|
|6実runの総検査|4,028、全passed・実process exit0|
|27全byte比較|9,618,107bytes、repeat14／Runtime間7／再開6、全一致|
|宣言入力／private製品|81入力・51製品の実行前後inventory一致、既存共有lockの変更0|

CoreCLRは実PID36748→44536、NativeAOTは53828→56328で再開した。保留snapshot8,404bytes／SHA `39a7d69fa568f7ca9dc8002a2b4dada5e09dd227d57de79d4ec864585ca9d95a`、最終9,219bytes／SHA `1edee5c73bf698cc30697e51181370e152e1daff243840c6a9fe1f34de99fdd9` はRuntime間全bytes一致。比較対象は32行の数値完全Save、27行のSession成功／拒否記録、128行の完全State・event系列と各binaryであり、hashだけの一致ではない。PIDやRuntimeを含むreport／producer／consumer JSONは同一bytes比較から分けて実値を照合する。

形状3×3変換を旧／新manifold profileで検査し、独立の体積・慣性・角速度oracle、mass変更、角速度超過拒否、static／kinematic／target保持、影響／無関係warm、Trigger grow／shrink、64／65件・CAS・重複・Compound拒否を確認した。地形ではwarm／Joint motor／kinematic pending保持、filter／disabled pair整理、所有Cook、空batch、Plane16／Mesh16と17拒否、ID衝突・Body削除拒否、列挙途中例外の旧owner保持を確認した。

SessionはTerrainの追加→削除→ID再利用→古いfullhandle拒否、Body編集CASとBody寿命再利用、pending64／65、SHAを修復したowned envelope／Cook／filter／fullhandle／CAS／重複編集の拒否を検査した。mixed FIFOはBody1のCapsule編集、Trigger Plane501、Static Mesh502、別Body3のJoint53生成とkinematic targetを所有する。後段Systemで実RNG callとScore99のcandidate readbackを行ってから意図した例外を発生させ、全保存・保留・Joint次寿命が保持され、同保存からの成功retryも一致した。

128Tick継続は16TickごとにTerrainの寿命再利用、Body1の形状／質量編集、Joint53の削除／再作成を行う。最終Joint53はHinge／generation9／100→3、Joint7の全bindingは固定、ActorはSphere radius1/4m・mass2、kinematic Body2 COMは(10m,1m,0)、Body3の全rawと最終Terrain定義／UUIDも独立期待値に照合した。このSceneのMeshは別laneにあり、この継続からMeshとの実overlapを確認したとは扱わない。

入力監査は宣言したファイルとprivate製品の実行前後一致で、全repository・全時点の連続監視ではない。共有lockは未使用・変更0の観測であり、新locked restoreの認証ではない。

独立原本レビューでも6実report／10 command・log SHA、27組の実byte配列と総bytes、producer／consumerの実PID／Tick／input・final SHA、再開256行のembedded完全Save・nested ECS／Physics・全eventを再照合し、不整合0を確認した。81入力／51製品／15共有lockの前後tupleも一致。最終report SHAは `d72934b81aa5648765a92ffb4b52bba2f3211e99ead5f8fdf6a3c54dffda17c8`。このレビューで原本／Source変更、再Buildやengine再実行は行っていない。

## 旧profileの回帰

新しい数値／Session APIを組み込んだSourceの `artifacts/physics-authoring/legacy-acceptance-v1/report.json` はpassed。v13 Joint suiteは両Runtime／repeat各2,473検査・1,315行／SHA `df5b0b1402c3f0011313433d9efc2ebe7e6c7edf733dcd3f76ab81918bf7c08d` を維持。旧v12は各1,155検査／SHA `d43ae2ef4a7d50c2201077adce978cc6eabba805ea6dae9bcad563f41151c27c`、旧ECSは各341検査／SHA `524c0344069dbac5df08ea43d98fa95d07a4d722dc6c9ac467718cc8883c6f22` を維持した。

26全byte比較21,635,133bytes、別PID128Tick再開、宣言117入力／private59製品／既存共有lock変更0を確認した。以後の変更は新authoring Probeと説明コメントで、engineの数値／Session実装を変えていない。先行Joint工程のGame1／2・SDK5／6・Lab12／13・Console／GPU受入はその時点のSourceに対する別原本で、v14追加後の制作層をこのCPU確認で再認証したとは扱わない。

## 失敗原本と修正

`acceptance-v1/report.json` はfixtureのJointState.Id誤参照3箇所とkinematic targetのOrientation引数不足2箇所でBuild failed。engine基盤はBuild済みで、新Probeの参照を修正した。原本を保持する。

`acceptance-v2/report.json` と `preflight-v3/run/report.json` は、後段System失敗fixtureに既存Ball7と同一endpoint／anchorのBall53を重ね、先に `JOINT_CCD_METRIC` で拒否された。既存数値ガードを緩めず、53を別dynamic Body3へ接続し、実System到達／candidateのRNG call・Score書込を検査するfixtureに修正した。`preflight-v4/run/report.json` は861検査passed、fresh `acceptance-v3/report.json` は各861／再開262検査・27比較passed。さらに最終構成の独立期待値6件を各128Tick経路へ追加したfresh v4を最終原本とする。途中原本の結果を書き換えない。

## 次の依存順

下記1〜3は後続の[制作接続](physics-mutable-authoring-development-progress.md)で実装・限定受入した。現在の次は4のcontroller連携。以下の未実行範囲は本CPU工程時点の履歴として読み、後続の実1024triangle command／保存・GPU確認と区別する。

1. Game3: 三値profile、Terrain／Body編集command、所有Mesh tape、完全MUTGAME3、旧Game1／2互換。
2. 共通表示: 任意Capsule／Static Meshの安定recipeと表示Asset、独立Renderer候補、実Capture成功後のowner／画像交換。
3. SDK7／Console／PHYLAB14: fullhandle選択、raw CAS、Mesh2chunk、Capture前metadata予算、Preset・編集可視化、保存／Replay／Reload・別PID再開。
4. 可変TerrainとCapsule controllerのGround／段差途中経路、dynamic押し返し／回転床。
5. 長期性能・決定性、ARM64／他OS、全旧回帰・CI・clean環境再現。

v14最大1024triangleのnested pending／Restore、Session最終保存容量境界、Session経由の後段慣性エラーを狙った直接fixtureは今回未実行。数値層の角速度拒否とSessionのstale／System後段全保持から、全入力・全失敗経路の受入へ拡張しない。任意Capsule／Meshの制作可視化、Joint定義のin-place編集／破断、parallel、長期性能／他Target、G5は残る。
