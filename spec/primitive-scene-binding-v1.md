# Primitiveと物理・ゲーム状態のScene Binding v1

2026-10-19。[制作基盤の目標](../plans/instant-game-capability-roadmap.md)P0-05／06の公開経路。

## 配置と生成

`Engine.Assets.PrimitiveFactory`はBox／Sphere／Capsule／Planeを生成する。単位はmetre、Y-up、中心原点、右手座標。`Fix64`の寸法を受け、`PrimitiveDimensions`へQ32.32 raw値を保持する。描画頂点だけをfloatへ変換する。呼出し側は`Fix64.Parse("0.5")`等で寸法を明示する。

- Boxの引数は全幅・全高・全奥行き。半寸法は既存Fix64のnearest-even除算。面ごとにNormal／UVを分ける。
- Sphereは半径。Capsuleは半径と先端から先端の全高で、Y方向の半直線長は`height/2-radius`。半直線長0も可能。
- Planeは有限XZ面の全幅・全奥行き。表Normalは+Y。
- 外向き三角形、単位Normal、0〜1のUV。球／CapsuleのUV seamは位置とNormalを一致させ、極の面積0三角形は作らない。
- 返すMeshの配列は所有copy。hashは頂点・indexの実byte由来で、名前だけの違いでは変えない。従来の`ForwardGeometry`の形状・byteは変更しない。
- 正寸法・細分数を検査し、既存の65,536頂点／196,608 index容量を超える候補は拒否する。巨大な細分数を先に拒否し、配列確保前の算術overflowを防ぐ。

`Engine.Gameplay.Scene`は上位の接着モジュールであり、Assets側に物理依存を加えない。`PrimitivePhysics.CreateBody`は保持したraw半寸法から既存のBox／Sphere／Capsuleと質量・慣性を作る。既存物理の寸法・質量・姿勢・速度の制限をそのまま適用する。`CreatePlane`は同じ四隅をfixed姿勢で回し、既存`RigidStaticMesh.Cook`へ二面を渡す。Cook格子は1/65536mで、Cornerには最大半格子の丸めがある。有限表示を無限Planeの当たり判定で代用しない。

## Entityと状態の初期化

`PrimitiveSceneObject`に`EcsEntityDefinition`、Primitive、Material、fixed位置／姿勢／質量を指定し、`PrimitiveScene.Create`で既存`RigidDynamicsWorld`と`MutableRigidSession`を作る。物理IDは指定順の1開始、Entity UUIDは作者指定。固定寸法からColliderを作り、同じEntityに描画を対応させる。

追加した`MutableRigidSession.CreateWithInitialEntities`は、既存constructorを維持した新しいstatic入口。物理を進めずtick0で任意の登録済みComponentと名前を設定する。物理Binding／Poseはエンジンが注入する予約Componentで、作者による指定を拒否する。明示的な`EcsWorld.CreateEntityGraph`で全初期Entityを一括生成し、前方・循環のEntity参照と非物理Entityを許す。既存`CreateEntities`のprefix参照規則は維持する。不正参照・重複・容量超過では入力Worldを変更しない。初期Componentもlineage hashへ含め、初期状態が異なるSessionからのRestoreは既存規則で拒否する。

Sceneの`Session.Step/Save/Restore`をそのまま使う。独自のSolver・ECS・保存形式やfloatから物理への暗黙の逆変換は作らない。`PhysicsPresentation.World`はfixedのcolumn-vector回転を転置し、既存Rendererのrow-vector Worldへ一方向に変換する。

## 描画と寿命

`scene.Bind(renderSceneBuilder, scope, firstObjectId)`はGeometry／Material／Instanceを既存`TryEdit`内でまとめて登録する。Geometryは実byte hashが同じなら共有する。失敗時は登録・Revisionを保持する。`Synchronize`をStep／Restore後に明示的に呼ぶ。

同期はUUIDから現在のColliderを解決してから、全候補の姿勢と頂点／Normalを検査する。Entity削除後はdrawを除去し、Restoreで戻ると再生成する。初期定義と異なるCollider ID／形状／静的Meshに変更された場合は、古い形状のまま追従せず理由付きで拒否し、旧描画を保持する。形状の再制作は新しいScene／Bindingを用意する。BindingのDisposeは自分のInstance／Material／Geometryだけを解除し、呼出し側のCamera等は保持する。

## 対応範囲

このScene入口は既存default profileの小規模な3D剛体Sceneを対象にする（最大96 Binding、さらに既存Worldの種類別上限）。既存Sessionの条件に従い、最低一つのBodyが必要。PlaneだけのSceneにはこの入口を使わず、Primitive Mesh／static meshの個別APIを使う。Planeの動的Bodyは拒否する。

glTFの任意MeshからのCollider生成、階層Prefabと物理をまとめた保存／Instantiate、runtimeでの形状編集の自動再Binding、large-scale Scene factory、SDK同梱、Web統合はこの変更では完成していない。エンジンに存在する個別機能と、この入口で接続済みの経路を区別する。

検証・実製品・近遠の実GPU画像は[制作進捗](../plans/instant-game-primitive-progress.md)、独立DLL例は[PrimitiveSceneStarter](../examples/PrimitiveSceneStarter/README.md)に記録する。
