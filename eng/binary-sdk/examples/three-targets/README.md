# Three.js の render target、石、後処理

render target と後処理の API を示す作例です。水の色や石の形は見た目の手本ではありません。写実的な水面には[流れの場・前フレームの泡・深度合成](../../docs/threejs-differences.md#river-water)と[Skeleton stream techniques](../skeleton-stream-techniques/README.md)を参照してください。

Windows の `game-skeleton` にこの作例の `GameRules.cs`、`AuthorShaders/`、
`skeleton-render-profile.txt` と、隣の `three-host/ThreeSceneRules.cs` をコピーします。
ゲームの描画コードは `AuthorShaders/ThreeScene.cs` にあります。

別カメラの色と深度を水面が読みます。石 5,000 個は `InstancedMesh` にまとめ、色と GLSL の
`aGrain` 属性を行ごとに持ちます。地面の `DataTexture` は `needsUpdate` で更新します。
主カメラの HalfFloat 色を全画面 pass で補正し、最後の pass で tone と周辺減光をかけます。

- 既存の Windows Vulkan Forward に対応します。描画順と各パスの対象、材質、入力テクスチャは時刻 0 に決めます。
- 固定サイズの数値 pass は scene より先に実行し、データや先行する数値 target を読めます。
  追加カメラは同一 Scene を描き、自分の出力を読む材質を除外します。scene target は Float／HalfFloat、クランプ、深度付きです。
  明示的に読む GLSL のカメラ uniform は主カメラの値を共有します。ラスタの投影は描画中のカメラを使います。
- 主カメラの target と以降の中間色 target は窓サイズに合わせます。主色は Float／HalfFloat、中間色は Float です。
  全画面の頂点は組み込み、最後の色は表示用 sRGB です。
- `clear()` は次の描画を初期化します。`autoClear = false` で同じカメラの背景なしの場面を重ねられます。
  [反復、複数出力、色と深度を保持した再開、MSAA の最小例](ORDER.md) を参照してください。
  DataTexture の左右と上下は同じ wrap、min／mag は同じフィルターを使います。
