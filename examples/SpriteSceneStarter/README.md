# SpriteSceneStarter

公開DLLだけを使う4Compile／0ProjectReferenceのWindows例。1枚のAtlasから4Spriteを表示し、XY移動／回転／scale、Pivot、UV Flip、透過の表示順、Texture frame差替え、alpha付き選択と保存復元を試せる。背景は共有Forward hostの実opaque plane、Spriteはworld XYのunlit layer、HUDはその上に描く。

```powershell
pwsh -File eng/verify-sprite-window.ps1 `
  -EngineProductRoot artifacts/instant-game-sprite-20261019/runtime-v3 `
  -ShadersRoot artifacts/instant-game-gameplay-sdk-20261019/EngineSdk-v3/shaders `
  -OutputDirectory artifacts/my-sprite-check
```

`-Runtime NativeAOT`にも対応。既存出力は上書きしない。通常操作は生成した製品を`--self-test`なしで起動する。

```powershell
.tools/dotnet/dotnet.exe artifacts/my-sprite-check/product/SpriteSceneStarter.dll `
  artifacts/instant-game-gameplay-sdk-20261019/EngineSdk-v3/shaders `
  artifacts/my-sprite-play
```

WASD／右dragでPan、wheelでcursorを基準にZoom、QEでCamera回転、Shiftで加速。X／Yは四分割画像のFlip、Oは赤青Spriteの前後順、Bはcoinのframe差替え。左clickで透明孔を考慮して選択する。F5はSprite Scene＋Camera＋Tweenを同セッション内へ保存しfileも出力、F9で読込、F10で終了。任意file pickerや他ownerを含む完全game checkpointは含めない。

自動操作は90Present、Flip2／order1／frame差替え1／Save1／Load1、候補Restore失敗時保持、左clickで最前面redの選択1、同名Sprite再生成による旧handle失効を確認する。診断captureで赤青alpha順の2画素とFlipの2画素を数値検査し、近景／回転移動／遠景など12種類のnative1920×1080 PNGを残す。通常表示の画像CPU転送0、終了時に描画／handle／Font資源を回収する。[API契約](../../spec/sprite-scene-v1.md)と[検証記録](../../plans/instant-game-sprite-progress.md)。

表示数・Texture数・GPU確保のpeakと、warm後のCPU Present中央値を記録する。Sprite pass単独のGPU時間と実時間60FPSは未認証。SpriteとHUDを合わせた既存上限512quad／32Textureを保つ。新APIのSDK template追加、Flipbook／Tilemap／2D Physicsは後続。
