# 描画の切り替えと残像

この作例は旧方式の比較用です。現在の `game-three` でそのまま動かすと、100 tick で初めて呼ぶ描画が `THREE_PASS_NOT_COOKED` になります。新規ゲームでは[条件付き描画の例](../../docs/threejs-differences.md#conditional-render)に従い、時刻 0 の初期視点で、交互に使う描画先も含めて必要な描画をすべて呼んでください。

`new-game.ps1 -Template game-three -Name Replan` で作成し、このフォルダの `AuthorShaders/ThreeScene.cs` をゲームにコピーします。ゲームの `build-game.ps1` または `dev-game.ps1` から実行できます。

左は水面、右は残像の表示です。100 tick で追加ビューへの描画と中間の `FullScreenQuad` を開始します。残像は二つのターゲットを交互に書き、`brush.uniforms["tPrev"].value = read.texture` で前回の画像を読みます。320 tick で反射ターゲットの寸法を倍にし、中間 quad を外します。窓のリサイズに合わせて主画面と中間ターゲットも更新します。

シェーダー、quad とターゲットはすべて `Create()` で用意します。Inspect の `threeReplans`、`threePlanCacheHits`、`threeLastReplanMilliseconds` で手順の切り替えを確認できます。対応する描画順と形式は [Three.js との差分](../../docs/threejs-differences.md)を参照してください。
