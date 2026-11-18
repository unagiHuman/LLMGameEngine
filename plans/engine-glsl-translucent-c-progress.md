# GLSL 半透明材質の段 c

作業指示の段 a1・a2・b の受入済みコミット `c97750c8` から開始した。Windows x64、.NET SDK 10.0.403、Vulkan、NVIDIA GeForce RTX 4070 Laptop GPU で検証した。

- 公式 GPU 回帰は CoreCLR／NativeAOT 各 108 件（shader authoring）、各 186 件（rendering authoring）。Rendering の teardown は各 7 件で全回収。カタログ全体は各 32,760／32,768 byte。
- GLSL は CPU 各 99 件、GPU 各 53 件。既存のシェーダー出力は各 67 ファイルが基準とバイト一致した。段 2a の頂点プローブ画像は各 4 枚が一致した。
- 段 a1 は合成 96 画素で最大 0 ULP、変位と等価な instance の比較は両パスで各 16,384 画素一致、拒否 22 件で旧版保持。段 a2 は色 4 条件各 16,384 画素で差 0、正射影・透視の厚さは各 6,400 画素で相対誤差 0、拒否 11 件で旧版保持。両ランタイムで確認した。
- 既存材質の出力 188 ファイル、段 a1 の出力 354 ファイル、段 a2 の出力 18 ファイルは各 Runtime で基準とバイト一致した。

測定値と実行原本の参照先は共通 root の `artifacts/engine-glsl-translucent/report.md` の「段 c」と `artifacts/engine-glsl-translucent/c/`。

- 段 2a の水面作例は固定 2 時刻で基準画像と一致。Cook、HDR、パスと資源の記録を含む 124 ファイルと追加の画像照合 4 件が一致した。
- skeleton の通常・物理 2 枚、tidal の 16 フレーム後の画像、coastal-water の 22 枚も基準とバイト一致した。B-2 の Cook は 6,871 node、1,441,435／2,097,152 byte。B-4 のコピーを候補 SDK で再 Cook し、視点 1・時刻 0 の画像が一致した。両方の Cook 出力は計 8 ファイルがバイト一致した。
- 候補 SDK の完全検証は回帰の前後で成功。候補 manifest の SHA-256 は 734bf061e5b05ba4cce005322b1ba04152465bdff36c9c92e1403a83e2c3d84a。
