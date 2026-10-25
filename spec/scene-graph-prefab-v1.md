# Scene Graph・汎用Prefabデータ v1

2026-10-18。[ポン出し基盤G1](../plans/instant-game-capability-roadmap.md)のP0-02／P0-03。実装は`Engine.Gameplay`。既存の`GameScene`／`GamePrefab`／`ScenePrefab`のschemaや固定ゲームを変更しない。

## 座標と所有

`SceneGraph`は表示／制作用のObject階層であり、ECSの正規Stateや物理Solverではない。System.Numericsのrow vectorを使い、`World = Local * ParentWorld`、TRSは`Scale * Rotation * Translation`。位置はmetre、回転はradian。4×4行列のshear・負scaleを保持し、再parent時にTRSへ分解しない。全成分有限・affineを要求し、子孫への合成overflowも拒否する。zero scaleは保持できるが、逆行列が必要な操作では`SCENE_PARENT_SINGULAR`で拒否する。

`Create`／`AddNodes`、`SetLocalTransform`／`SetWorldTransform`、`Attach`／`Detach`／`Reparent`、`Children`／`Subtree`、`RemoveSubtree`を公開する。Attach／Detachの既定はWorldを保持し、`preserveWorld:false`でLocalを保持する。子は親より先に宣言できる。循環・不明parentを拒否する。階層評価は再帰を使わず、4096段でもstackを消費しない。

各編集は私有候補へ適用し、全参照・容量・Worldを検査後に一度だけ採用する。失敗時は元の階層・Revisionを保持し、入力列挙からの再入変更も拒否する。入力配列は複製し、公開観測はimmutable。IDは1〜128文字の有効UTF-8、空白のみ／制御文字を拒否。最大4096node、各16component、所有する文字／行列／component payloadの論理合計16MiB。GPU・driverのmemory予算ではない。

## ComponentとPrefab

`SceneComponent`はTypeId・Version・canonical JSON data・名前付きObject参照。最大payload8192 UTF-8 bytes、参照64。`JsonTypeInfo<T>`を明示する`From`／`Read`でゲーム独自の型を使用できる。CLR Type・plugin object・callbackを保持しない。JSON内の任意文字列をObject参照と推定しない。複製で置き換える参照は`References`へ宣言する。

`ScenePrefabAsset.Capture(graph,rootId)`は子孫とcomponentを所有し、template外参照を拒否する。`Instantiate(destination,instanceId,placement,parentId)`で全IDを`instanceId/templateNodeId`へ置き換え、component参照も同じmapで置き換える。根Localは`templateRootLocal * placement`。templateの祖先Worldは含めず、destination parentへ新しい根を接続する。重複ID・長すぎる名前空間・不正parent・容量超過では部分生成しない。返す`ScenePrefabInstance.NodeIds`から複製先を取得できる。

これは任意の**制作componentデータ**を持つPrefab。実行Componentには次の既存ECS経路を使う。CLR Componentの自動構築・ECS schema登録・Collider生成・GPU登録を暗黙には行わず、P0-05の明示Bindingで接続する。階層とECSを一体で配置するBindingの未完成はP0-03へ残す。

## 既存ECSへのPrefab生成

`Engine.Simulation.EcsWorld.DefinePrefab(definitions)`は、登録済みschemaに属する任意の`EcsComponent`を持つtemplateを検査する。`CapturePrefab(entityIds)`は現在の実Component値からcaptureする。最大256entity、template外へのEntity参照を拒否し、self／前方／相互参照は保持する。CLR objectや新しいComponent runtimeを作らず、既存のschema・数値・保存契約を使う。

`InstantiatePrefab(prefab, identityMap)`はtemplate EntityIdから複製先UUIDへの完全な一対一mapを要求する。全ComponentとEntity参照を置き換え、全entityの生成後に既存`Publish`でまとめて検査・採用する。重複ID、schema／registry不一致、不正Component、容量超過などではallocator・RNG・Tick・pendingを含む旧Stateを保持する。既存`CreateEntities`のprefix参照検査は変更しない。

`EcsPrefab.Save/Load`は既存のentity／value codecを再利用する別Asset形式`ECSPRF01`・schema1・registry fingerprint・SHA256。最大4MiB。Loadしたtemplateのschema値はInstantiate時に対象registryで再検査する。通常のECS World Save形式は変更しない。生成後のComponent値と参照は既存の`EcsWorld.Save/Load`で再開できる。階層のfloat座標をECSへ自動コピーしない。これらのAPIはowner threadから呼ぶ。

## 保存と診断

`SceneGraph.ToJson/FromJson`は`scene-graph-v1`、Prefabは`scene-prefab-v1`のschema1。node／component／参照をordinal順で出力する。行列はLocal16floatを保存し、WorldはLoad時に再評価する。重複property、未知field、未知schema、非有限値、不正参照、循環、32MiB超のJSONを拒否する。既存Simulation Save／Replayのschemaと独立で、float表示の保存を決定論的物理の完全保存とは呼ばない。

診断は`GameException.Code`：`SCENE_NODE_MISSING`、`SCENE_NODE_DUPLICATE`、`SCENE_HIERARCHY_CYCLE`、`SCENE_TRANSFORM_NONFINITE`、`SCENE_PARENT_SINGULAR`、`SCENE_REFERENCE_UNRESOLVED`、`PREFAB_EXTERNAL_REFERENCE`など。構造のInspectは`Nodes`、対象の`Get`、`Children`、`Revision`。

## 最小例

```csharp
var source = new SceneGraph();
source.Create("ship", Matrix4x4.Identity);
source.Create("mast", Matrix4x4.CreateTranslation(0, 2, 0), "ship");
source.SetComponent("ship", new SceneComponent("game.health", 1, "{\"hp\":100}"));
var prefab = ScenePrefabAsset.Capture(source, "ship");
var level = new SceneGraph();
var instance = prefab.Instantiate(level, "ship-01", Matrix4x4.CreateTranslation(10, 0, 0));
level.SetLocalTransform(instance.RootId, Matrix4x4.CreateTranslation(20, 0, 0));
Matrix4x4 mastWorld = level.Get(instance.NodeIds["mast"]).WorldTransform;
// 公開RenderSceneBuilder.AddInstance／SetTransformへmastWorldを渡す。
var resumed = SceneGraph.FromJson(level.ToJson());
```

検証入口：`pwsh -File eng/verify-scene-foundation.ps1`。[独立したDLL使用例](../examples/ScenePrefabStarter/README.md)も参照。Windows CoreCLRのCPU検証であり、GPU・配布SDK・Web・NativeAOTは対応する実行結果と分ける。
