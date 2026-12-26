# 検査を省いた材質で画像と奥行きを読む（2026-12-24）

branch `claude/overlap-finish`。Apple M3・macOS 15・MoltenVK で確認。Windows と iOS では実行していない。

## 直したこと

`ShaderNumericChecks.ThreeGpu` の名前付き材質は、エラーを出さずに間違った絵を出すことがあった。

- 画像の模様が崩れる：この設定では画像ごとにサンプラーを使うが、共有の配置にはその場所がない。サンプラーを使う材質には、必ず専用の配置を作るようにした（`MaterialProgramsGPU.cs`）。
- 奥行き（`opaqueViewDepth`）や画面上の位置を使う半透明が消える：専用の配置に、描画のたびに渡す値（push constant、80 バイト）の範囲がなかった。値は渡していたので、Vulkan の規則に反していた。範囲を宣言した（`MaterialDeviceGpu.cs`）。以前は MSAA の時だけ宣言していた。

2 つ目は `ThreeGpu` に限らない。`texture()` を使う普通の設定の材質でも、専用の配置で奥行きを読めば同じ規則違反になる。

## 確認

- 新しい検査 `tests/Engine.Rendering.QuickMaterial.Probe`：検査ありの材質の絵と比べる。直す前は 2 件失敗（最大の差 133 と 143／255）、直した後は全件合格（最大 1）。
- 2 つ目はこの検査では再現しない。カメラ・影・環境光・深度先行描画・頂点の色・ほかの材質を足しても、直す前から正しい絵が出た。再現したのは肉の試作の煙で、1 つ目だけを直すと煙が全部消え、2 つ目も直すと検査ありの煙と平均差 0.03・最大差 6 になった。場面によって動いていた理由は特定していない。
- 重ねる表示の検査（`MacQueuedPresent.Probe`）は合格（宣言した色の仕上げは、これまでどおり Windows 専用で省略）。
- 肉の試作：検査 61 件合格。切る 38・焼く 30・皮はぎ 27 コマの絵は、直す前のエンジンと一致。

JavaScript の three.js のゲーム（`Engine.Js.Game`）は名前付き材質を使わないので、この変更を通らない。C# の `Engine.Three` は通ることがあるが、実行していない。

## 残り

- Windows での GPU 検査と、`Engine.Three` の材質の確認。
- 頂点属性を使う材質と `opaqueViewDepth` の組み合わせは調べていない。そうした材質のフレーム用の配置（`CreateAttributeFrameLayout`）には、奥行きの場所がない。
