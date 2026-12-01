# 切り抜き材質から作る影の深度版

Windows Forward の作者材質は `ShaderDevelopmentCooker.ShadowDepth` で方式を選ぶ。既存の Cook は `Legacy`。新規のバイナリ骨組みは `skeleton-shadow-depth.txt` で `CoverageProjectedMip` を選ぶ。既存ゲームは設定ファイルを置いて再 Cook できる。

`Coverage` は既存の材質 IR を使い、Slang の最適化で coverage の計算から外れる仕事を除く。頂点は最適化されたフラグメントが参照する location と光源への投影を出力する。 `CoverageProjectedMip` は名前付き 2D 画像の、関数本体直下にあるリテラル LOD 0 の読み取りに光源の投影微分を使う。分岐やループ内、可変 LOD、明示勾配は作者の指定に従う。

Windows Forward の互換・場面光の影は coverage 版があると program・mesh ごとにまとめる。 `ForwardFrameInput.GroupShadowDraws` で描画順を明示できる。隣接する instance の結合は従来の提出と共有する。

照合、SPIR-V 命令数、GPU 深度・画像・計測、互換性と候補 SDK の結果は共通ルートの `artifacts/shadow-depth/s1/report.md` に記録する。
