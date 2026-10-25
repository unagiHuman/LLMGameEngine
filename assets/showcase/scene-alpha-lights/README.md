# 透明材質のScene Light table

pwsh -File eng/play-alpha-lights.ps1 で試遊する。Windowsは -Runtime CoreCLR／NativeAOT。

共通のRenderLightingを透明材質へ明示的に渡す。Directional／Point／Spotがnormal Textureを持つ透明面を照らし、opaque boxの影も受ける。ブラウザーの「透明面の照明」で各Lightを消して比較できる。右ドラッグで視点、WASD／QEで移動。近景・遠景・反対側と透明／加算／影切替もある。

照明値はMaterialProgramBinding.WithLightingで所有する。Webでは検査済みSceneを明示的に再公開する。透明物体の影生成、cascade、Cube、屈折／OITは今回の範囲に含めない。

[契約](../../../spec/straight-alpha-lights-v1.md)、[検証記録](../../../plans/instant-game-alpha-lights-progress.md)。
