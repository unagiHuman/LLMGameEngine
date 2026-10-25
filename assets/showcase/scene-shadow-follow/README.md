# カメラ追従cascade／縞状自己影の補正

pwsh -File eng/play-shadow-bias.ps1 で修正済み製品を試遊する。Windowsは -Runtime CoreCLR／NativeAOT。Webは http://127.0.0.1:8805/ 。

1024／512／256の3段cascadeを表示Cameraへrefitする。opaque boxの影と、影を受ける3枚の透明面を確認できる。右ドラッグで視点、WASD／QEで移動。近景・遠景・反対側、透明／加算／影・照明・透明面の位置切替もある。

ゲームがCamera変更ごとに既存Refitを呼び、Nativeの明示値更新またはWebのフレーム値更新へ渡す。影のGPU資源とShaderは再利用する。幾何法線を明示した比較補間PCFで床の縞を補正する。透明物体の影生成、Cube、屈折／OIT、遠景の輪郭等は継続する。

[追従の契約](../../../spec/shadow-follow-v1.md)、[深度補正の契約](../../../spec/receiver-plane-shadow-v1.md)、[修正後の検証記録](../../../plans/instant-game-shadow-bias-progress.md)。従来製品はeng/play-shadow-follow.ps1から比較できる。

既定のSceneDemoはCook用の固定宣言を使う。実行Hostはnew SceneDemo { FollowShadows = true }で追従を有効にする。
