# 主ビューの TAA と追加ビュー、GLSL の受光

Windows Vulkan HDR Forward GPU1 で `WindowsForwardTaa` と `RenderViews` を併用する。主ビューのみ Halton 8 で jitter し、色と深度の履歴を使う。出力ビューの矩形内は TAA の深度・ID を無効化する。

主マスク、割り当て、ビューの構成が変化した場合は履歴を捨てる。通常のカメラ移動は再投影し、カメラカットと解像度は従来の履歴の契約に従う。

`ShaderGlslCompiler.BindShadow` は、材質と Color pass の `shadowVisibility` を既存の方向光・カスケードのサンプリングへ接続する。追加ビューは主の影を共有する。[骨組み作例](../eng/binary-sdk/examples/taa-render-views/README.md)と[影を読む作例](../eng/binary-sdk/examples/glsl-shadow-visibility/README.md)を参照。

GPU 確認・既存回帰・候補 SDK・比較画像の結果は共通ルートの `artifacts/taa-views/a1/report.md` に記録する。
