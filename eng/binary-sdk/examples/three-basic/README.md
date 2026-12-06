# Three.js の綴りで書く地面と箱

Windows の `game-skeleton` にこの作例の `GameRules.cs`、`AuthorShaders/`、
`skeleton-render-profile.txt` と、隣の `three-host/ThreeSceneRules.cs` をコピーします。
作例を変更するときは `AuthorShaders/ThreeScene.cs` を編集します。SDK の `dev-game.ps1` または
`build-game.ps1` は同じ場面の時刻 0 から材質とパスを Cook します。

- `using THREE = Engine.Three.THREE;` で型と `THREE.DoubleSide` などの定数を使います。
- `THREE.window.innerWidth` と `innerHeight` を使い、カメラの aspect を更新します。
- 頂点変位で元の範囲をはみ出す地面は `ground.frustumCulled = false` を指定しています。
  オプションの `displacementBound` は、ローカル空間でカリングを拡張したい場合に使います。
- 追加の `Mesh` は時刻 0 に Cook 済みの材質を共有できます。数値 uniform と Object3D の変形は値として更新します。
  複数カメラ・テクスチャ・パスは [three-targets](../three-targets/README.md) を参照してください。
