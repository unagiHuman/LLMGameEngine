# 汎用Input Action・Windows Window・Free Camera v1

2026-10-19。[49カテゴリの目標](../plans/instant-game-capability-roadmap.md)のP0-07／09／19に対する公開基盤。[検証記録](../plans/instant-game-window-progress.md)。

独立ゲームへの配布は[scene-window SDK profile](scene-window-sdk-v1.md)から生成・Buildできる。

## Input Action

`Engine.Gameplay.InputActionMap`は任意のAction名を受ける。既存のGravity専用`InputRouter`と保存tapeの契約は変更しない。

- `InputActionBinding`はAction、Source、Control、Button／Axis／Delta、整数範囲、Deadzone、Polarity（±1）を持つ。SourceはKeyboard／Mouse／Gamepad／Touch。1〜256binding、名前128文字、同Action／Source／Controlの重複を拒否する。
- Buttonは0／1。Axisは符号ごとにdeadzoneを取り除き、既存Fix64の除算でQ32.32へ正規化する。ButtonとAxisを同Actionへ合成できる。Source／Device／Controlごとに保持し、合計は±1へ制限する。対向keyは打ち消し、他deviceが保持中なら一つの解放だけで停止しない。
- Deltaはpixel／wheel等の入力単位を保持し、frame内で加算する。±1,000,000単位へ制限する。Deltaと保持型は同じAction名へ混在できない。
- `Submit`は未割当Controlを無視し、割当済みの範囲違反は変更前に拒否する。最大4096個の非zero保持Control。0と解放で退役する。Gamepad／TouchのDevice識別子を混ぜない。
- `TakeSnapshot`は所有した読取専用snapshotを返す。Pressed／Released／CancelledとDeltaを一度だけ消費し、保持値を残す。同frame内の押下→解放の両edgeも保持する。値の読取自体は消費しない。
- `Cancel`はfocus喪失・device切断・gesture取消、`Release`は通常のTouch離脱等で使用する。Source／Deviceを絞れる。通常の解放と取消を区別する。Map自体は単一threadから使い、別threadへはsnapshotを渡す。

BindingのJSON codec、既存InputTape／LogicRuleへの汎用接続は今後の統合対象。既存Gravityのtapeを新形式と見なさない。

## Windows adapter

新module `Engine.Platform.Windows`はGameplayだけに依存し、Rendererを固定しない。`GameWindow`はtitle／client size／visibilityを受け、HWND、client size、PointerPosition、SizeRevision、Focused、IsOpenを公開する。`PumpEvents`が当該windowのmessageを処理してsnapshotを返す。生成／Pump／Close／Disposeは同じowner threadに限る。

|Source|Control／範囲|Device|
|---|---|---|
|Keyboard|a〜z、0〜9、shift／control／alt／space／escape／enter／tab、矢印。その他は`key-XX`。0／1|keyboard0|
|Mouse|left／right／middleは0／1。capture中のdelta-x／delta-yはclient pixel。wheelはWin32の整数delta（通常120／notch）|mouse0|
|Gamepad|XInput left-x／left-y／right-x／right-yは±32767、triggerは0〜255。a／b／x／y、shoulder／stick／dpad／start／backは0／1|gamepad0〜3|
|Touch|contactは0／1。position-x／position-yはclient内を0〜32767へ正規化|touch＋pointer ID|

KeyのOS repeatは保持値を変えない。Mouseは明示button gestureをcaptureし、最初の位置を基点にする。focus喪失、capture取消、device切断で保持を解除する。Touch由来の合成Mouse messageは重複入力にしない。Gamepadのpollはfocusのあるwindowだけで行う。Global keyboard polling、cursor位置のquery／warp／clipは使わない。

実hardwareのGamepad／Touch操作とWeb adapterは未確認。キー割当の実行中UI編集、text／IMEは本APIの対象外で別工程。

## Free Camera

`Engine.Gameplay.Scene.FreeCameraController`は入力とHostを分離する。DefaultBindingsは右dragでlook、WASD／QEでfly移動、Shiftで加速。Action名と速度／感度はSettingsから変更できる。

Mouse角度はpixel差分、移動は0〜.25秒のdelta timeから計算する。対角移動の速度を正規化し、pitchは極の手前へ制限する。短いgestureが同frame内で解放されても最後のdeltaを適用し、取消gestureは回転へ適用しない。`Apply`はauthored cameraのprojection／光／露出を保持しEye／ViewDirection／ViewProjectionを更新する。正射影入力は拒否する。

このControllerは衝突を持たないfly camera。地面追従FPS／Follow／TPS／Orbit／Top-downは別途実装する。Cameraはfloatであり、runtime間の画素byte完全一致を契約しない。

## Vulkan local presentation

`ForwardRenderer(..., gpuPresentation:true)`の`CreateWindowPresenter(HWND)`を追加。Current process／同Win32 threadの有効なwindowだけを受ける。`ForwardWindowPresenter.Present(ForwardFrameInput)`で既存の汎用forward sceneを表示できる。Target宣言済みのSceneには既存の`RenderSceneFrame, sceneId`経路もある。

内部は3つの専用external imageとready／release semaphoreを同process内の既存Presenterへ渡す。9つのduplicated handleの所有権を一度だけ移し、import失敗でも二重closeしない。既存の公開cross-process APIはself PID拒否を保つ。Renderer一つに一接続。無効HWND／別thread／二重接続を拒否する。

通常Presentの画像readback／CPU画像転送は0。明示diagnosticだけ元画像1920×1080をGPUから回収する。現行gpuPresentationの描画解像度は1920×1080固定で、window resizeはswapchain側の表示extentを更新する。任意描画解像度／動的解像度のAPIは別工程。

Presenter→Renderer→Windowの順にDisposeする。近景／遠景／短い入力移動の画像と、通常転送・診断readback・各資源の回収を分けて記録する。Present回数を60FPSや自然な材質の受理へ読み替えない。
