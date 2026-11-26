# Forward の実行時テクスチャ更新

Windows Vulkan Forward のレンダラー所有スレッドから操作する。Scene で単一 mip の RGBA8 ベースマップ、または GLSL の名前付き 2D sampler を作り、一度描画してから更新する。

```csharp
// 初回描画後、次の描画の前に呼ぶ。
var upload = renderer.UploadTextureRgba8("screen", rgba);
renderer.UploadTextureRgba8("screen", 12, 8, 2, 1, [255, 0, 0, 255, 0, 255, 0, 255]);
renderer.UploadTextureRgba8("shader-screen", rgba, sampler: "video");
```

矩形の座標は mip 0 のテクセル単位。入力は各行を密に詰めた RGBA8 で、行順は元の `Texture2DAsset` と同じ。色空間とサンプラーは宣言から引き継ぐ。不透明として宣言したベースマップの alpha は 255 が必要。圧縮、複数 mip、Cube、Deferred の更新は専用診断を返す。WebGPU の宣言や保存形式にはこの実行時操作を含まない。

レンダラーは先行する描画を待ち、サンプラーが参照している GPU 画像へ同期コピーする。一つの転送バッファを再利用し、最大の転送要求に応じて拡張する。バッファの実確保は既存のデバイス予算とリソース統計に入る。戻り値は転送バイト数、画像と staging の確保量、呼び出しの経過時間、対応 GPU の転送タイムスタンプを返す。検査で拒否した更新は画素を変えない。

更新はレンダラー内の画像に適用される。Scene の初期画素と宣言ハッシュは保存用に使う。材質やレンダラーの再構築後は再度アップロードする。Three.js の `needsUpdate` と同様の用途で、更新のタイミングと矩形をゲーム側が指定する。

SDK の対応表で `needsUpdate` または `UploadTextureRgba8` を検索できる。
