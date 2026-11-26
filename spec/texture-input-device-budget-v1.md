# DeviceBudget で大きい画像と文字を使う

`ImageAssetCooker.CookFile(path, decoder: null, deviceBudget: policy)` は WIC で PNG・JPEG の寸法を読み、RGBA8 の入力量を確かめてからデコードする。`ImageAsset.ToTexture` は同じ予算で mip を含む容量を検査する。旧呼び出しは最大 1,024、明示時は最大 4,096 ピクセル毎辺とする。GPU では DeviceBudget の Scene とパイプラインが必要になり、デバイス寸法と確保予算も適用される。

`WindowsTextRasterizer.Cook` は `TextCookOptions.DeviceBudget` から同じ範囲のラスタ寸法と RGBA8 の入力量を検査する。1,024 以下の文字は既存の `TEXTA001` を書く。いずれかの辺が 1,024 を超える場合は `TEXTA002` とし、`TextAsset.FromBytes(bytes, policy)` または `TextAsset.Load(path, policy)` で読む。

SDK の既定のスケルトンでも、Scene とパイプラインの両方で DeviceBudget を宣言して使う。 [DeviceBudget の例](../eng/binary-sdk/examples/device-budget/README.md)

## ブロック圧縮画像

`CompressedTextureImporter.ImportFile` は単一の 2D KTX2 または DDS から BC1、BC3、BC4、BC5、BC7 の供給済み mip を読む。KTX2 は非 supercompression と右・下向きの座標を使用する。DDS は対応する DX10 形式、DXT1・DXT5、符号なし BC4・BC5 の FourCC を受け付ける。色空間は KTX2 と DX10 DDS の宣言を使い、旧 DDS では `legacyDdsColorSpace` で指定する。BC4・BC5 は線形。RGBA を持つ形式を不透明の基本色に使う場合は、データに合わせて `opaque: true` を指定する。

Windows Forward は標準材質のマップおよび材質の sampler2D に BC のまま渡す。ミップは先頭から連続する供給済みの範囲内で選ばれ、補間と異方性は既存の sampler の指定に従う。Scene JSON は形式と mip の実バイトを保存する。CPU の RGBA 読み出しとサンプリング、Deferred、WebGPU、UI、標準の単体 texture Reload には対応しない。PNG/JPEG からの圧縮は外部で済ませておく。

`KTX2_BASIS_TRANSCODER_REQUIRED` には Basis Universal transcoder、`KTX2_ZSTD_UNSUPPORTED` には Zstandard decoder が必要になる。glTF の optional `KHR_texture_basisu` は代替 PNG/JPEG を使用し、`GltfSceneAsset.Diagnostics` に `GLTF_TEXTURE_BASISU_FALLBACK` を出す。代替が無い場合と必須拡張では `GLTF_TEXTURE_BASISU_TRANSCODER_REQUIRED` を返す。
