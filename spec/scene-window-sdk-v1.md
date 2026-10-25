# 操作Windowのbinary SDK profile v1

2026-10-19。[Input／Window／Camera](input-actions-window-v1.md)、[画面選択](pointer-picking-v1.md)、[入力記録／Logic](input-recording-logic-v1.md)を、[binary SDK](binary-game-sdk-v1.md)から生成するゲームへ接続する。初回は[Window SDK工程](../plans/instant-game-window-sdk-progress.md)、機能の追加配布は[操作・再生SDK工程](../plans/instant-game-interaction-sdk-progress.md)。

## 参照と生成

既存のscene family／scene-game-v1（schema10、10 assembly）を保ち、scene-window family／scene-window-v1（schema11）を追加する。新profileの直接参照はGameplay.Scene／Platform.Windows／Rendering.Vulkanの3本に固定する。推移閉包はCore／Contracts／Gameplay／Assets／Gameplay.Scene／Platform.Windows／Simulation／Physics／Physics.Session／Rendering／Rendering.Vulkanの11 assembly。

既存profileの参照を広げず、新規の固定profileだけでPlatform.Windowsを許可する。参照の置換・重複・追加を拒否する。CoreCLR／NativeAOTとも配布ILを参照し、CoreCLRのreload provider／Roslynは要求しない。既存のSDK manifest schema1、payload hash、固定package feed、gameの相対bindingを使う。

```powershell
# Source checkoutで配布物を作る
pwsh -File eng/engine.ps1 sdk build

# 配布先で、作ったSDKと並べてゲームを生成する
pwsh -File EngineSdk/new-game.ps1 -Template scene-window -Name MyWindow
pwsh -File EngineSdk/build-game.ps1 -Project MyWindow
pwsh -File EngineSdk/build-game.ps1 -Project MyWindow -Runtime NativeAOT
```

生成されるゲームのCompileはProgram／SceneGame／Pngの3 file。namespace／usingを生成名へ接続する。Engine ProjectReferenceは0。参照用sources/を持たない配布物からも生成・Buildできる。ゲーム作者はSceneGame.csのPrimitive／ECSと、Program.csのAction／Controller／host loopを編集する。

## 実行

```powershell
dotnet path/to/MyWindow.dll EngineSdk/shaders new-run-directory
# NativeAOTは同じ引数をexeへ渡す
path/to/MyWindow.exe EngineSdk/shaders new-native-run-directory
```

左ClickでPrimitiveを選び、同じEntityのhealthを下げてScoreへ渡す。紫cubeはSceneGraphの実Transformをdragする。右dragでlook、WASD／QEでfly移動、Shiftで加速、SpaceでScore、Rで紫cubeの描画登録を交換して旧captureを取り消し、Escで終了。focus／capture喪失時に保持を解除する。新規outputを要求する。Shader compilerは不要で、同梱version2 Materialを読む。通常表示の画像readback／CPU画像転送は0。

起動時にScene／Prefab／保存再開等9条件のSelfCheckを行い、物理をtick400まで進めて、drag用Entityの追加をtick401へcommitする。各入力frameで1Session tickと1Logic tickを進める。終了時はSessionの物理／ECSをsession.bin、別ownerのgame-owned Logic Scoreをlogic.bin、紫cubeをscene-graph.jsonへ保存し、tick／hashと回収情報をwindow.jsonへ記録する。これらをまとめた全ゲームcheckpoint、Camera／入力保持のcheckpoint、Load UI、Scene切替は別工程。

input.jsonは各frameのAction／Pointer／実使用dt／logical surface／累積lossを記録する。`--replay previous-run/input.json`で同じ初期sceneから同じupdate経路を再実行する。live入力はdrainし、Esc／window閉鎖だけを許す。保存surfaceを選択計算へ使い、現在のpresentation windowの実寸と区別する。記録はboundedで、上限時に記録だけを停止し、window.jsonにrecordingComplete=false／prefix長／stop codeを残す。16MiBの上限まで永続的に全gameplayを記録できるとの保証はしない。

`--self-test`を追加すると、実Win32 windowへmessageを送り28Presentで終了する。Click／往復drag／最後のUp、移動、repeat、key-up、実focus喪失、resize、登録交換のcapture取消、4,500sampleのoverflow取消、Action→Score、拒否経路を検査する。遠景への6段階移動も保存したCamera入力で駆動し、testだけのCamera Resetを使わない。選択／drag後／近／移動途中／遠の5枚をnative1920×1080で診断取得する。実Mouse／Keyboardの人間操作や実Gamepad／Touch確認と区別する。

`--self-test --replay previous-test/input.json`は同じ28frameを再生し、test messageを注入しない。SelfCheckと診断・期待値検査は有効。記録と再生のsession／Logic／input／SceneGraph、5PNGを比較する。最終health99／Score2／Session429tick／Logic28tick。game-owned LogicWorldとPrimitive Sessionは別のstate ownerで、healthを二重に保持しない。

## 検証と境界

`eng/verify-scene-sdk.ps1 -Window`は、非Source payloadだけをcheckout外の新規directoryへコピーし、空のconsumer cache／SDK内feedから生成・Build・実表示・別process再生する。Compile 3fileが生成game内にあり、engine Source／ProjectReferenceが0であること、9SelfCheck、記録28＋再生28Present、前述9fileのruntime内一致、runtime間Session／Logic一致を確認する。startup保存検査は同一Sessionの12tick継続比較であり、CLI用の256＋64対320検査とは別に記録する。既存CLIの検査はWindowなしの同scriptで行える。

Windows x64のみ。固定.NET 10.0.401、PowerShell7、Native用C++工具という配布前提を継承する。Web、実deviceの認証、他Camera群、UI text／IME／UI選択、任意描画解像度は残る。選択はGPU変形／coverage前のCPU Mesh。resizeはswapchain表示extentを変え、GPU描画は1920×1080固定。画像／float dragのruntime間完全一致や自然物の参考品質・60FPSを契約しない。
