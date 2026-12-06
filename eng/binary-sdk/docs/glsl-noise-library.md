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
| `triplanarNoTile(sampler2D map, vec3 p, vec3 axisWeights)` | vec4。ZY／XZ／XY の投影を混ぜる。重みが残る軸だけを読み、1 画素あたり 3、6、または 9 サンプル。 |
| `aastep(float edge, float value)` | float、[0, 1]。半幅は `max(0.5 * fwidth(value), 0.000001)`。 |

色の混合係数には [0, 1] の `valueNoise2/3` をそのまま使えます。凹凸などで 0 を中心に振らせる場合は `2.0 * valueNoise2(p) - 1.0` のように [-1, 1] へ変換します。`gradientNoise2/3`、`snoise`、`fbm4/6` はすでに [-1, 1] です。色の混合係数に使う場合は `0.5 + 0.5 * snoise(p)` のように [0, 1] へ変換します。`find-api.ps1 -ThreeJs valueNoise2` でも値域を確認できます。

ハッシュは座標を整数セルにし、4093 と 4091 の剰余を別々に混合します。整数積を float で整数を正確に表せる範囲に収めてから正規化し、座標を三角関数に通さずに乱数化します。連続した模様にはハッシュを直接表示せず、value、gradient、simplex の補間済みの値を使います。Worley はセルごとに 1 点を置き、周囲 5×5 セルを調べます。

`textureNoTile` は repeat の sampler 1 枚を受けます。格子を三角形に分け、頂点ごとに回転とオフセットを決めて、3 サンプルの重みを連続的に変えます。3 読み取りとも元の UV の `dFdx`／`dFdy` を渡すため、格子の境界で mip の選択が飛びません。mip は数値テクスチャで宣言できます。mip なしと RGBA8 は LOD 0 です。

`triplanarNoTile` には有限な座標と軸の重みを渡します。例えば地形では `pow(abs(normalize(vNormal)), vec3(5.0))` を使います。各軸の重みを [0, 1] に収めて正規化し、合計が 0.000001 以下なら XZ 投影を選びます。軸の正規化重みが 1% 以下なら読みを省き、1〜2% は滑らかに減衰させ、残った軸を再正規化します。元の 3 軸ブレンドから減る重みは合計 4% 以下です。成分が [0, 1] のテクスチャでは、照明と色処理前の各成分差は数学上 0.04 以下です。テクスチャのコントラストや照明によって表示上の差は変わります。

`triplanarNoTile` は分岐前に座標勾配を求め、各投影へ渡します。傾きが揃う地形では読みが減りやすく、同じ GPU の実行グループで斜面と平面が混ざると効果が小さくなります。計測手順と比較用の切替は[渓流作例](../examples/skeleton-stream-techniques/README.md#triplanar-terrain)を参照してください。

`textureNoTile`、`triplanarNoTile`、`aastep`、`dFdx`、`dFdy`、`fwidth`、`textureGrad` は Windows の opaque／半透明材質フラグメント専用です。ほかのステージでは `SHADER_GLSL_DERIVATIVE_STAGE`。WebGPU では GLSL ノイズ集と明示微分をそれぞれ `TARGET_WEBGPU_GLSL_NOISE_UNSUPPORTED` と `TARGET_WEBGPU_GLSL_DERIVATIVE_UNSUPPORTED` で診断します。

資源を読まない関数は本体を一度だけ保存し、引数を用意した後の呼び出しは 1 node です。`textureNoTile` はサンプルを展開します。`ShaderProgram.GraphFunctions` で本体の node 数、`ShaderGlslCompiler.LastCost` で呼び出しを含む node 数を確認できます。

GPU 時間は RTX 4070 Laptop（ドライバー 610.78）の Vulkan で、1920×1080 を覆う材質を 1 枚描いた軽負荷試験の値です。各関数は 1 回呼び、GPU の forward-pass の中央値（61 フレーム）から関数なしの基準 0.485 ms を引いています。試験中のクロックは 330～2460 MHz。aastep の負の差は計測時のばらつきも含んでいます。textureNoTile にはミップ付きの 64×64 の数値テクスチャを使いました。

| 関数 | 本体の node | 1 回の呼び出し node | GPU 時間の差 (ms) |
| --- | ---: | ---: | ---: |
| `hash12` | 8 | 1 | 0.233 |
| `hash13` | 4 | 1 | 0.269 |
| `hash22` | 11 | 1 | 0.757 |
| `hash32` | 13 | 1 | 0.976 |
| `hash33` | 9 | 1 | 1.081 |
| `valueNoise2` | 36 | 1 | 1.882 |
| `valueNoise3` | 26 | 1 | 3.391 |
| `gradientNoise2` | 45 | 1 | 3.183 |
| `gradientNoise3` | 31 | 1 | 7.042 |
| `snoise2` | 54 | 1 | 2.676 |
| `snoise3` | 129 | 1 | 5.047 |
| `fbm4_2` | 32 | 1 | 10.289 |
| `fbm4_3` | 32 | 1 | 15.315 |
| `fbm6_2` | 44 | 1 | 10.741 |
| `fbm6_3` | 44 | 1 | 17.439 |
| `worley` | 533 | 1 | 15.156 |
| `domainWarp2` | 14 | 1 | 16.585 |
| `domainWarp3` | 21 | 1 | 26.742 |
| `aastep` | 28 | 1 | -0.080 |
| `textureNoTile`（mip 付き） | 展開 | 100 | 3.973 |

Worley、3D simplex、3D の fBm や domain warp を多用するときは、画面を覆う面積や呼び出し回数を絞り、実際のシーンで測ってください。

`textureNoTile` の最初の呼び出しは共有依存本体 122 を含めて 222 node。2D の `fbm6` を 10 回呼ぶ作例は、呼び出し 10 node、依存と入出力を含めて 290 / 4,096 node。Slang へ渡すときも SDK の関数本体を共有します。

128×128 の代表サンプルでは、座標 −10,000／0／+10,000 の周囲で 6 セルと 25 セルを表示して確認します。この標本での目安は、hash と value の平均 0.25～0.75・分散 0.001～0.25、符号付きの gradient／simplex／fbm／warp 後 simplex の平均 −0.35～0.35・分散 0.001～0.60、Worley F1 の平均 0.10～1.10、F2 は 0.35～1.35、分散は双方 0.001～0.60 です。

B2 のコードは SDK 向けの独自実装です。[ゲーム側の最小作例](../examples/glsl-noise-library/README.md)／[Three.js 対応表](threejs-map.md)。
