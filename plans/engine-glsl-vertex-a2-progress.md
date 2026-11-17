# GLSL 頂点・段 a2（2026-11-18）

`codex/glsl-vertex` の `e097c828` を基点に、`CompileMaterial(source, module, vertexProgram)` で smooth varying を Forward に接続した。頂点数値検査は `PerNode` と `FinalOutput` に対応し、NaN を検出すると元の mesh 頂点で無効色を出す。Shader IR schema 40 と material package の印は新機能を使う場合に適用する。

RTX 4070 Laptop GPU で 2 本の varying を読み、HDR 256 成分が CPU と完全一致した。拒否 24 件で旧 revision・画像・保存を保持した。頂点の位置・法線・varying に NaN を作った 6 件で GLSL の 6 行目を検出し、各 16,384 画素を元の mesh に描いた。保存は 57,656 byte、復元前後で HDR と PNG が一致し、段 a1 reader の拒否を別プロセスで確認した。

既存の CPU 検査 99 条件と、段 a1 の GPU 48 値、画像と影の byte 一致を再確認した。新機能を使わない 24 ファイルは段 a1 の保存済み生成物・段 a1 DLL・段 a2 DLL で一致した。数値、上限根拠、診断、失敗原本の場所は、共通 root の `artifacts/engine-glsl-vertex/report.md` の「段 a2」を参照。

製品コード `26abf890`・`7941a0fb`、検証 `b8580996`。段 b、NativeAOT、統合・push・SDK 公開・ゲーム作成は未実施。
