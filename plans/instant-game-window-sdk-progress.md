# 制作基盤G2 — 操作WindowのSDK接続

2026-10-19。[49カテゴリの目標](instant-game-capability-roadmap.md)の独立ゲーム入口を進める。[公開契約](../spec/scene-window-sdk-v1.md)。

scene-window family／schema11 templateを追加した。従来scene-gameの10 assemblyを保ち、新しい固定3直接参照／11 assemblyにだけPlatform.Windowsを含める。生成ゲームは3 source file／engine ProjectReference0を目標とし、既定MaterialをSDKから読む。

参照定義は[profile-v2](../artifacts/instant-game-window-sdk-20261019/profile-v2/report.json)で、10／11閉包と、第三参照の置換・余分な第四参照・重複参照の3拒否を確認した。初回検査は戻り値のProjectsをEngineProjectsと読み違えた検査scriptの不備で停止し、v2で修正した。エンジンの閉包不良ではない。

## 配布製品と独立consumer

通常の`eng/engine.ps1 sdk build --output`から[EngineSdk-v2](../artifacts/instant-game-window-sdk-20261019/EngineSdk-v2/README.md)を出力した。[export report](../artifacts/binary-sdk-export/9671cd5ed32a4d1a9dc4423da1fe6460/report.json)はpassed。10 profile、478 payload file／546,218,296byte、参照Source 2,101file。全payloadの長さ／hash／閉包を既存validatorで照合した。SDKの新規出力と、既存game／SDKの更新を区別する。

最終は[completion receipt](../artifacts/instant-game-window-sdk-20261019/sdk-completion.json)。[consumer-v1](../artifacts/instant-game-window-sdk-20261019/consumer-v1/report.json)で非Source payloadだけをcheckout外の`Temp/lgs-2bc3618c`へコピーし、空のNuGet cache・SDK内feedからゲームを生成した。参照sources/もengine checkoutも存在せず、gameのCompileは生成directory内の3file・engine ProjectReference0。CoreCLR／NativeAOTの両方をBuildし、実exe／DLLを実行した。CoreCLR Build 2.65秒・警告0error0、NativeAOTも実ILC／linkを通過し、出力logの警告・errorは0。

各起動の9SelfCheck、実window28Presentで、短い右drag・W移動・repeat抑止・key-up・実focus喪失・resizeを確認した。無効HWNDの無割当拒否、別threadのPump拒否、既存cross-process APIのself PID拒否、二重接続拒否も実行した。自動Win32 messageの試験であり、人間の物理device操作とは区別する。

終了Sessionは6,542byteを直接SequenceEqualで比較し、両runtime全byte一致・hash`c851523d…bc2188e`。保存対象は物理／ECSで、camera等を含まない。起動時の保存検査は12tickの継続比較であり、後述CLIの256＋64対320検査とは分けて記録する。

各runとも通常画像readback／CPU画像転送0。診断4回だけ33,177,600byteを回収した。Renderer109/109、Presenter24/24、import handle9/9、終了allocation0。前工程の[単独DLL例](instant-game-window-progress.md)と同じruntime同士で、各4枚・計8 PNGが全byte一致した。runtime間では[画素比較](../artifacts/instant-game-window-sdk-20261019/image-comparison.json)に近2pixel／Mouse15pixel／移動1pixel／遠1pixelの差を残す。最大はMouse画像26階調、他1階調。原因は未特定であり、完全一致とはしない。

## 見た目と条件

[NativeAOT近景](../artifacts/instant-game-window-sdk-20261019/consumer-v1/nativeaot-window/near.png)／[CoreCLR遠景](../artifacts/instant-game-window-sdk-20261019/consumer-v1/coreclr-window/far.png)／[移動後](../artifacts/instant-game-window-sdk-20261019/consumer-v1/coreclr-window/keyboard-moved.png)。近遠と移動画像を直接閲覧した。

同じSceneGameのBox／Sphere／Capsule／Plane、同一SDKの各runtime、同梱default Material、1920×1080 source image、tick400固定、Historyなし。light eye(5,7,4)／target(0,0,0)、Ambient .35、LightIntensity2／Exposure1、Shadowなし。近eye(5,3.5,7)／遠(10,8,16)、target(0,.8,0)。Mouse操作後とW移動後は入力に応じたcameraだけを変える。window resizeは表示extentを変え、元画像解像度を変えない。

3形状の表示と構図の変化を確認。輪郭のalias・球／Capsuleの細分とShadowなしの接触は校正例の制限として保持する。自然物の参考品質・安定60FPSは認証していない。

## 従来経路・途中の停止・残務

[CLI回帰](../artifacts/instant-game-window-sdk-20261019/cli-regression-v1/report.json)は、同じSourceなしSDKからscene-gameを別の空cacheへ生成し、CoreCLRで9SelfCheck・保存256＋64対320の全状態一致（`18b9aa31…9c18e33d`）・外部BoxTextured付き近遠＋移動12枚を確認した。14Capture、native109/109回収。従来8 template全部や従来SceneのNativeAOTを今回再認証したものではない。

最初のSDK出力では、私がBuild中に参照文書／検証fileを追加し、既存のSource一覧guardが`Reference source file list changed during export`で停止した。部分SDKと失敗reportは保持し、Sourceを固定した新しいv2へ再出力してpassedを確認した。Sourceの参照snapshotはexport時点のもので、最終consumer検証後の進捗／help文言の更新とは分ける。receiptではengineの参照Source、templateのbinary payload、配布に含めないtool／Sample入力のhashを区別する。

全49カテゴリは未完了。次は画面座標からの選択／dragと、入力保存／Logic接続へ進む。Web・実Gamepad／Touch・他Camera群・一般材質map・任意素材／階層Prefab Binding等も継続する。
