# 制作基盤G2 — 汎用Input・操作Window・Free Camera

2026-10-19。[49カテゴリの目標](instant-game-capability-roadmap.md)のP0-07／09／19を進める。[公開契約](../spec/input-actions-window-v1.md)。全49カテゴリは未完了。

## 実装と公開例

`Engine.Gameplay.InputActionMap`を追加。任意名、Keyboard／Mouse／Gamepad／Touch共通、Button／Axis合成、Q32.32のdeadzone正規化、pixel単位Delta、device別保持、snapshot、通常解放とfocus／切断取消を接続した。Gravity専用Router／tapeは保持する。

`Engine.Platform.Windows.GameWindow`を新設し、owner threadのWin32 messageとfocus、capture、resize、4つのXInput device、Touch pointerをadapterへ接続。`Engine.Gameplay.Scene.FreeCameraController`を追加し、右drag、WASD／QE、Shiftを公開Actionから動かす。短いdragがbutton-upより先にsnapshotへ届かなくても回転を残す。

`ForwardWindowPresenter`を追加。既存GPU external image経路を明示的な同process専用入口から再利用し、通常表示のCPU画像転送を増やさず任意Win32 windowへ表示する。従来のcross-process APIのself PID拒否は保つ。無効window・別thread・二重接続を拒否する。

[WindowSceneStarter](../examples/WindowSceneStarter/README.md)はengine ProjectReference0／game Compile3fileのDLL参照例。Shaderは前工程SDKの固定version2 Materialを利用する。新APIの配布SDK profile／templateへの統合は次の工程。

## 検証と観察

[CPU CoreCLR](../artifacts/instant-game-window-20261019/cpu-v1/tests.log)と[NativeAOT](../artifacts/instant-game-window-20261019/native-v1/report.json)で各36条件。任意Action、repeat、短いtap、複数device、対向key／analog合成、deadzone、multitouch相当sample、Delta、取消、所有snapshot、不正入力の旧値保持、Camera移動／短drag／pole制限／光の保持と同入力列の再実行を確認した。初回CoreCLRのBuildは警告0error0（150.10秒、tool出力に保持）、NativeAOTは実ILC／exe実行。

最終DLL例は[window-coreclr-v3](../artifacts/instant-game-window-20261019/window-coreclr-v3/report.json)／[window-native-v3](../artifacts/instant-game-window-20261019/window-native-v3/report.json)。両runtimeで実Win32 windowとGPUの28Present、短い右drag・W移動・repeat抑止・通常key-up・実focus喪失・resizeを確認した。無効HWNDの無割当拒否、window Pumpの別thread拒否、従来self PID拒否、二重接続拒否も実行した。自動Win32 messageによる検査であり、人間の実Mouse／Keyboard入力を操作した証拠とは区別する。

両方とも通常画像readback／CPU画像転送0、明示diagnostic4回だけ33,177,600byte。Renderer109/109・Presenter24/24、import handle9/9、終了allocation0。Physicsは同じtick400で固定し、session hashは両runtimeで`c851523d…bc2188e`一致。照明／露出／Source／Shader／Materialは同じ。native1920×1080の近・遠・Mouse操作後・Keyboard移動後を保存し、CoreCLRの近遠／MouseとNativeAOT近景を実際に閲覧した。

[近景](../artifacts/instant-game-window-20261019/window-coreclr-v3/gpu/near.png)／[遠景](../artifacts/instant-game-window-20261019/window-coreclr-v3/gpu/far.png)／[右drag後](../artifacts/instant-game-window-20261019/window-coreclr-v3/gpu/mouse-look.png)。形状の表示と構図の変化を確認。輪郭のalias・球／Capsuleの粗い細分とShadowなしの弱い接触は、この校正例の画質制限として残す。自然物の参考品質や60FPSを認証していない。

runtime間の画像は完全一致しない。最終[比較](../artifacts/instant-game-window-20261019/image-comparison-v2.json)では、近2pixel／Mouse15pixel／移動1pixel／遠1pixelの差。最大はMouse画像26階調、その他は1階調。原因は未特定であり、float演算やraster境界の丸めは仮説に留める。入力／回収の成功と画素一致の未達を分けて記録する。

## 途中の修正と残り

作者例の初回BuildでShaderPathsの引数不足を検出し修正。Native検証script初回は配列splatの構文を修正した。最初のNative windowは28Presentを完了したが、不要なSilk.NET.Maths参照の警告1を残したため撤去し、最終CoreCLR／NativeAOTのBuild／実行を再確認した。途中製品／ログは保持する。

Gamepad／Touchは共通sampleのCPU経路のみ検証し、実hardwareは未確認。Web、binding／recordingの保存codecとLogicRule接続、Follow／TPS／Orbit／Top-down、text／IME、pointer picking、任意解像度、SDK同梱は残る。P0-07／09／19全体を完了扱いにしない。
