# 透明材質のcustom照明・発光

起動: pwsh -File eng/play-alpha-radiance.ps1。Windows は -Runtime CoreCLR または NativeAOT。

赤／cyan の重なる半透明 pane と加算 pane を opaque Scene の上に合成する。作者の Surface IR は暖色の GGX方向光と色付き ambient／emission を定義し、view direction に応じた specular を描く。右ドラッグで視点、WASD／Q・Eで移動。近景・遠景・反対側と透明／加算切替を利用できる。

[公開契約](../../../spec/straight-alpha-radiance-v1.md)、[検証記録](../../../plans/instant-game-alpha-radiance-progress.md)。Scene Light table と Shadow は今回の透明材質に接続しない。
