# 透明材質のcascade影受信

pwsh -File eng/play-alpha-cascades.ps1 で試遊する。Windowsは -Runtime CoreCLR／NativeAOT。

1024／512／256の3段cascadeを透明面へ接続する。opaque boxの影を受ける3枚の透明面と、2つの境界中央への移動を確認できる。右ドラッグで視点、WASD／QEで移動。近景・遠景・反対側、透明／加算／影・照明切替もある。

選択Cameraは明示的に固定し、表示Cameraを自由に移動する。選択Cameraを変えるときは既存Refitと明示更新／候補交換を使う。透明物体の影生成、Camera自動追従、Cube、屈折／OITは継続する。

[契約](../../../spec/straight-alpha-cascades-v1.md)、[検証記録](../../../plans/instant-game-alpha-cascades-progress.md)。
