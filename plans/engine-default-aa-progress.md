# SDK 骨組みの既定 FXAA（B1）

2026-11-22。Windows `game-skeleton` の新規生成で `fxaa-v1` を既定にする。

通常 Forward は `GameShell.ShaderPaths` が固定 FXAA を渡す。作者 GLSL は `AuthorShaderComposition.BuildPlan` が Bloom を含まない `WindowsForwardFxaa` を選び、`SceneLinear` には tone、sRGB 符号化、FXAA を順に適用する。`DisplaySrgb` からは最終 FXAA だけを通して提示できる。Bloom と tone は `COLOR_OUTPUT_DISPLAY_MUST_BE_FINAL` で拒否する。生成マニフェストと製品の出荷物に FXAA の SPIR-V と reflection を含める。

通常 Forward は `GameShell.EnableFxaa` の宣言、作者 GLSL は `PostModule` の `ISkeletonAntialiasing.EnableFxaa` で opt-out できる。旧 SDK のゲームは新 SDK で host を生成し直すまで従来のまま。Browser テンプレートの既定は従来どおり。

256×256 の初期フレームの新しい SHA-256 は `3d987037e48f1431c41afb59f8eee800d2fcdc76bde67cfec75b54e80b475d64`。従来の SHA-256 `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a` は opt-out の基準として保持する。[色出力契約](../spec/color-output-contract-v1.md)／[生成 README](../assets/templates/game-skeleton/README.md)

B-9 複製の視点 2 は旧 SDK と opt-out が全バイト一致し、既定 FXAA の平坦な領域の RGB も一致した。画像・GPU 時間・各検証と統合／公開の結果は共通 root の `artifacts/default-aa/report.md` に記録する。
