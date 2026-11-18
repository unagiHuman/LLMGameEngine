# GLSL レンダリング資源の段 c

受入済みの段 b2 は `749a6c2a`。`342fb001` で、保管済みの内容を照合した証拠 14 ファイルを作例のソースから外し、README を報告の段 b2 へつないだ。

- `verify-shader-authoring.ps1 -Gpu` は CoreCLR／NativeAOT 各 108 件、`verify-rendering-authoring.ps1 -Gpu -Runtime Both` は各 186 件に合格。描画 catalog は両方で 32,760／32,768 byte。
- GLSL の CPU・GPU プローブと既存の field・Compute・History を両ランタイムで確認。段 2a の頂点、段 2b の半透明、段 2c の a1・a2・a3 を含む。
- 段 2a の頂点水面、段 2b の半透明水面、段 b2 の海岸を、両ランタイムで計 20 枚照合した。

回帰の内訳、候補 SDK、統合・公開、公開 SDK から生成した game-skeleton 製品の撮影は、共通 root の `artifacts/engine-glsl-render-target/report.md` の「段 c」と同階層の `c/` を参照。
