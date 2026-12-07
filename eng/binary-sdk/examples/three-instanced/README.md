# 箱 400 個を描く InstancedMesh

Windows の `game-three` に `AuthorShaders/ThreeScene.cs` をコピーします。標準材質を共有する箱 400 個に個別の色を付け、平行光で影を作ります。高さ、色、開始角は固定シードから決め、毎フレーム個別に回転させます。

`setColorAt` の線形 RGB は材質色に掛かります。色を書いた後は `instanceColor.needsUpdate`、行列を書いた後は `instanceMatrix.needsUpdate` を `true` にします。描く行数を減らすには `count` を変更します。
