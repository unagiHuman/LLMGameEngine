# 透明材質のTexture・Uniform・影受信

pwsh -File eng/play-alpha-bindings.ps1 で試遊する。Windowsは -Runtime CoreCLR／NativeAOT。

浮かぶopaque boxが重なる半透明paneへ影を落とす。作者指定の方向光・normal Texture・gain Uniformを持つ透明材質を、共通C#のsortでDeferred lighting後に合成する。近景・遠景・反対側・透明／加算／影切替を試せる。右dragで視点、WASD／QEで移動する。

[契約](../../../spec/straight-alpha-bindings-v1.md)、[検証記録](../../../plans/instant-game-alpha-bindings-progress.md)。
