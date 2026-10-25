# 制作基盤G2 — 画面選択・Click／Drag

2026-10-19。[49カテゴリの目標](instant-game-capability-roadmap.md)のP0-08を進める。[公開契約](../spec/pointer-picking-v1.md)。

## 実装

RenderingへScreenRay／ScreenViewportとRenderSceneFrame.CreatePickerを追加。既存RenderViewInputsからnear／farを逆変換し、owned CPU Meshのindexed triangleへrayを通す。Local boundsとinverse transformを使い、近い面、world位置／Normal、UV／barycentricを返す。Geometryを全instance分複製しない。Builderの既存MotionIdentityにあるowner／generationをRenderPickIdentityへ接続した。

Gameplayへ順序付きPointerSample、Platform.WindowsへTakePointerEventsを追加。Down／Move／Upの位置とmessage時のclient sizeを保持し、focus／capture／touch取消を通知する。移動は合成せず、往復dragをclickへ戻さない。4096sampleを超えるとCancelAllへ置き換え、Takeまで追加を捨ててDroppedPointerSamplesへ記録する。通常upのReleaseCaptureを重複取消にしない。

Gameplay.SceneのPointerInteractionはEnter／Exit／Down／Up／Click／DragStart／Drag／DragEnd／Cancelを返す。固定grab plane上のworld delta、画面外capture、閾値内への戻り、target世代変更／viewport変更／focus取消を扱う。Refreshは静止pointerのhoverとcaptureを更新し、native sequenceを消費しない。

PrimitiveRenderBinding.TryResolveからEntity UUID／full handleへ接続した。同期前に同じUUID／ColliderIdへ再生成されても、ECS lifetimeが違えばdrawを再登録してrender identityを変更する。古いdrawや削除Entityの解決を拒否する。Shapeの原子的検査・旧描画保持は維持する。

## CPUと互換性

[cpu-v3](../artifacts/instant-game-picking-20261019/cpu-v3/report.json)で53条件。Pixel半中心／offset、perspective／orthographic、near／far、UV／Normal、近接順・filter、回転／非一様scale、owned snapshot、登録再利用、短click、往復drag、画面外、focus／viewport／削除取消、Touch相当の別pointer、静止hover、Entity解決／再生成を確認した。

Windowの最終2変更は、up位置とoverflow時surface sizeの保持。Gameplay等を同byteで再利用し、Platform.Windowsだけを[22.93秒・警告0error0で限定Build](../artifacts/instant-game-picking-20261019/platform-build-v4.log)し、[53条件を再実行](../artifacts/instant-game-picking-20261019/cpu-v4-tests.log)した。[runtime-v4](../artifacts/instant-game-picking-20261019/runtime-v4/Engine.Platform.Windows.dll)が最終DLL。途中cpu-v1の46、v2の51、v3の53を保持する。

[NativeAOT](../artifacts/instant-game-picking-20261019/native-v1/report.json)も実ILC／exeで53条件passed。旧compiled test DLLへ新runtimeを差し替え、[Primitive53](../artifacts/instant-game-picking-20261019/legacy-regression/primitive.log)と[Input／Camera36](../artifacts/instant-game-picking-20261019/legacy-regression/input.log)を確認した。旧自由Camera demoも新DLLで[28Present](../artifacts/instant-game-picking-20261019/legacy-window/gpu/window.json)、RMB／W／focus／resize・回収を維持した。

## 独立ゲームと実GPU

[PointerPickingStarter](../examples/PointerPickingStarter/README.md)はengine ProjectReference0、game Compile3file。Vulkanは前工程の同ABI DLLを再利用し、EngineBuildを増やしていない。BodyのclickでUUID／full handleを解決してHP100→99、紫のrender-only objectは明示ECS対応を確認し、SceneGraph→Rendererのdragへ接続する。物理poseへfloatを書き戻さない。

最終は[completion receipt](../artifacts/instant-game-picking-20261019/picking-completion.json)、[CoreCLR v4](../artifacts/instant-game-picking-20261019/window-coreclr-v4/report.json)／[NativeAOT v3](../artifacts/instant-game-picking-20261019/window-native-v3/report.json)。各28Present、Click1／DragStart1／Drag3／DragEnd1／Cancel2、Entity更新、登録再生成、focus、resize、4500messageのoverflow取消を確認した。自動Win32 messageであり、物理device操作とは区別する。Cameraを近から遠へ6回動かし、操作前後・近・中・遠の5枚を実GPUから取得する。

通常画像readback／CPU画像転送0、明示診断5回のみ。Renderer133/133／Presenter24/24、handle9/9、終了allocation0。SessionとSceneGraphは別保存で、Camera／入力保持を含む全game保存ではない。runtime間のSessionは6,688byte一致。Graphはfloat座標が微小に異なり、同byteを要求しない。[画像比較](../artifacts/instant-game-picking-20261019/image-comparison-final.json)は、選択／drag／近が各38pixel最大55階調、中23pixel最大94階調、遠8pixel最大26階調の差。Graph位置差と同じくfloat演算・raster境界の差は仮説で、原因を特定済みとはしない。Source／runtime hashはreceiptに残す。

## 見た目と条件

[選択](../artifacts/instant-game-picking-20261019/window-coreclr-v4/gpu/selected.png)／[drag後](../artifacts/instant-game-picking-20261019/window-coreclr-v4/gpu/dragged.png)／[近](../artifacts/instant-game-picking-20261019/window-coreclr-v4/gpu/near.png)／[中](../artifacts/instant-game-picking-20261019/window-coreclr-v4/gpu/travel.png)／[遠](../artifacts/instant-game-picking-20261019/window-coreclr-v4/gpu/far.png)。黄色markerと紫cubeの移動、native1080pの近遠・中間のつながりを実画像で確認した。

同Source／runtime、同Shader／default Material、1920×1080、Historyなし。Body4＋紫cube＋marker、click後tick402を固定。light eye(5,7,4)／target(0,0,0)、Ambient .35／LightIntensity2／Exposure1、Shadowなし。近22から遠28はScene／Graphを同じまま、eye(5,3.5,7)→(10,8,16)、target(0,.8,0)のCameraだけを変える。

紫cubeの浮遊は操作用の配置。primitive細分・輪郭alias、Shadowなしの弱い接触を画質制限として保持する。自然物の参考品質や60FPSを受理したものではない。

## 残り

CPU Meshを対象とし、GPU変形／Shader coverage／透明sort／UIを最終pixelとしてpickしていない。実Touch／Gamepad pointer、Web、入力recording／Logic接続、任意素材とECSの自動Binding、新しい配布SDK／生成例への収録は残る。53条件やWindows成功をP0-08全targetの完了としない。49カテゴリ全体を継続する。
