# CameraRigStarter

公開DLLだけを参照するWindows例。Follow／FPS／TPS／Orbit／Top-downと既存Free Cameraを切り替え、SceneGraphのtarget、mouse操作、球ShapeCastによる壁の押し戻し、Camera Rigの保存復元を試せる。3Compile／0ProjectReference／11engine assembly。

```powershell
pwsh -File eng/verify-camera-scene.ps1 `
  -EngineProductRoot artifacts/instant-game-camera-20261019/runtime-v1 `
  -ShadersRoot artifacts/instant-game-gameplay-sdk-20261019/EngineSdk-v3/shaders `
  -OutputDirectory artifacts/my-camera-check
```

`-Runtime NativeAOT`も利用できる。既存出力は上書きしない。通常操作は上記で生成した製品を`--self-test`なしで起動する。

```powershell
.tools/dotnet/dotnet.exe artifacts/my-camera-check/product/CameraRigStarter.dll `
  artifacts/instant-game-gameplay-sdk-20261019/EngineSdk-v3/shaders `
  artifacts/my-camera-play
```

|操作|内容|
|---|---|
|1／2／3／4／5|Follow／FPS／TPS／Orbit／Top-down|
|0|Free Camera|
|右drag|FPS／TPS／Orbitの向き、Top-downのnorth回転。Followは固定offset|
|wheel|TPS／Orbitの距離、Top-downのscale。Follow／FPSは無視|
|WASD／QE|Rig時は作者targetを移動、Free時はCameraを移動。FreeのShiftで加速|
|F5／F9|セッション内のRig保存／復元。保存fileも出力へ残す|
|F10|終了|

targetはSceneGraphの作者操作node。静的Physics障害物と明示的に分離しており、target自身の衝突移動／重力／jumpはシミュレートしない。FPS時は自分のavatar描画を消す。Cameraの設定・状態とPhysics／Logic／Free Cameraを一括保存する例ではない。任意fileからの別起動loadは含めない。

自動操作は100Present・6mode、短い右drag／wheel／keyboard、壁による短縮、F5→変更→F9、対象削除→新Lifetimeで再取得、実F10入力を確認する。近景／移動／遠景と各mode等12枚のnative1920×1080 PNGを保存する。通常表示の画像CPU転送0・終了資源回収を検査する。実時間の60FPSや自然物の画質を認証するものではない。[公開契約](../../spec/camera-rig-v1.md)と[検証結果](../../plans/instant-game-camera-progress.md)。新Camera APIの配布SDK templateへの追加はG4の後続で行う。
