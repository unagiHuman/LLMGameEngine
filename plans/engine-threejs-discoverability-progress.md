# Three.js 名から公開 SDK を探す（G0）

Three.js 対応表に、既存 API で使える項目と、標準の書き方が無い項目を追加した。`find-api.ps1 -ThreeJs` から、用語・相違点・ゲーム側作例・該当する計画群を確認できる。

作例は `game-skeleton` から生成する。glTF と骨格、PNG、法線、LOD、線、cutout、3D 文字、環境光と cube probe、billboard、AO、bloom、解像度を扱う。LOD の coverage crossfade は opaque Deferred を使う。AO はゲーム側で Forward を明示合成する。glTF の既定材質、静的 adapter、骨格経路の違いも記載した。

実機画像、検索、既知の失敗、統合・公開結果は共通 root の `artifacts/threejs-discoverability/report.md` を参照。公開 API の不足は同報告の表に記録した。次の予定は共通 root の `plans/engine-threejs-general-parity-plan.md` を参照。
