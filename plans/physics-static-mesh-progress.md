# 静的Triangle Mesh / BVHとTerrain Lab

追加依頼「Mesh CCDとCapsuleの一部境界配置に対応して」は[後続v6の進捗](physics-mesh-ccd-progress.md)で実装・主要経路を確認した。以下のPHYMESH5、Mesh CCD未対応とCapsule patch外支持の拒否は、このv5実行時点の履歴である。

2026-10-04、ユーザー「次よろしく」に対応。ブランチ`codex/deterministic-physics-plan`の共有編集を保持し、独立C# Physicsへ限定的な静的Meshを追加した。[事前契約](../spec/physics-static-mesh-v5.md)、[直前のJoint付きCCD](physics-joint-ccd-progress.md)、[分岐計画](deterministic-physics-plan.md)を参照する。長期計画§9と週次W35のCook／BVHを中心に、接触・cache・Joint・Sleep・完全保存・Labへ接続した範囲であり、W35〜48全体やG5の完成宣言ではない。

## 実装とAPI

`RigidStaticMesh.Cook`は1〜1024個の`RigidMeshTriangle`を所有コピーし、nonzero unique TriangleId順に並べる。Q32.32の入力は1/65536m gridへround-to-nearest-ties-evenで量子化し、local各成分±64m、量子化後の非退化・最小altitude≥1gridをexact整数で検査する。各Triangleはwindingを保ったcyclic least-vertex順へ正規化する。退化面を黙って削除しない。

BVHは最大centroid extent（同値X→Y→Z）、median分割、TriangleId tie、leaf最大4。`CandidateTriangleIds(PhysicsAabb localBounds)`は境界inclusiveの候補をID昇順で返す。これはlocal AABBの広域候補APIであり、一般World Raycast／Overlap／ShapeCastの追加ではない。`Triangles`、`GetTriangle`、`Bounds`、`BvhNodeCount`、`AssetHash`でCook内容を確認できる。公開配列・保存bytesは所有コピーで、BVHと同向coplanar共有edge／patchはcanonical Triangleから再構築する。

```csharp
long s = Fix64.Scale;
var mesh = RigidStaticMesh.Cook([
    new RigidMeshTriangle(1, new(-4*s, 0, -4*s), new(-4*s, 0, 4*s), new(4*s, 0, 4*s)),
    new RigidMeshTriangle(2, new(-4*s, 0, -4*s), new(4*s, 0, 4*s), new(4*s, 0, -4*s))
], RigidMeshSidedness.FrontOnly);
var world = new RigidDynamicsWorld(bodies,
    settings: new DynamicsSettings(new(0, -8*s, 0), 0, s/2, true),
    sleep: new SleepSettings(),
    meshes: [new RigidStaticMeshCollider(100, mesh, default)]);
var step = world.Step();
byte[] complete = world.Save();
var resumed = RigidDynamicsWorld.Load(complete);
```

`bodies`は既存の`ContactBody`集合。新形状は`RigidShapeMassProperties.CreateBody`と`RigidGeometry`で構築でき、Geometry=nullの旧Sphere／BoxもMeshと接触できる。`RigidStaticMeshCollider`はtranslationのみ、最大16個、body／planeと共通のnonzero ID空間を使う。配置と移動後bounds各成分±1024mを検査する。`world.Meshes`、`world.Contacts`、`ContactCache`、`SleepStates`、`Islands`で状態を取得できる。

## 有限接触と数値契約

Sphere／回転Box／Capsule／flat Compoundの全leafを有限Triangleのface／edge／vertexと判定する。Sphere／Capsuleの距離とfeature predicateはexact rational／BigIntegerを使い、Boxは13軸SATと有限clippingを使う。薄いTriangleの深さを区間intersection幅0として扱わず、退出方向のsigned distanceを使う。normalはprimitive BodyAから外部Mesh BodyBへ向け、IDの大小で交換しない。ChildAを保持し、ChildB=0、Feature high8=0xD5／low32=TriangleId、primitive leaf × Triangleごと最大4点、全World最大8192接触を維持する。

- 同方向のcoplanar隣接面では内部edgeのghost contactを抑制する。内部対角線の端点であっても外周vertexは保持する。本物のridgeを内部edgeとして消去しない。
- Capsule軸が複数Triangleのcoplanar patchを跨ぐ場合、whole-axis支持endpointの面へのprojectionが有限patch内であることを確認し、その点を含む最小TriangleIdだけがcontactを所有する。ownerは最初のBVH候補外でも有限coverageから選ぶ。共面axisは有限clipped intervalを使う。
- 単独TriangleのMinkowski prismで最短facet距離が0の場合、選択facetのexact crossをprism内部centroidから外向きに定め、その法線を保持する。外周辺を跨ぐ長いCapsuleを面法線だけで押し出す誤りを修正した。
- 等しいsigned gapを持つBox faceはclipped polygonの面積centroidへまとめる。単純なvertex平均でTriangle／pentagonの接触中心が同じCOM側へ偏る問題を避ける。不均等gapは固定順で最大4点を保持する。
- Meshの角度付き位置補正は`MeshPositionTargetRaw = S/8192`の支持overlapを残す。linear metricの角度更新で正gapへovershootし、位置だけ支えられて速度が落下し続ける状態を防ぐ。これはMeshありprofileの数値変更で、fingerprintへ含める。

Q32.32・64Tick/s・4Substep・12velocity／16position、activation1/4096m、contact残差1/2048m、最大深さ1/2m、角速度16rad/s等の既存予算を維持した。normal角Impulse・Coulomb摩擦・warm cache・Joint/nullspace位置補正・Sleepへ接続し、Meshはzero DOFとして独立Islandを橋渡ししない。GPUへは表示用floatを片方向に変換し、Simulationへ返さない。

TwoSided／FrontOnlyはCookへ保存する。FrontOnlyはSphere center／Box COM／Capsule選択axis witnessがfront側なら候補、面上tieはfront。背側のface／edge／vertexは拒否する。複数coplanar patchを跨ぐCapsuleの支持projectionがpatch外なら、一般凹patchの最小退出方向が未証明として`MESH_CAPSULE_PATCH_SUPPORT`を返し、全Stateを保持する。無限planeへの拡張や内部seamの架空拘束で処理しない。Meshを持つWorldにCCD bodyを設定すると`MESH_CCD_UNSUPPORTED`で拒否する。今回のMesh接触は離散であり、高速通過を保証しない。

## 完全保存と失敗保持

Cook assetは`PHYMESH1` version1、最大77,908bytesで、sidedness／canonical Triangle／contract fingerprint／SHA256を保存する。Loadはhashだけでなく上限・順序・設定・再Cook bytes一致まで検査する。BVH／seam／patchは同じCook契約から再構築する。

MeshありWorldは`PHYMESH5` version5、最大3MiB。全Cook asset、collider ID／配置、旧profileの完全nested payload（body・JointState・contact cache・Tick・Sleep）を保存する。LoadはMesh contextを渡してcache／Island／canonical検証を行い、再帰PHYMESH5 envelopeを拒否する。RestoreはMesh内容・sidedness・配置も含むtopologyを照合してから交換する。初期Contactsを証明できないSceneや上限超過をconstructorで拒否し、Step／Load／Restore失敗時に既存Stateを保持する。

Meshなしの既存PHYDYN01／PHYSHAP2／PHYACT03／PHYCCD04の形式・数値経路と旧free／contact／dynamics SHA guardは維持する。Cook asset保存とWorld完全保存、Lab Session保存は別形式である。

## 起動と日常確認

リポジトリ直下のPowerShell 7で、新しい出力directoryを指定する。

```powershell
pwsh -NoProfile -File eng/engine.ps1 physics lab --output artifacts/physics-lab/manual-terrain-001 --scenario Terrain
pwsh -NoProfile -File eng/verify-physics.ps1 -OutputDirectory artifacts/physics/static-mesh-check-001
pwsh -NoProfile -File eng/verify-physics-lab.ps1 -OutputDirectory artifacts/physics-lab/static-mesh-check-001 -Gpu
```

直接起動は`eng/physics-lab.ps1 --output <new-directory> --scenario Terrain`でも可能。6番目のTerrainは実Cook Meshの床・斜面・有限gapとSphere／Box／Capsule／Compoundを表示し、Planeを代用しない。Pause／Run、Step、Reset、Impulse、Save、Load、Replay、Scenarioは同じSession APIに接続する。起動時Pause、SpaceでRun／Pause、Nで1Tick、RでReset、Iで次Tickへの重心外Impulse、S／Lで完全Session保存／読込、Pでraw入力Replay、TabでScenario、Escで終了する。

Labは固定6シーン、最大4096Tick／8192入力、World blob最大2MiB／Session最大5MiB。Replayは保存した初期Worldから現在Tickまで同期再計算し、一致確認後にPauseする。今回の小さなTerrain fixtureが対象で、一般3MiB Mesh WorldのLab編集・読込を約束しない。

LabはVulkan Color readback→Win32/GDI表示。`-Gpu`なしのLab検証はCPU Sessionのみで、可視操作・GPU・正常close後の資源回収の成功とは扱わない。固定toolchainとlocked restoreを使用し、既存runに追記しない。

## 保存した失敗runと修正

|run|結果と修正|
|---|---|
|[preflight-v1](../artifacts/physics/static-mesh-preflight-v1/run/report.json)／[v2](../artifacts/physics/static-mesh-preflight-v2/run/report.json)／[v3](../artifacts/physics/static-mesh-preflight-v3/run/report.json)|Boxの落下後rest検査が失敗。等深度faceの対称な支持点選択と接触中心を修正。v2 rawではCOMが床上に保持されながらvy=-12m/s、cache0を確認した。|
|[v4](../artifacts/physics/static-mesh-preflight-v4/run/report.json)|傾いた旧Boxのrest／自己保存検査が失敗。非線形姿勢補正後の支持点がSkinより上へ出ることを独立支持計算で確認し、Mesh専用target1/8192mを追加した。|
|[v5](../artifacts/physics/static-mesh-preflight-v5/run/report.json)／[v6](../artifacts/physics/static-mesh-preflight-v6/run/report.json)|無摩擦Boxの継ぎ目slideがTick58の検査で失敗。vertex平均の反力位置から微小tiltと横法線が生じたため、clipped polygonの面積centroidへ修正した。SAT比較予算は変更しなかった。|
|[v7](../artifacts/physics/static-mesh-preflight-v7/run/report.json)|2,112検査後、追加fixtureの文字列`.4`が数値parserの形式契約で失敗。入力文字列を`0.4`へ修正した。|
|[v8](../artifacts/physics/static-mesh-preflight-v8/run/report.json)|named拒否fixtureの角速度+15.5rad/sでは遠い左端が降り、axisとplaneの交点がpatch外に出るため拒否条件へ到達しなかった。fixtureの符号を-15.5へ直して右端を下げ、patch内交差＋支持projection外の条件を作った。Kernel・物理上限は変更しなかった。|
|[v9](../artifacts/physics/static-mesh-preflight-v9/run/report.json)|CoreCLR専用2,117検査成功。Cook／BVH／有限幾何／保存／drop／seam／斜面／gap／named拒否を確認。|
|[v10](../artifacts/physics/static-mesh-preflight-v10/run/report.json)|zero-facet外周辺のTwoSided／FrontOnlyとWorld1Step回帰を追加し、CoreCLR専用2,120検査成功。|
|[Lab preflight-v2](../artifacts/physics-lab/static-mesh-preflight-v2/run/report.json)|CPU278検査成功。Terrainの4primitive rootが実Meshへ接触し、全Save／Replayを確認。GPUは未実行。|

読み取りレビューで、coplanar全内部edgeのCapsule、傾いたaxisの内部対角線、有限patch外支持、距離0の外周側facetを独立fixtureで追加した。最初の失敗runとraw観測は残し、成功runで置き換えていない。

## 検証結果

全Physics検証は[static-mesh-20261004-v1/report.json](../artifacts/physics/static-mesh-20261004-v1/report.json)、Labは[static-mesh-20261004-v1/report.json](../artifacts/physics-lab/static-mesh-20261004-v1/report.json)で成功した。今回の共有未commit Sourceでの主要経路確認であり、正式保存点やG5の受入ではない。

|対象|状態|
|---|---|
|Physics CoreCLR／NativeAOT／CoreCLR repeat|各46,404検査、14,794行の全payload bytes一致。新Mesh専用分は2,120検査／632行。|
|8領域の別PID再開と旧SHA guard|両Runtimeのfree／rotation／contact／dynamics／shapes／activity／Joint CCD／Meshについて、実際の別PIDから各128Tick suffixとfinal bytes一致。Meshは非zero warm／Joint／Sleep stateから復元。旧free／contact／dynamicsの固定SHAを維持。|
|Source前後とwrapper検査|80ファイル実行中変更0、wrapper249検査成功。比較36件のうち正常34件はbytes一致、意図的破損2件はhash不一致／hash再計算後のbytes不一致として拒否を確認。|
|Terrain Lab CoreCLR／NativeAOT CPU・実GPU|各282検査成功、実Win32/Vulkan各330操作すべて適用／313Step／331Frame／340Paint。Sphere／Box／Capsule／Compound全rootが実Cook Meshへ接触し、pending入力を含むSave／Load／Replay一致。|
|Lab State／Source／資源|234行raw bytes一致、114Source実行中変更0。各Renderer Created221／Destroyed221／live0／allocationBytes0、submit／completeとも350、poisonなし。Windows x64・RTX 4070 Laptop GPUで確認。|

全payloadのSHA256は`98eeb2760e9977d4ef7c0e7a1887d728d96dd2941ce87939b1d0d89a7f4002a8`。別の[旧Joint CCD prefix照合](../artifacts/physics/static-mesh-prefix-proof-20261004-v1/physics-prefix.json)で、追加前の全14,162行／19,830,629bytesが今回の先頭部分と直接bytes一致することを確認した。prefix SHAは旧`328572ec71b5a1739dd276c9fe12a765b13d9052a43b3a628f1d1ff4adf306a3`を保持する。検証後の資料更新とこの読み取り照合は、凍結した実行reportへ追記していない。

Lab State SHAは`fdfa65ddf2fe9891d5e8705dff5c07d96713ceb64610f31a41c5a0e3194da4ac`。[旧Lab prefix照合](../artifacts/physics/static-mesh-prefix-proof-20261004-v1/lab-prefix.json)では追加前の137行／295,399bytesが先頭と直接一致し、旧SHA`4517e1e1aebca2b3030293f792067612dc46d538890a838bbad9d13c374bfb76`を保持した。[CoreCLR Terrain実画面](../artifacts/physics-lab/static-mesh-20261004-v1/CoreCLR/terrain-window.png)と[NativeAOT実画面](../artifacts/physics-lab/static-mesh-20261004-v1/NativeAOT/terrain-window.png)も保存した。画像の一致を長期性能やphysical Presentの認証とは扱わない。

全検証終了後、契約の「Triangleごと最大4点」を実装通り「primitive leaf × Triangleごと最大4点」へ明確化した。Compoundの各leafが独立に接触を持つ説明の修正であり、Kernel・fingerprint・fixture・保存形式は変更していない。この文書差分とLab上限・起動説明、索引の更新は実行時Source検証から分離した。[更新後Source照合](../artifacts/physics/static-mesh-prefix-proof-20261004-v1/document-clarification-source-v2.json)では両対象集合の変更はこのspecのみ、追加Source0を確認した。補助照合の初回はLabのlock選択を`packages*.lock.json`と広く扱って対象外6件を誤検出したため、原Labと同じ`packages.lock.json`へ直して再集計した。初回reportも保持し、実装は変更していない。

## 残る範囲

World Query／filter／trigger／kinematic controller、dynamic凹Mesh、Mesh回転／scale、Mesh CCD、一般非manifold／凹patchの全姿勢安定性、大規模Cook・性能／allocation・並列workerは後続。今回のBVH候補APIはQuery全体の完了ではない。

一般ECS／Gameplay／SDK／開発Consoleの完全Physics統合、一般Editor／asset DB、長期・多seedのragdoll／stack、ARM64／他OS・クロスCPU認証、G5、全旧エンジン回帰／fresh clone／hosted CI／正式保存点は未認証。Terrain Labの表示成功と決定性・物理的妥当性・physical Present／安定60FPSの認証は分けて扱う。
