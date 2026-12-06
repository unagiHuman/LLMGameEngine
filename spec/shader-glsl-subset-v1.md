# GLSL subset v1

GLSL文字列を `ShaderGlslCompiler` の自前parserで構文木にし、同じ `ShaderGraphBuilder` が所有する型付きnodeへ変換する。SlangのGLSL frontendと外部SPIR-Vは入力しない。作者は `AuthorShaders/MaterialModule.cs.txt` または `PostModule.cs.txt` の `BuildShader()` 内にC# raw stringを書く。失敗した候補Graphは破棄し、受理済みを保持する。

## 入口と入力

- 材質は `void main()` から `gl_FragColor`、または一つの `out vec4` へ書く。後処理は `void mainImage(out vec4 color, in vec2 fragCoord)`。引数名は任意。
- `Bind<T>` と `BindResource` は既存Graphの値・`ShaderSampled2D` を明示して受ける。`uniform`、`varying`、`in` の名前・型を照合し、新しい資源は暗黙に作らない。`precision`、`#version`、`layout(location=...)` は構文として受ける。
- `GlslInputs.Material(graph,time,colorMap)` は `vUv`／`uv`、`vNormal`、`time`／`iTime` と、指定時の `colorMap` を束縛する。`GlslInputs.Post(graph,time,resolution,sceneColor)` は `fragCoord`、`vUv`／`uv`、`resolution`、`iResolution`、`time`／`iTime` と、指定時の `iChannel0` を束縛する。時計、画面寸法と資源は呼出側が所有する。
- 標準作者moduleの `GlslInputs.Post(graph)` は、必要になった入力だけを遅延宣言する。共通ホストは `iChannel0` をSceneColor、`iTime` をsimulation tick÷64秒、`iResolution` を実出力の寸法として渡す。未使用のuniformと資源はGraphへ追加しない。
- 出力UVの行順を上から下とし、`fragCoord=(uv.x*width,(1-uv.y)*height)` として左下原点の画素中心にする。`iResolution=(width,height,1)`。1080p実GPUの座標画像と作者moduleを使う製品経路を確認した。
- Shaderの色・法線の意味タグからGLSLの無印数値へ渡す場合、固定の型付きidentity Native nodeを使用する。渡されたGLSL文字列をNativeの式にはしない。署名・Stage・能力とNative node予算、Graph所有・有限性の検査は残る。

## 対応範囲

`float`、`vec2`／`vec3`／`vec4`、`bool`、`sampler2D`、`mat2`／`mat3` の構築、行列×ベクトル／ベクトル×行列。数値構築・swizzle、局所宣言、代入・複合代入、`if`／`else`、`for`／`while`／`do`、`break`／`continue`、非再帰関数と `return`。`#define NAME 値` はobject-likeな置換。

局所・大域の `const` は、リテラル、先行する可視の定数、数値演算と対応する組込みを初期化に使える。大域変数の宣言には定数式の初期値または既定のゼロを使う。大域変数と局所変数は、複合代入や前置・後置の `++`／`--` で更新できる。通常関数の `out` と `inout` には宣言型と同じ可変変数または swizzle を渡す。関数内の値を呼び出し元へ引数の宣言順で書き戻す。書き戻される範囲が重なる引数は避ける。費用診断の `parameter-writeback` と `LastCost.Functions` にインライン化の理由、呼び出し数、生成ノード数が出る。

### 整数・ビット演算・プリプロセッサ

固定32 bit の `int`、`uint`、`ivec2`〜`ivec4`、`uvec2`〜`uvec4` は四則、剰余、比較、`&`、`|`、`^`、`~`、`<<`、`>>` を使える。符号付きと符号なしの混合は `int()`／`uint()`、浮動小数点への変換は `float()` や対応するベクトル構築で指定する。リテラルには16進表記と `u` 接尾辞を使える。`floatBitsToInt`、`floatBitsToUint`、`intBitsToFloat`、`uintBitsToFloat` は成分のビット列を再解釈する。従来の定数ループと `textureSize`／`texelFetch` 向けの `ivec2` 経路は引き続き使える。

追加の組込みは `ceil`、`round`、`roundEven`、`trunc`、`exp2`、`log2`、`radians`、`degrees`、`asin`、`acos`、双曲線関数とその逆関数、`isnan`、`isinf`。`bvec2`〜`bvec4` は `lessThan`、`lessThanEqual`、`greaterThan`、`greaterThanEqual`、`equal`、`notEqual`、`any`、`all`、`not` で扱う。拡張数値ノードを含むプログラムは shader IR schema 53 を使う。整数のホスト入力は既存の float 系の束縛から GLSL 内で明示変換する。WebGPU は `TARGET_WEBGPU_GLSL_TYPED_NUMERIC_UNSUPPORTED`、CPU 参照は `SHADER_REFERENCE_GLSL_TYPED_NUMERIC` を返す。

プリプロセッサは値置換と関数形式の `#define`、`#if`、`#ifdef`、`#ifndef`、`#elif`、`#else`、`#endif`、`#undef` に対応する。`#if` では整数式と `defined(NAME)` を使う。条件の入れ子とマクロ展開の深さは128、展開後のトークン数は65536まで。文字列化、トークン結合、再帰展開には行・列付きの診断を返す。

組込みは `abs`, `floor`, `fract`, `min`, `max`, `clamp`, `mix`, `step`, `smoothstep`, `dot`, `exp`, `pow`, `mod`, `sign`, `length`, `distance`, `normalize`, `cross`, `reflect`, `refract`, `sin`, `cos`, `tan`, `sqrt`, `inversesqrt`, `log`, `atan`, `texture`, `texture2D`, `textureLod`。`refract` は全反射でゼロを返す。`atan(y,x)` は Atan2、`atan(x)` は Atan2(x,1)、`tan` は sin/cos。`texture`／`texture2D` は材質フラグメントの mip 付き数値資源で暗黙 LOD を使う。その他の経路では LOD 0。`textureLod` で段を明示できる。

従来の `for (int i=C0; i<C1; i++)` は256回・2段まで既存の展開経路を使う。Compute で既存の条件に合えば FoldRange を使う。ランタイムループの外にある `if` は、既定では腕の演算見積もりやサンプルで実分岐を選び、それ以外は両腕を評価して値を選ぶ。

Windows Vulkan の材質フラグメント、後処理、作者のパスでは、コンパイル前に `glsl.PreferRuntimeBranches = true` を指定すると、小さな `if`／`else` も GPU の分岐を優先する。微分の入力を分岐前に用意できない場合や、`discard` の被覆率を切り抜き影で使う場合は、両腕を評価し `SHADER_GLSL_CONTROL_EAGER` の警告に理由と書き直し方を出す。ビルドの `SHADER_GLSL_CONTROL` と開発セッションの `glslControl` で、両腕を評価する作者ソース位置の件数を確認できる。画面微分は分岐前に計算し、分岐内のテクスチャには事前計算した勾配で `textureGrad`、または明示レベルで `textureLod` を使える。

変数を境界に使う `for`、`<=`・`+=`・`--` を使う `for`、`while`／`do` は、Windows Vulkan の型付きループに下ろす。ループ内の `if` は実分岐で、`break`、`continue`、`return` は選択した経路だけを実行する。`continue` 後は `for` の更新または `do` の条件へ進む。既定はループごとに256回、`RuntimeLoopIterationLimit` で1〜2048回を指定できる。ランタイムループは16段まで、1シェーダー呼び出しのループ本体は合計8192回まで。限界で次の本体を実行しなかった場合、読み取り専用の `engineLoopLimitReached` が真になる。`SHADER_GLSL_LOOP_RUNTIME` と `LastCost.Loops` に設定上限を出す。

ランタイム制御を含む IR だけ schema 54 を使う。既存 IR と Graph 予算は変えない。WebGPU は `TARGET_WEBGPU_GLSL_RUNTIME_LOOP_UNVERIFIED` を返す。入力は65536文字、展開tokenは65536、構文の入れ子は128まで。

`discard` は `CompileMaterial` または `CompileLitMaterial` の不透明 fragment の `main` に置く。半透明・頂点・Compute や別関数内では stage または scope の診断を返す。

再帰、ランタイムループ内の `discard`、`iFrame`、`iMouse`、`iChannel1` 以降は拒否する。

局所・`const`・uniform の固定長配列、構造体の定義・構築・フィールド・値引数・戻り値・配列を使える。配列は `float weights[2]` のように長さを10進リテラルで明示し、構築は `float[2](1.0, 2.0)`。長さは1〜16、構造体は16個、1構造体は16フィールド、1集約値は128グラフ値まで。入れ子の配列次元は未対応。`int`／`uint` 添字の定数範囲外は `SHADER_GLSL_INDEX_BOUND`、動的範囲外は端へ丸める（読み書きとも。GLSL の未定義動作とは異なる）。代入先の添字で副作用は起こせない。

`mat2`／`mat3`／`mat4` は列順。正方行列の積、`m[i]`／`m[i][j]`、`inverse`、`transpose`、`determinant`、`outerProduct`、`matrixCompMult` を使える。`inverse` の入力は非特異であること。C# の `BindArray` はスカラー・ベクトル・bool、`BindMatrix` は列の float ベクトルを受ける。同じビルダーの uniform 等を別々の既存パラメーターに載せるため、公開の保存形式と GPU の uniform ABI に集約の記憶形式は増やさない。構造体 uniform は未対応。動的添字の整数とランタイムループは既存の WebGPU 診断の対象。

### SDK の GLSL include

ファイルの最上位に `#include "llmge/noise-v1.glsl"` を書くと、固定バージョンの SDK 関数を使える。同じ include は 1 回にまとめる。未使用関数は Graph に追加しない。作者の macro は SDK 関数には適用しない。作者の関数と同名なら `SHADER_GLSL_INCLUDE_SYMBOL` に両方の名前・行を示す。パスは大文字・小文字を区別し、任意ファイルや別名は `SHADER_GLSL_INCLUDE` と利用可能なパスを返す。`-v1` の内容を固定し、将来の変更は別バージョンで提供する。

ハッシュ、value／gradient／simplex noise、fbm、Worley、domain warp は各ステージで使える。`aastep` と `textureNoTile` は材質フラグメント専用。後者は repeat の 1 枚を 3 通りに回転・移動して混ぜ、元の UV 勾配で共通の LOD を選ぶ。Windows Vulkan で実行でき、WebGPU では `TARGET_WEBGPU_GLSL_NOISE_UNSUPPORTED`。[SDK の関数表と作例](../eng/binary-sdk/docs/glsl-noise-library.md)。

### 材質の画面微分と明示勾配

材質フラグメントでは `dFdx(x)`、`dFdy(x)`、`fwidth(x)` を使える。varying を代入した局所変数、式、swizzle を含む `float`／`vec2`／`vec3`／`vec4` を成分ごとに画面ピクセル単位で微分する。`fwidth(x)` は `abs(dFdx(x)) + abs(dFdy(x))`。`textureGrad(sampler, uv, dPdx, dPdy)` は座標・勾配にそれぞれ `vec2` を受ける。mip 付き数値テクスチャではレベル 0 の寸法で勾配をスケールし、長い方のベクトルの長さの log₂ を mip の範囲に収める。mip なしの資源と RGBA8 `Texture2DAsset` は LOD 0。

頂点、`CompilePass`、`CompilePost` でこれらを呼ぶと `SHADER_GLSL_DERIVATIVE_STAGE`。CPU 参照は近傍画素の微分や数値資源の解決済み寸法が必要なとき、診断で GPU キャプチャを案内する。明示微分と勾配サンプルの shader IR は schema 51。暗黙 LOD は従来の schema 50。旧 reader は `SHADER_SCHEMA_UNSUPPORTED`、WebGPU は `TARGET_WEBGPU_GLSL_DERIVATIVE_UNSUPPORTED` を返す。

## 出力・有限性

### 数値検査の選択

`ShaderNumericChecks.PerNode` は既定。GLSL の単一 Compute、頂点、Forward 材質では `new ShaderGraphBuilder(ShaderCapacity.DeviceBudget, ShaderNumericChecks.FinalOutput)` で最終値の検査を選べる。途中で生じ最終値に届かない非有限値の調査には PerNode を使う。非有限の最終出力は既存の sentinel を通じて frame を拒否する。uniform Binding、資源アクセスの検査、候補失敗時の旧版保持は維持する。paired Compute と一般 C# graph の出力は `SHADER_NUMERIC_CHECKS_SCOPE` で拒否する。今回の Forward 材質は既存の schema 38 の envelope で検査方針を保存する。物理材質などの外側の envelope も維持する。

不透明・切り抜きは `CompileLitMaterial`、`CompileLitPhysicalMaterial`、または `CompileMaterial` と `GlslOutputs.Material` で作る。基本色、opacity または coverage、金属度、粗さ、法線、発光、宣言された物理材質の追加出力と fragment depth を既存の Forward 出力検査へ通す。切り抜きの比較・判定に渡る浮動小数点値も検査する。偽を返した NaN や `discard` で不正値を隠さないため、coverage が不正なら既存の範囲検査で拒否する。skeleton の `ISkeletonMaterialPrograms` から選んだ設定は開発セッション、CoreCLR ビルド、NativeAOT 配布で共通。

FinalOutput の数値 node は生成時に `precise` とする。これは既存検査の削除で演算が結合され、有限な値にも差が出た実測を踏まえた選択であり、PerNode の生成は変えない。完全な画像一致は保証しない。

`GlslOutputs.Material` はBaseColor RGBを0、alphaをGLSL結果のalpha、EmissionをGLSL RGBとし、既存のopaque Surface契約でalpha 1以外を拒否する。定数として判明する非1もコンパイル時に拒否する。`GlslOutputs.Color` は明示的な線形Color境界を作る。色空間や座標系を暗黙に変換しない。

### Forward 半透明材質からの場面読み取り

`CompileTranslucentMaterial` の結果を `GlslOutputs.TranslucentMaterial` に渡し、材質の blend は `ForwardMaterialBlend.Premultiplied` を指定する。`GlslInputs.Material` の次の入力は参照した時に宣言される。

| GLSL | C# の `RenderShaderBuilder` | 値 |
| --- | --- | --- |
| `uniform sampler2D opaqueColor` | `MaterialOpaqueColor()` | 不透明 pass 終了時の render 解像度の線形 HDR。linear／clamp。 |
| `uniform sampler2D opaqueViewDepth` | `MaterialOpaqueViewDepth()` | `.r` がカメラ前方軸の距離。ワールド単位、背景は `1e6`。nearest／clamp。 |
| `vScreenUv` | `MaterialScreenUv()` | 自分の画素中心の UV。二つの資源と同じ座標系。 |
| `vViewDepth` | `MaterialFragmentViewDepth()` | 自分のカメラ前方軸の距離。opaqueViewDepth と同じワールド単位。 |

C# では `Graph.Sample(resource, uv, Graph.Constant(0f))`、GLSL では `texture2D`、`texture`、`textureLod(..., 0.0)` を使う。C# の surface は `BuildPremultipliedSurface` で作る。既存の同一画素の device depth 入力も使える。

各コピーには不透明描画だけが入る。ずらした UV が手前の物を拾った場合は、材質側で厚さを検査して UV を選べる。全画面の GLSL で場面色を読む入口は `CompilePost` の `iChannel0`。

開発中は `PipelineDevelopmentSession.TryApplyPrograms` で材質ライブラリ全体を渡す。候補の GPU 検証が通ると、頂点・fragment と場面コピーの要求が同時に採用され、次のフレームから必要なコピーが作られる。拒否時は旧版と revision を保持する。場面コピーを読む材質には、この全体交換を使う。作例は [GLSL 半透明水面](../examples/GlslTranslucentWater/README.md)。

Sin／Cos／Sqrt／Log／Atan2は型付きGraphと `ShaderExpressionCompiler` にある。Sqrtの負値とLogの0以下は定義域外として候補を拒否し、値を切り詰めて受理しない。Compute、Color、opaque Surfaceの選択されない演算も検査する。未使用GraphのIR・packageを変更せず、新演算を使う内側IRだけschema 36になる。旧readerは新schemaを拒否する。Vulkan数値は別途GPUで記録し、WebGPUはWGSL Cookを確認したがブラウザ実行は未確認。

構文・記号・型・未対応・ループ境界はそれぞれ `SHADER_GLSL_SYNTAX`、`SHADER_GLSL_SYMBOL`、`SHADER_GLSL_TYPE`、`SHADER_GLSL_UNSUPPORTED`、`SHADER_GLSL_LOOP_BOUND`。近い記号候補、未対応の代案とGLSL内のmodule・行・列を返す。`SHADER_GLSL_LOOP_FOLD`／`SHADER_GLSL_LOOP_UNROLLED`／`SHADER_GLSL_SAMPLE_LOD0` は選択の情報。Graph予算等の既存診断もGLSL位置を伴う。

### GLSL post の場面深度

一般の Color post と標準 skeleton の `GlslInputs.Post` では、`uniform sampler2D opaqueViewDepth` の `.r` で任意 UV の不透明面までのカメラ前方軸の距離を読む。材質と同じ nearest／clamp、`texture`・`texture2D`・`textureLod(..., 0)` に対応する。非定数または 0 以外の LOD は `MATERIAL_SCENE_READ_LOD`、`texelFetch`／`textureSize` は `SHADER_GLSL_TEXEL_SAMPLER` で拒否する。

背景では sampler が `1000000.0` を返し、現在画素の `vViewDepth` (float) と `vWorldPosition` (vec3) は 0、`vSurfaceValid` (bool) は false になる。`cameraPosition` (vec3) は全画素でカメラの目の位置を返す。

入力は参照時に bind する。Color pass は `ColorSampleBinding.Depth()` と `RenderViewShader`／`RenderViewInputs` で既存の深度を読み、新たな copy を作らない。半透明面は深度を書かないため、その奥の不透明深度が読める。新入力を使う Color IR は schema 48。raster 前の `CompilePass` はこれらの入力を `SHADER_GLSL_PASS_SCENE_INPUT` で拒否する。

### CPU の RGBA32F データテクスチャと texel 読み取り

Windows Vulkan の composition で `ColorPipelineBuilder.DataTexture(id, width, height, float[], filter, address)` を宣言する。配列は行順の RGBA、長さは `width*height*4`。最初の非有限成分、または最初の不足・余剰成分を x、y、RGBA 成分で診断する。宣言時のコピーを composition の保存とハッシュに使う。filter と address は既存 field と同じ nearest／linear、clamp／repeat。

```csharp
var field = composer.Resources.DataTexture("waveData", width, height, texels,
    TextureFilter.Nearest, TextureAddress.Clamp);
var shader = new RenderShaderBuilder(RenderShaderKind.Material);
var graph = shader.Graph;
var glsl = GlslInputs.Material(graph, graph.Constant(0f));
glsl.BindResource("waves", shader.DataTexture("waves", field));
```

GLSL の `uniform sampler2D waves;` を、同じ名前の資源として bind する。Color post も `RenderShaderKind.Color` と `GlslInputs.Post` で同様に bind できる。既に Cook した標準 skeleton の post は、`AuthorShaderComposition.Create` に sampler 名で引ける `RenderDataTextureSource` の辞書を渡す。元の post 用 Graph では同じ名前の `StorageBuffer` を bind する。C# の Compute／Color は `RenderShaderBuilder.DataTexture` または `ColorSampleBinding.DataTexture` を使う。Forward material は既存の field プロファイルと GPU1 を使う。

Forward GPU1 の opaque と GLSL 半透明では、`GlslInputs.Vertex` の `BindResource` に vertex Graph の `StorageBuffer` を渡し、`RenderAuthoringComposer.Material` の `vertexFields` に同じ名前で `ColorSampleBinding.DataTexture` または GLSL target の `ColorSampleBinding.Buffer` を渡す。二つのステージで同じ名前を読む場合は資源と sampler 設定を共有し、Standard の 4 本には 1 本として数える。頂点では `texture`／`texture2D`／`textureLod(..., 0)`／`texelFetch`／`textureSize` を使える。場面と RGBA8 の資源は `SHADER_GLSL_VERTEX_RESOURCE`。`displacementBound` は作者が宣言し、culling に使う。

`textureSize(waves, lod)` は指定段の幅と高さを `ivec2` で返す。`texelFetch(waves, ivec2(x,y), lod)` は整数の texel を読み、座標は repeat の宣言でも指定段の端へ clamp する。mip 付きの数値資源では両方とも有効範囲の整数 LOD を使える。mip のない資源と前フレームの sampler は定数の整数 0 を使う。RGBA8 や場面 sampler には `SHADER_GLSL_TEXEL_SAMPLER` を返す。

`DataTexture` と `GlslTarget` に `TextureMipFilter.Nearest` または `Linear` を指定すると、幅・高さを切り捨てで半分にしながら 1×1 まで作る。奇数寸法の辺は `Texture2DAsset` と同じ面積加重平均。CPU 資源は宣言時と差し替え時、GLSL ターゲットは producer を実行した直後に作る。`WhenInputsChange` が producer を再利用するフレームでは mip も再利用する。`textureLod` は定数・式のどちらでも LOD を範囲内へ clamp し、mip filter に従って最寄り段または前後の段を読む。mip がない場合の明示 LOD は定数 0。

RGBA16F の CPU 入力は最も近い binary16 へ丸め、±65504 超と非有限値を x・y・成分付きで拒否する。GPU の容量は RGBA16F なら 1 texel 8 byte、RGBA32F なら 16 byte で、全 mip を合算する。Plan 40 と shader IR 49 に拡張レイアウトを保存する。以前の reader は `COLOR_PLAN_JSON_VERSION` または `SHADER_SCHEMA_UNSUPPORTED` で拒否する。WebGPU は `TARGET_WEBGPU_GLSL_NUMERIC_TEXTURE_UNSUPPORTED` を返す。

材質フラグメントの `texture()` と `texture2D()` は、mip を宣言した数値資源で暗黙の LOD を使う。UV の x・y 画面微分をレベル 0 の幅・高さで各軸スケールし、長い方のベクトルの長さの log₂ を取る。Sampler が結果を mip 範囲へ clamp する。微分を含む shader IR は schema 50。vertex、`CompilePass`、`CompilePost` は LOD 0 を使い、`SHADER_GLSL_IMPLICIT_LOD_STAGE` の警告で `textureLod` を案内する。RGBA8 の `Texture2DAsset` の暗黙サンプリングは LOD 0。

製品の Tick で、描画を担当するスレッドから `renderer.ReplaceDataTexture("waveData", nextTexels)` を呼ぶと、次に記録するフレームの最初の読み取りより前に変更が反映される。フレーム内の Vulkan コピーは、提出済みフレームの読み取りの後に実行する。同一フレームまでに複数回呼んだ場合は最後の受理値を使う。大きさ、形式、filter、address の変更は `TryApply` で composition を交換する。更新が拒否された時は受理済み texel を保持する。

初期値を含む plan は schema 38、寸法を読む新 IR は schema 44。通常の plan JSON の容量上限を超える初期値は `DevelopmentPipelinePackage` の分割バイナリで保存できる。


## 固定サイズの GLSL ターゲット

`ColorPipelineBuilder.GlslTarget` で名前と寸法を宣言する。固定サイズの retained 資源で、既定は RGBA32F。Three.js の `HalfFloatType` 相当は `RenderBufferFormat.Rgba16Float`。前フレームにも同じ形式を使い、履歴の sampler は LOD 0 を読む。

```csharp
var target = composer.Resources.GlslTarget("waveField", 128, 64,
    previousFrame: "tPrev", initial: new Vector4(0, 0, 0, 1));
var shader = new RenderShaderBuilder(RenderShaderKind.Compute);
var glsl = GlslInputs.Pass(shader.Graph);
glsl.BindResource("tPrev", shader.NumericHistory("tPrev", target.PreviousFrame!));
var rgba = glsl.CompilePass("""
    uniform sampler2D tPrev;
    void main() {
        gl_FragColor = texture(tPrev, vUv) * 0.5 + vec4(1.0);
    }
    """, "wave-field.glsl");
composer.Compute("update-wave-field", target, shader.Build("waveField", rgba));
```

`vUv` の原点は左上で、数値ターゲットの行順と同じ。座標は各 texel の中心。GLSL pass の `gl_FragCoord.xy` は `vUv` と同じ左上原点の `(x + 0.5, 行 + 0.5)`。全画面 GLSL post の `gl_FragCoord.xy` は左下原点。`glslResolution` は宣言したターゲットの幅と高さ。GLSL が参照する `glslTime` は既存の uniform。初期値は Compute の値辞書で渡すか、`GlslInputs.Pass(graph, clock.Expression)` で `RenderShaderBuilder` の値を bind する。作者の uniform は `Bind<T>` で接続し、`SetColorUniforms` または `SetParameters` で更新する。各成分を `gl_FragColor` から直接書く。数値検査は `PerNode` または `FinalOutput` を選び、Cook の source map を GLSL の行へ戻せる。

既定の `EveryFrame` は完了するフレームに 1 回。経過時間に比例する計算には作者の uniform を渡す。`WhenInputsChange` は同じ入力値の間は結果を再利用する。強制更新は `ForwardRenderer.ResetComputeReuse()` または `PipelineDevelopmentSession.ResetComputeReuse()` を使う。前フレームを読むターゲットは `EveryFrame` を使う。最初の読み取りは宣言した初期値で、完了フレームの後に既存の `StoreHistory` がコピーする。候補を交換すると初期値から再開する。既存の History の値更新規則を使い、History を保持する時計は `HistoryClockUniform` で明示する。

別の GLSL ターゲットや DataTexture は `BindResource` と `RenderShaderBuilder.Buffer`／`DataTexture` で接続できる。対象の Compute は依存順に raster より前に実行する。material の vertex／fragment と GLSL post は同じフレームの結果を読む。数値を texel 単位で照合する時は nearest を指定する。標準 skeleton の post は `AuthorShaderComposition.Create` の `configureTargets` で登録したターゲットの ID を数値 sampler 名として使う。`GlslTarget(id, width, height, filter, address)` で nearest／linear、clamp／repeat を選べる。省略時は nearest／clamp。material が History を直接読むと既存の field 診断になり、pass で `opaqueColor`、`opaqueViewDepth`、`iChannel0` を宣言すると `SHADER_GLSL_PASS_SCENE_INPUT` を返す。

Standard は各辺 512、field は program 4 本・plan 32 本、History は 4 本。複数の値を RGBA の成分に詰められる。DeviceBudget では既存の対応範囲で宣言バイト数と実機の上限を使う。Forward の field は GPU1。Windows Vulkan の composition で使用し、GLSL pass を含む場合だけ IR schema 45 と plan schema 39 を使う。

### 数値出力とサブステップ

`CompilePassOutputs`（composition では `RenderShaderBuilder.BuildGlslPassOutputs` と `ComputeOutputs`）は、`layout(location=n) out vec4` の2〜4変数を一回の Windows Vulkan GPU dispatch で書く。location は0から連続し、`RenderComputeOutputBinding` は location 順。宣言順は問わない。異なる同寸・同寿命の RGBA32F target が必要で、出力を同じパスの入力にはできない。3・4出力だけは専用 binding ABI を使い、追加資源を予算に含める。`CompilePassPair` と `ComputePair` は引き続き2出力専用。

材質の raster MRT は `CompileMaterial` と `CompileLitMaterial` で location 0 から連続する2〜4個の `vec4` に対応する。lit の location 0 は基本色と opacity を供給する。`ColorPipelineBuilder.RasterOutput` で location 1 以後を順番に宣言し、`BindRasterOutput` で post の同名 sampler に接続する。不透明の主 Vulkan Forward pass が対象。 [骨組み作例](../examples/GlslRasterMrt/README.md)

### 不透明材質の深度

Windows Vulkan Forward の `CompileMaterial` と `CompileLitMaterial` で `gl_FragDepth` にデバイス深度 `[0,1]` を書ける。書かなかった分岐では raster 深度を使う。一定の範囲外値は診断し、実行時の非有限／範囲外の値は無効な材質結果とする。標準の早期深度棄却を前提にせず、重なりの多い場面では GPU 時間を測る。translucent、post、vertex、数値 pass、Deferred G-buffer、WebGPU、および同じ材質での `discard` との併用は未対応。深度を使う材質は IR schema 55 で区別する。

`ComputeGlslSteps` は明示的に1〜8回実行する。1回は既存と同じ経路。初回は target ごとの `NumericHistory`、2回目以後は直前の出力を読み、フレーム間へ保存するのは最後の出力だけ。各回は既存の pass 予算に数え、中間資源は単一出力で N−1 個、2出力で 2×(N−1) 個分を計上する。複数回では mipmap と自動 frame-history uniform は使わない。DPV の復元はトポロジと初期値の復元でありシミュレーション途中のスナップショットではない。

### 配列・3D データテクスチャ

`Texture2DArrayAsset` と `Texture3DAsset` は x→y→layer/slice 順の線形 RGBA32F 配列をコピーして保持する。`composer.Resources.DataTexture(id, asset)` と `shader.BindGlslDataTexture(glsl, name, handle)` で、`uniform sampler2DArray` または `uniform sampler3D` と接続する。レベル0から順に供給した mip を所有数値バッファへ詰め、データとサンプル座標のグラフを既存の保存・Cook・予算に含める。ネイティブ image view、render target、各層への書き込みは提供しない。

`texture` はレベル0、`textureLod` は最寄りの mip、`texelFetch` と `textureSize` は整数 mip。mip／texel 範囲外は端へ clamp。線形フィルターは2D配列で層を混ぜずに面内補間、3Dでは隣接slice間も補間する。無指定の mip 生成、暗黙派生の LOD と `textureGrad`、repeat と shader sampler の配列は未対応。基底各辺は1〜512、個別の詰めたデータは最大128 MiB。既存の実機予算と Standard（詰めた資源の各辺512）を超える候補は拒否する。
## 標準作者moduleへの接続

`AuthorShaderComposition.Create` は使用された標準Post資源・uniformだけを束縛し、実行時にtickと実出力寸法を更新する。従来の入力を要求しないShaderは同じ経路を使う。旧形式のpackage・画像の比較と新入力を使う開発／製品経路の確認は進捗・報告に記録する。
