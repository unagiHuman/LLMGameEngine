# G4 scene binary SDK v1

Camera Rig・Tween／Curve・Sprite／Atlas／Camera2D・Flipbook・2D Physics・Tilemapを、既存のWindows x64 `scene-window` familyに接続する。エンジンの実装は配布DLLで提供し、生成ゲームはゲーム固有C#だけをCompileする。`sources/`は任意の参照資料である。

|Template|Schema|ゲームC#|Factory|主な保存owner|
|---|---:|---:|---|---|
|scene-camera|17|3|SceneGame.Create|CameraRigController|
|scene-tween|18|3|SceneGame.Create|TweenPlayer・SceneGraph|
|scene-sprite|19|4|SceneGame.Create|SpriteScene・Camera2D|
|scene-flipbook|20|4|SceneGame.Create|SpriteFlipbookPlayer・SpriteScene・Camera2D|
|scene-physics2d|21|4|SceneGame.Create|Physics2DScene・SpriteScene・Camera2D|
|scene-tilemap|22|4|SceneGame.Create|TilemapMap・Physics2DScene・Camera2D|

11 engine assemblyの公開列・source列・shader列・factory・serializer・migrationをdescriptorで固定する。不正descriptorは書き込み前のschema検査で拒否する。既存15 templateのschema・出力内容は維持する。新schemaは旧SDKへ後付けしない。

```powershell
pwsh -File ./EngineSdk/new-game.ps1 -Template scene-tilemap -Name MyTiles -OutputDirectory ./MyTiles
pwsh -File ./EngineSdk/build-game.ps1 -Project ./MyTiles -Runtime CoreCLR
pwsh -File ./EngineSdk/build-game.ps1 -Project ./MyTiles -Runtime NativeAOT
# 上記の実製品pathを使う。outputは毎回新しい場所にする。
dotnet ./Products/CoreCLR/MyTiles.dll ./EngineSdk/shaders ./run-core --self-test
./Products/NativeAOT/MyTiles.exe ./EngineSdk/shaders ./run-native --self-test
```

`build-game.ps1`は実製品の絶対pathを表示する。`--self-test`を省略すると操作を続けられる。全templateでF5保存、F9読込、F10終了。3Dは右dragとWASD／QE、2Dは右drag／WASDのPan・wheelのZoom・QE回転。Camera例は1〜5でRig／0でFree、Tween例はSpace停止再開・R再開・J Seek・C取消。Sprite例はX／Y反転・O表示順・B frame、Flipbook例は画面内の再生操作を使用する。2D Physics／Tilemapは左右矢印とSpace jump。Tilemapは左click配置、X消去切替、1〜4素材、R回転、F反転、L Layer、V装飾表示、G固定cell編集、B衝突再生成とactor初期化。

各例は入力と保存復元を通し、実Cameraの近景・遠景・移動をnative1920×1080 PNGへ明示Captureする。通常Presentの最終画像readback／CPU転送は0。明示Captureはこの通常経路の計測と別である。終了時renderer／presenter／NT handle／Fontの回収を確認する。保存はownerごとの明示契約であり、全gameのatomic checkpointには拡張しない。

2D Physicsは既存v15の単一upright capsule Characterと最大64Collider、static／平行移動kinematicに限定する。Tilemapは直交full-cellの静的Box bake、既存512quad／64body上限を維持する。Web・dynamic 2D・複数Character・Animation Event／Crossfade・autotile／isometric・live物理差分は別工程。GPU性能／60FPSや写実品質の認証をSDK統合の合格に含めない。

検証入口は `eng/verify-g4-sdk.ps1`。checkout外へbinary payloadだけをコピーし、空NuGet cache・offline feedから6gameを生成して両runtimeでBuild／実Window検査する。既存template比較は `eng/verify-g4-template-generator.ps1`。結果と実画像の確認は [G4進捗](../plans/instant-game-g4-sdk-progress.md)に記録する。
