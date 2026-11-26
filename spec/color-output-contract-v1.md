# Color output contract v1

Color shaders default to `ColorOutputEncoding.SceneLinear`; existing shader IR and the default Reinhard output stay unchanged. `GlslOutputs.Color(graph, rgba, ColorOutputEncoding.DisplaySrgb)`, `ShaderGraphBuilder.Build(entry, rgba, ColorOutputEncoding.DisplaySrgb)`, and the Color `RenderShaderBuilder.Build` overload explicitly declare already sRGB-encoded screen values. Only the explicit form adds a schema 37 envelope to shader IR. Material is linear and rejects DisplaySrgb.

The final authored `DisplaySrgb` Color feeds Windows presentation directly or through a single final `fxaa-v1` pass. FXAA reads and writes encoded RGB values without decoding or encoding them again. Bloom, tone, other Color passes, sampled Color and History consumers are rejected with `COLOR_OUTPUT_DISPLAY_MUST_BE_FINAL`. Target inspection reports bypassed tone whether or not FXAA is selected. The output pack clamps to 0..1 and quantizes to UNORM. UI follows the Color pipeline in its existing order. The Windows shared presenter transfers the encoded pixels to a UNORM swapchain without another sRGB encode. Nonfinite validation is unchanged. Other targets reject this path with `COLOR_OUTPUT_DISPLAY_TARGET_UNSUPPORTED`.

The final authored Color is evaluated at render resolution. DisplaySrgb therefore requires equal render and output extents and no neural reconstruction; incompatible settings fail with `COLOR_OUTPUT_DISPLAY_EXTENT_UNSUPPORTED` instead of modifying the encoded pixels through an upscale.

`ToneMapOperator.None` is a separate linear route. It applies explicitly selected exposure, clamps linear RGB to 0..1, then encodes sRGB. `Reinhard=0`, `AcesFilmic=1`, and default Reinhard retain their existing values and behavior. A GLSL Post whose final output assignment calls `LinearToSrgb` without DisplaySrgb produces the `GLSL_POST_DOUBLE_SRGB` warning in the development session; the candidate is not rejected or changed. The warning recognizes a direct call or the first argument of a final `vec4` output constructor.

Examples and expected pixels are in `eng/binary-sdk/examples/glsl-shader/`. `find-api.ps1 -ThreeJs outputColorSpace`, `NoToneMapping`, `OutputPass`, or `ShaderPass` reaches the corresponding public contract.

## Windows game-skeleton baseline

The generated skeleton enables `fxaa-v1`. On the author GLSL route, `WindowsForwardFxaa` applies FXAA after tone and sRGB encoding for `SceneLinear`, or directly after `DisplaySrgb`. The built-in Forward route filters its encoded attachment.

The unedited skeleton's tick-zero 256×256 offscreen PPM SHA-256 is `3d987037e48f1431c41afb59f8eee800d2fcdc76bde67cfec75b54e80b475d64`. Opt-out preserves the previous default PPM byte for byte with SHA-256 `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a`.
## 作者による tone 後の処理

`RenderAuthoringComposer.ToneMapForDisplay` は符号化済み sRGB の中間 Color を返す。次の作者パスには sRGB の入力と `DisplaySrgb` の出力を宣言し、結果を Compile の出力にする。FXAA を選んだ構成では、その直後に適用される。profile の tone や bloom を重ねる構成は既存の色契約で拒否する。

`ISkeletonPostProcessing` の `SkeletonPostSettings.AfterToneMap` は同じ経路を使う。GLSL では `GlslInputs.ScreenPost(graph, displayColor: true)` と `GlslOutputs.Color(graph, rgba, ColorOutputEncoding.DisplaySrgb)` を組み合わせる。HDR の `ScreenPost` は scene の線形色を読む。追加の uniform は `SkeletonPostPass.Uniforms` に初期値を置く。作者の行列は `BindUniformMatrix` が宣言した列ごとの vec uniform として渡す。レンダラーは同じカメラの `cameraViewProjection` と `cameraInverseViewProjection` を提供する。C# の対応入力は `RenderViewShader.MatrixColumn`。

`ScreenPost` の `sceneWorldNormal` は world 法線の xyz、`sceneMotion` は前フレーム UV・depth・有効性、`previousSceneColor` は前フレームの線形 scene 色を読む。シェーダーが参照した入力だけを plan に追加する。C# の作者パスは同じ SceneNormal・SceneMotion・History の型付き binding を使える。
