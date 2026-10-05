# 並進Kinematic・移動床

2026-10-04の「次よろしく」でW43のKinematic body、W44のpending完全保存、W47の移動床Labへ進んだ。[事前契約](../spec/physics-kinematic-v8.md)、[物理計画](deterministic-physics-plan.md)を参照。

## APIと範囲

`RigidDynamicsWorld(..., kinematicBodies: [100])` は指定したstatic primitive/flat Compoundを無限応答massの並進Kinematicとして扱う。姿勢は固定、角momentum0。重力・Impulse・位置補正で目標は変わらず、相対速度は通常接触/摩擦/Joint/CCDへ入る。移動Mesh/Plane、回転Kinematic、一般character controllerは後続。

```csharp
long s = Fix64.Scale;
var rider = RigidShapeMassProperties.CreateBody(1, s,
    RigidGeometry.Sphere(s/8), new(0, s/4, 0));
var floor = RigidShapeMassProperties.CreateBody(100, s,
    RigidGeometry.Box(new(s, s/8, s)), default, isStatic: true);
var world = new RigidDynamicsWorld([rider, floor],
    settings: new(new(0, -8*s, 0), 0, s/2, true),
    sleep: new(), kinematicBodies: [100]);
world.SetKinematicTargets([new(100, new(s/64, 0, 0), PhysicsQuaternion.Identity)]);
var pendingSave = world.Save();
var resumed = RigidDynamicsWorld.Load(pendingSave);
var result = resumed.Step();
```

目標の各成分移動量は1/8m/Tick以内（速度8m/s以内）、座標±1024m。Orientationは固定raw姿勢と同一に限る。目標batchは所有コピーで置換し、無効batchは旧pendingを保持する。次Tickに未指定のbodyは速度0へ停止する。Tick終端は1rawの移動でもexactで、起点と累積時間から評価するためCCDの時間分割で丸めを積み増さない。

Kinematicは全primitive CCD seedで、接触/Jointのdynamic peerと当Tickに衝突したdynamic responderへCCDを伝える。別Tickに独立して続く高速運動は従来のcontinuousBodies指定を使う。Kinematicを通してdynamic Islandを統合せず、物理接触/Jointでwakeする。閾値以下の低速でも接続中はsleepしない。filter/Trigger除外は接触wakeを生まず、Joint拘束はfilterから独立する。

static同士の応答DOFは0なので、Kinematic目標はstatic床/壁を通過できる。目標を止めるcontrollerではない。dynamicを壁へ押し込む等の解が無い入力は既存のCCD/数値/位置予算で拒否し、全Stateとpendingを保持する。CCDのhitは4096raw ProximityBandで厳密physical first-touch保証ではない。

## 保存と互換性

非empty Kinematic IDのWorldだけ `PHYKIN08` を追加する。固定ID/姿勢、pending target batchとv7以下の完全Worldを保存し、decode時には各nested検証前へKinematic contextを渡す。速度±8m/s/64raw倍数、角momentum0、static flag、固定姿勢、target範囲、所有ID、strict順序/canonical/SHAを検査する。RestoreはKinematic位置を可変Stateとして扱い、ID/形状/固定姿勢と既存topologyの一致を要求する。Kinematic無しの旧Save/fingerprintは維持する。

レビューで、Quaternion normの二回丸めを既存の一回丸めへ統一し、Queryのsynthetic bodyからKinematic flagを除いた。TOI responderをSubstepを越えて当Tick中保持する。FrontOnly Meshの純winding curve退出証明は現在pose/velocityから接触にも適用し、候補の一時集合によって保存/復元時の幾何が変わらないようにした。

## 検証記録

事前確認 `artifacts/physics/kinematic-preflight-v5` はCoreCLR **1,071検査 / 234新payload行** を通過。全primitive定速/停止、raw±1〜3、無限mass normal衝突/解析Impulse、Coulomb摩擦とμ0対照、低速床/垂直lift、接触wake/独立Island/filter/Trigger、Joint支点、Query State保持、pending所有/別PID用128Tick suffix、再hash破損拒否を含む。旧数値予算は維持した。

preflight-v1はNuGet監査の接続NU1900で停止。v2はrootのout parameterをlambdaから読んだCS1628でBuild停止し、foreachへ修正。v3は自由Ballの定速追従後も最終Impulseが残るというProbeの誤前提で失敗し、その条件だけを除去した。v4は1,055検査/230行成功、v5で低速quiet抑止・Mesh裏からの退出・明示/暗黙CCDの圧縮拒否を追加確認した。各失敗runを保持する。

全回帰初回 `artifacts/physics/kinematic-20261004-v1` はNU1004でlocked restore停止。preflight-v1のnon-locked CoreCLR restoreが依存lockを変更したため、NativeAOT設定へ戻し、`artifacts/physics/kinematic-lock-repair/comparison.json` で前回v7と4本全SHA一致を確認した。依存版は変更していない。

全回帰の最終run `artifacts/physics/kinematic-20261004-v2` はWindows x64 CoreCLR/NativeAOT/CoreCLR repeat各 **48,698検査 / 15,495行 / 21,498,184bytes**。全payload SHA `2eb97bcf10bab92228dfff4eeecfe7daf864351f6bbf813c6fc5bd020c00d0f8` が一致し、旧v7の15,261行SHAを保持した。11領域×両Runtimeの別PID128Tick suffix（Save/全event）とfinal binaryが一致。99Source実行中変更0、28 commands、402 wrapper検査、48比較（正常46＋意図した破損control2拒否）を確認した。

Lab初回 `artifacts/physics-lab/kinematic-20261004-v1` は両Runtime各341検査・実GPU、各417操作/388Step/418Frame/431Paint、正常Renderer Created225/Destroyed225/live0/allocation0を確認した。しかし実行中に共有描画の `RenderShaderAuthoring.cs` と `RenderingAuthoringCatalog.cs` が変更され、150Source中2file差分によってwrapperは失敗した。同一Source認証に含めない。実画面の凡例をSphereの実際の島色（orange/purple）へ合わせ、安定したSourceで再検証する。CPU物理の99Sourceには描画を含めず、最終v2の一致を維持する。

描画側の完了とBuild/GPU排他を確認した後、最終Lab `artifacts/physics-lab/kinematic-20261004-v2` は両Runtime各 **341検査 / 417実UI操作（全適用） / 388Step / 418Frame / 431Paint** を通過。全273行/703,888bytesのState SHA `aa1266e257420967106637a4f89e14feceaf7bfa165d9b5c56c81469070d0d73` が一致し、150Sourceの実行中変更0。各Renderer Created225/Destroyed225/live0/allocation0、submitted/completed437/437、poisoned=false。両Runtimeの[移動床実ウィンドウ画像](../artifacts/physics-lab/kinematic-20261004-v2/CoreCLR/kinematic-platform-window.png)は同一SHA `46bebe85f087ef2a1452f51cfcd9322c3f9e6ece4392adb67b4439caf0c57b80`。床の位置0.250m/速度0.500m/s、支点Y2.031m、2独立島、Joint誤差と正しい色凡例を確認した。

## Labと起動

9番目 `KinematicPlatforms` は水平摩擦床と垂直に動くBall Socket支点を表示する。固定rawの三角波目標をTickから生成し、Save/Load/Replayで同じ入力を再実行する。黄色がKinematic、HUDに位置/速度/Joint誤差を表示する。一般scene編集や任意Kinematic入力のUIではない。Vulkan Color readback→Win32/GDI表示であり、GPU direct Present/速度評価は別工程。

```powershell
pwsh -NoProfile -File eng/verify-physics.ps1
pwsh -NoProfile -File eng/verify-physics-lab.ps1 -OutputDirectory artifacts/physics-lab/kinematic-check-new -Gpu
pwsh -NoProfile -File eng/engine.ps1 physics lab --output artifacts/physics-lab/kinematic-view-new --scenario KinematicPlatforms
```

一般ECS World/SDK・Console接続、一般controller/step-up/slide、回転target、任意長Cast/連続Trigger、長期大規模性能、ARM64/他OS/G5、Clone/CI/正式保存点は未認証。次はWorld統合と入力/commandの共通所有、または限定Capsule controllerを独立した受入範囲で進める。
