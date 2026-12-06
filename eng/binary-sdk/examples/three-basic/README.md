# Three.js の綴りで書く地面と箱

Windows の `game-skeleton` に `GameRules.cs`、`AuthorShaders/` と
`skeleton-render-profile.txt` をコピーし、同じ SDK の `dev-game.ps1` または
`build-game.ps1` を使います。描画と GLSL は `AuthorShaders/ThreeScene.cs` にあります。
`MaterialModule` は時刻 0 の `render` を CPU で読み取り、名前付き材質を Cook します。
開発セッションはこの共有ファイルの保存を C# と材質の更新として扱います。製品は Cook 済みの材質をロードします。

- `using THREE = Engine.Three;` を指定し、面は `THREE.Side.DoubleSide` のように書きます。
  `ShaderMaterial` の shader、面、透過、深度書き込みは Cook 時に選びます。
  同じ `Uniform` の `value` を複数の材質で共有できます。
- 1 フレームに主画面の `render(scene, camera)` を 1 回呼びます。
  追加する `Mesh` は時刻 0 に登録済みの材質を使います。
  `Clock` とアニメーションの時刻は骨組みの表示 tick に従います。
  `normalMatrix` を使うカメラとその親には位置と回転を指定します。
- 頂点の `gl_Position` は `projectionMatrix * modelViewMatrix * vec4(localPosition, 1.0)`
  の形で代入します。材質は自前照明です。生の `BufferGeometry` では位置と法線が必要です。
  GLSL の変位を施すとき、カリングを使うにはローカル空間での最大移動距離を `displacementBound` に指定します。
- P0 はシェーダーの数値 uniform、`position`・`normal`・`uv` 属性、主画面 Forward に対応します。
  テクスチャ、複数パス、ライト、`ShaderMaterial.extensions` は P0 の範囲外です。
  `transparent` の深度書き込みは、深度を書き込める Forward パスで使用します。
