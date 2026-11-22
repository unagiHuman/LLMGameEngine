# GLSL ノイズと反復を崩すサンプリング

`#include "llmge/noise-v1.glsl"` を GLSL の最上位に記述します。SDK の [GLSL ソース](../glsl/llmge/noise-v1.glsl) と DLL に同じ v1 を収録しています。同じ include を繰り返しても一度だけ読み込み、呼んだ関数とその依存関数だけを Graph に追加します。ほかのファイルを指定すると `SHADER_GLSL_INCLUDE`。関数名が作者の関数と重なると `SHADER_GLSL_INCLUDE_SYMBOL` に両方の位置を出します。

| 関数と引数 | 戻り値と値域 |
| --- | --- |
| `hash12(vec2 p)`、`hash13(vec3 p)` | float、[0, 1)。整数セルごとに一定。 |
| `hash22(vec2 p)`、`hash32(vec2 p)`、`hash33(vec3 p)` | vec2、vec3、vec3。各成分 [0, 1)。 |
| `valueNoise2(vec2 p)`、`valueNoise3(vec3 p)` | float、[0, 1]。セル隅の値を 5 次曲線で補間。 |
| `gradientNoise2(vec2 p)`、`gradientNoise3(vec3 p)` | float、[-1, 1]。セル隅の勾配を 5 次曲線で補間。 |
| `snoise(vec2 p)`、`snoise(vec3 p)` | float、[-1, 1]。三角格子／四面体格子上の勾配。個別名は `snoise2`／`snoise3`。 |
| `fbm4(vec2 p)`／`fbm4(vec3 p)`、`fbm6(vec2 p)`／`fbm6(vec3 p)` | float、[-1, 1]。周波数を倍にしながら 4／6 オクターブを加重平均。個別名は `fbm4_2`、`fbm4_3`、`fbm6_2`、`fbm6_3`。 |
| `worley(vec2 p)` | vec2、最近点までの F1 と 2 番目の F2。ユークリッド距離。0 ≤ F1 ≤ √2、F1 ≤ F2 ≤ √3.25。 |
| `domainWarp2(vec2 p, float strength)`、`domainWarp3(vec3 p, float strength)` | 同次元の座標。各成分の変位は [-abs(strength), abs(strength)]。 |
| `textureNoTile(sampler2D map, vec2 uv)` | vec4。3 つのサンプルを重み付きで混ぜる。結果は各成分のサンプルの最小値から最大値まで。 |
| `aastep(float edge, float value)` | float、[0, 1]。半幅は `max(0.5 * fwidth(value), 0.000001)`。 |

ハッシュは座標を整数セルにし、4093 と 4091 の剰余を別々に混合します。整数積を float で整数を正確に表せる範囲に収めてから正規化し、座標を三角関数に通さずに乱数化します。連続した模様にはハッシュを直接表示せず、value、gradient、simplex の補間済みの値を使います。Worley はセルごとに 1 点を置き、周囲 5×5 セルを調べます。

`textureNoTile` は repeat の sampler 1 枚を受けます。格子を三角形に分け、頂点ごとに回転とオフセットを決めて、3 サンプルの重みを連続的に変えます。3 読み取りとも元の UV の `dFdx`／`dFdy` を渡すため、格子の境界で mip の選択が飛びません。mip は数値テクスチャで宣言できます。mip なしと RGBA8 は LOD 0 です。

`textureNoTile`、`aastep`、`dFdx`、`dFdy`、`fwidth`、`textureGrad` は Windows の opaque／半透明材質フラグメント専用です。ほかのステージでは `SHADER_GLSL_DERIVATIVE_STAGE`。WebGPU では GLSL ノイズ集と明示微分をそれぞれ `TARGET_WEBGPU_GLSL_NOISE_UNSUPPORTED` と `TARGET_WEBGPU_GLSL_DERIVATIVE_UNSUPPORTED` で診断します。

資源を読まない関数は本体を一度だけ保存し、引数を用意した後の呼び出しは 1 node です。`textureNoTile` はサンプルを展開します。`ShaderProgram.GraphFunctions` で本体の node 数、`ShaderGlslCompiler.LastCost` で呼び出しを含む node 数を確認できます。

| 関数 | 本体の node | 1 回の呼び出し node |
| --- | ---: | ---: |
| `hash12` | 8 | 1 |
| `hash13` | 4 | 1 |
| `hash22` | 11 | 1 |
| `hash32` | 13 | 1 |
| `hash33` | 9 | 1 |
| `valueNoise2` | 36 | 1 |
| `valueNoise3` | 26 | 1 |
| `gradientNoise2` | 45 | 1 |
| `gradientNoise3` | 31 | 1 |
| `snoise2` | 54 | 1 |
| `snoise3` | 129 | 1 |
| `fbm4_2` | 32 | 1 |
| `fbm4_3` | 32 | 1 |
| `fbm6_2` | 44 | 1 |
| `fbm6_3` | 44 | 1 |
| `worley` | 533 | 1 |
| `domainWarp2` | 14 | 1 |
| `domainWarp3` | 21 | 1 |
| `aastep` | 28 | 1 |
| `textureNoTile`（mip 付き） | 展開 | 100 |

`textureNoTile` の最初の呼び出しは共有依存本体 122 を含めて 222 node。2D の `fbm6` を 10 回呼ぶ作例は、呼び出し 10 node、依存と入出力を含めて 290 / 4,096 node。Slang へ渡すときも SDK の関数本体を共有します。

128×128 の代表サンプルでは、座標 −10,000／0／+10,000 の周囲で 6 セルと 25 セルを表示して確認します。この標本での目安は、hash と value の平均 0.25～0.75・分散 0.001～0.25、符号付きの gradient／simplex／fbm／warp 後 simplex の平均 −0.35～0.35・分散 0.001～0.60、Worley F1 の平均 0.10～1.10、F2 は 0.35～1.35、分散は双方 0.001～0.60 です。

B2 のコードは SDK 向けの独自実装です。[ゲーム側の最小作例](../examples/glsl-noise-library/README.md)／[Three.js 対応表](threejs-map.md)。
