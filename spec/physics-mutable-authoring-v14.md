# 可変地形・Body定義の数値／Session v14

2026-10-05。[実装順](physics-mutable-authoring-extension-plan.md)の第二工程。長期計画§8〜11/15、原104週W40〜48、[Joint v13](physics-mutable-joints-v13.md)を参照する。数値とSessionの契約であり、Game3／SDK7／PHYLAB14の制作接続とは分ける。検証結果は専用進捗へ記録する。

`RigidDynamicsWorld.WithTerrainChanges(planeAdditions, meshAdditions, removals)` はTickを進めず独立Worldを返す。Plane16／Static Mesh16、Bodyを含む全Collider96を維持する。追加は各16、削除は32まで。同batch内の削除・同ID再作成、既存IDとの衝突、重複、未知削除、Bodyの削除要求、filterの別IDを拒否する。Meshはcanonical Cook済みbytesを所有し、FrontOnly・1024triangle・固定姿勢の並進配置という既存契約を使う。kinematic Meshを追加するAPIではない。

地形の実変更では全dynamic島をwakeする。Body raw、Joint定義／warm、CCD、kinematic Body／保留target、無関係contact cacheを保持し、削除地形のcache／filter／disabled pairを除去する。Tick>0では現在Trigger pairから構造Enter／Exitを決定順で返し、Tick0は既存の空pair規約を維持する。空batchは全Save bytesを保持する独立clone。数値候補の構築・State・活動・Trigger検査とcanonical完全Save／Loadに成功したWorldだけを返す。

`WithBodyDefinitionChanges` は最大64の `BodyDefinitionChange(Id, Expected, Replacement)` を受け取る。定義は `RigidPrimitiveDefinition(Kind, Dimensions, MassRaw)`。Sphereの寸法はradius／0／0、Boxはhalf extents、Capsuleはradius／half segment／0。Compoundの編集、同Bodyを複数指定するbatch、CAS不一致を拒否する。Capsule half segment0は宣言Capsuleのまま扱う。

実変更はID、COM pose／Quaternion、linear velocity／angular momentum、static／kinematic、CCD／filter／targetを保ち、所有primitive geometryと慣性を作り直す。新慣性で角速度上限を再検査する。触れるcontact cacheとendpoint Joint warmだけをcoldにし、Joint定義／寿命・無関係warmは保持する。実変更時は全dynamicをwakeする。空／全定義no-opではSleep・warm・targetを含む全bytesを保持し、Geometry=nullの旧primitiveを変換しない。Mass変更でVとLを保つため、linear momentum／エネルギー保存を約束する作者操作ではない。

両APIは旧Worldを変更しない。数値候補の成功は任意の侵入やJoint配置で次のStepも成功する保証ではなく、既存の接触／CCD／残差ガードが適用される。既存の数値完全保存が全定義を既に所有しているため、新しいnumeric snapshot layoutを追加しない。新Session fingerprintはこれらの制作契約を識別する。

```csharp
var session = new MutableRigidSession(world, bindings, authoringTopology: true);
session.QueueCreatePlane(entity, new PlaneTopologyAddition(plane, filter));
session.QueueCreateMesh(meshEntity, new MeshTopologyAddition(cookedStaticMesh));
session.QueueEditBody(bodyHandle, expectedRawDefinition, replacementRawDefinition);
session.Step();
session.QueueDestroyTerrain(session.Get(meshEntity.Id).Handle);
```

`authoringTopology: true` はJoint能力を含むv14を選ぶ。既存の既定v12／`jointTopology: true` のv13を保持する。専用RIGSES14は全Physics／schema ECS／RNG／Joint寿命、最大64 FIFO、Plane／Meshの所有payloadとBody CASを保存する。最大Session16MiB、個別authoring1MiB、Cook済みMesh77,908bytesを維持する。Plane／Meshは既存ECSのUUID／slot／generationを寿命として使い、Jointのulong寿命表から分離する。

新command Kindは9 Plane生成、10 Static Mesh生成、11 Terrain削除、12 Body定義編集。Terrain削除は完全handleのPlane／Meshだけを受け付け、既存汎用DestroyからTerrain削除を要求した場合は具体拒否する。Body編集は完全handleとraw定義のCASをqueue／FIFO適用の双方で照合し、同Body lifetimeの2件目pending editを拒否する。移動poseはCASに含めない。新生成Entityのhandleは成功Step後にUUIDから解決する。

全FIFO、数値Step、Pose mirror、ECS Systems／Tick、完全保存を独立候補で準備し、全て成功した後に公開する。構造Exitは削除前、Enterは追加後のUUID／完全handleへ対応する。後段失敗ではPhysics／ECS／pending／RNG／Joint寿命を保つ。Loadは各owned payloadの長さ／SHA／canonical Cook／filter／fullhandle／CASを検査する。SHAは整合性検査で、履歴の真正性をSnapshot単体から証明するものではない。

Restoreは同profile／初期lineage、ECS registry／seed、Physics settings／Sleep／manifold flagを要求する。v14だけ可変Terrainの定義／owner復元を許可し、旧v12／13の固定Terrain制約を維持する。旧Kind1〜8のbytesとfingerprintを変更しない。Game床／Triggerのpinned方針はこの一般Sessionではなくゲーム側が所有する。

Game3／SDK7／PHYLAB14、可変Asset集合のRenderer候補交換、metadata予算のCapture前検査、controllerのGround／段差経路、dynamic押し返し／回転床、Joint定義のin-place変更／破断、parallel／長期性能／他Target／G5は後続。
