# 固定Poseラグドールの制作 API v1

2026-10-08。テスト制作向けの独立C#ラグドール所有者と、接触Solverの同数値最適化。実測と拒否履歴は[進捗](../plans/physics-ragdoll-and-contact-solver-progress.md)を参照する。

## 最小 C# 例

```csharp
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;

long s = Fix64.Scale;
var recipe = HumanoidRagdollRecipe.Create(
    firstBodyId: 100, firstJointId: 1000,
    rootWorldPose: new(new(0, 3*s/2, 0), PhysicsQuaternion.Identity),
    instanceId: 1);
var bridge = recipe.CreateBridge(
    settings: new(new(0, -2*s, 0), FrictionRaw: s/2),
    planes: [new(10000, PhysicsVector3.UnitY, 0)]);

// ゲーム側の固定Poseアニメーション状態。初期例はrecipeのbind pose。
bridge.SetAnimation(recipe.BindWorldBoneStates);
bridge.EnterPhysics(bridge.WorldBoneStates);
bridge.Step();                         // 1/64秒。Impulse/Wrenchも渡せる。
var worldBones = bridge.WorldBoneStates;
var localBones = bridge.ReadLocalPoses();
byte[] checkpoint = bridge.Save();
var resumed = RagdollPoseBridge.Load(checkpoint);

bridge.BeginRecovery();                // 物理を止め、表示Poseを固定小数点で補間。
var displayed = bridge.BlendRecovery(recipe.BindWorldBoneStates, Fix64.FromRaw(s/2));
bridge.BlendRecovery(recipe.BindWorldBoneStates, Fix64.One);
bridge.FinishRecovery();               // 固定Poseアニメーションへ復帰。
```

rootWorldPoseは骨盤COMと骨盤骨のworld frame。Body IDは連続15、Joint IDは連続14を使う。floor/他ColliderとBody IDが重複すると通常のauthoring検査で拒否する。`InstanceId`は利用側が割り当てる。初期Pose・速度は固定小数点のauthoring dataとし、描画のfloat/GPU出力をSimulationへ戻さない。

`HumanoidRagdollRecipe`は約2.25m・63kgのT pose、15Body/14Joint。BallSocket10、肘/膝Hinge4（0〜3π/4）、隣接14pair除外で、他のself collisionは有効。足は横向きCapsule。最小radius1/8mに合わせた試験用mannequinで、実際の人型assetや関節軸へ自動retargetしない。`Bodies`/`Joints`/`BoneBindings`/`BindWorldBoneStates`は独立配列としてinspectできる。

上の床受入は重力−2m/s²・128Tick。settings省略時のpreset重力−4m/s²の床128Tickを認証したものではない。ゲーム用の重力・質量比・打撃・複数体は具体Sceneで別途確認する。

## 骨とCOMの契約

- `FixedBonePose`はQ32.32のPositionとcanonical Quaternion。`FixedBoneState`は骨world pose、骨原点のworld速度、world角速度。
- `RagdollBoneBinding(BoneId, ParentBoneId, BodyId, BodyLocalBonePose)`はBody COMからの骨offset/回転を持つ。Bone IDは1以上、親0は唯一のroot。配列順ではなくIDで対応し、親cycle/欠落/重複を拒否する。
- mappingは最大32、全Dynamic Bodyを一対一で覆う。Staticは未mappingでもよい。初回WorldはTick0で完全複製し、mapping/prototype/Instanceを固定する。
- `EnterPhysics`は`vCom = vBone − omega × arm`と、元の三段固定小数点演算による`Lworld = R Ibody Rᵀ omega`を使う。入力PoseのJoint anchor/axis/limit residualも検査する。成功時にTick0・cold warm stateの新しいSimulationGenerationを開始する。
- `ReadPhysics`は逆向きに骨原点速度を戻す。`ReadLocalPoses`はroot world/子parent-localで返す。`Physics`は独立cloneで、編集やStepをしても所有者へ反映しない。
- `BeginRecovery`は現在physics骨Poseを保持し、`BlendRecovery`は固定のposition/速度lerpとshortest-sign quaternion nlerp。alpha0/1は入力端点をexactに返す。表示の補間で、立ち上がりAI/Simulation teleport/IKではない。
- 全更新は候補検査後に公開する。不正Pose/入力/世代/保存の失敗は旧mode・所有world・generationを保持する。

## 明示したJoint位置反復

`World.WithDiscreteJointPosition64()`はTick0に限り、位置反復64回を選ぶ。recipeは既定でこれを選び、`CreateWorld(..., discreteJointPosition64:false)`は旧16回を使う。通常の`RigidDynamicsWorld`省略時は旧16回のまま。

対応はGeometry付きSphere/Box/Capsule、BallSocket/Hinge、通常discrete、Plane/Static primitive/物理Material。Mesh/Compound/Hull/CCD/kinematics/Sleep/安定化/JointTypesは具体拒否。旧Controller wrapperも`CONTROLLER_JOINT_POSITION64_UNSUPPORTED`で拒否する。一般Game/Controller経路の新profile対応を暗黙に追加しない。

32rowの連立投影、速度反復12、Body範囲、deep overlap/接触/Joint/角速度の許容誤差は変更しない。15Bodyは32rowを超えるため既存sequential fallbackを使う。位置補正でpredictive limitから離れた場合、既存の検査付きwarm-limit refreshを新profileにも実行し、適用済みv/Lを保持して不適合な次回accumulatorだけ捨てる。位置sweepは1Step当たり64→256回となるため、品質を選ぶ分の費用がある。

新numeric保存`PHYJP641`は選択を完全Worldの外側に保存し、上限8MiB+80bytes。旧schema/CID/bytesを変えない。旧wrapper内へのauthenticated Joint64埋め込みをdecode前に拒否し、malformed nestingでprofileが混ざることを防ぐ。fork/対象Topology/Material変更は選択を保持し、未対応の変更は候補失敗。Restoreはprofile違いを拒否する。

## 所有保存・発見・表示

`RAGPOSE1`はprototype/完全warm World/Instance/generation/mode/mapping/animation/recovery source/target/weightを保存し、最大4MiB。SHA・長さ・順序・数値・nested canonical bytesを照合する。`Restore`は同Instance・同mapping・同prototypeの保存だけを原子的に受理する。履歴全件は保存せず、現在の所有状態を保存する。

built `Samples.PhysicsController.dll`で機械可読の確認・発見ができる。

```powershell
.tools/dotnet/dotnet.exe <sample.dll> --inspect-ragdoll <saved.state> --output <new>
.tools/dotnet/dotnet.exe <sample.dll> --verify-ragdoll --output <new>
.tools/dotnet/dotnet.exe <sample.dll> --resume-ragdoll <midpoint.state> --expected <final.state> --output <new>
```

Inspectは`inspect.json`へ契約・mode/generation/Tick/profile・骨map・表示Pose・物理COM/v/L・Joint診断をraw値で出す。表示Poseと残っているphysics Worldを別に表す。受理した保存を読むだけで、所有状態へ書き戻さない。

Sampleの`RagdollSkinPresentation(recipe)`はfixed骨Poseを一方向にfloat行列へ変換し、既存`CpuSkinning.Apply`へ接続する。15骨のsegmented box meshで、collision Capsule/Sphereの正確な表面meshではない。共有するasset配列を外へ渡さない。毎回mesh/Save/hashを作る簡易例で、描画費用とPhysics.Step計測を混同しない。

```csharp
var skin = new Samples.PhysicsController.RagdollSkinPresentation(recipe);
var frame = skin.Frame(bridge, buildHash); // 公開ForwardFrameInput。Physicsは変更しない。
```

`--verify-ragdoll-skin --shaders <fixed-shader-dir> [--state <saved.state>] --output <new>`は実GPUのoffscreen表示とowner回収を確認する。可視Lab/Consoleの操作画面、一般animation importer/共有Game World内の一部骨mapping、SDK再配布、Joint付きCCDの32row超、長期64Hzは後続。

通常確認入口は`eng/verify-physics-ragdoll.ps1 -ProgramPath <built-sample.dll> -OutputDirectory <new>`。`-ShaderDirectory`を渡した時だけ短いGPU確認を追加する。今回checkoutのbuild対象は`src/Samples.PhysicsController/Samples.PhysicsController.csproj`で、`EnableGameDevelopment=true`を指定する。検証の実行条件と結果は[進捗](../plans/physics-ragdoll-and-contact-solver-progress.md)を参照する。
