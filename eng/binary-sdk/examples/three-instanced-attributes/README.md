# 草の板 2,000 枚と岩

Windows の `game-three` に `AuthorShaders/ThreeScene.cs` をコピーします。草の板は 1 つの `InstancedBufferGeometry` を共有し、`aBlade` の位置と高さで並べます。風は時間 uniform で動かします。視点 `2` では同じ属性から 650 枚を描きます。属性の配列を書き換えたら `needsUpdate = true` を設定します。

岩は 2 つの面集合を `BufferGeometryUtils` で結合します。R の高さを数値ターゲットへ描き、地面の GLSL が mip 2 を反復サンプリングします。葉は曲線・グラデーション・クリップを使って CPU の canvas に描き、`CanvasTexture` で読みます。
