# Three.js G6 描画状態の進捗

2026-11-25。`codex/threejs-render-state` の区切り1で停止。面・深度・描画順、glTF の面設定、Scene JSON schema 14 の候補を作成した。候補・基点を同じ G3 作例で撮影し、Three.js r187 の影の面の規則で床の23,143画素が変わることを確認した。色パスの Front を保ち、影の面だけを従来の両面にすると基点と全バイト一致した。

既存 glTF の影を維持するか、Three.js r187 に合わせて床の影の差を受け入れるかの判断待ち。統合・push・公開は保留。共通ルートの `artifacts/threejs-render-state/report.md` に比較画像、対照試験、照合結果と残作業を記録した。

## 区切り1の再開

2026-11-25。既定の影は従来どおり両面。色パスは glTF の `doubleSided` に従う。`ShadowSide = ForwardShadowSide.ThreeJs` で r187 の深度影の面選択を使える。シェーダーを使う側は Back／Double の `ForwardRasterState` を Cook にも渡すと、照明付き GLSL の裏面法線を処理できる。

CoreCLR の実 GPU で、Three.js r187 との 1080p の全景・近景・カメラ移動、GLSL の裏面、保存、WebGPU の事前診断、拒否時の色保持と資源回収を確認した。B-9、G0〜G4、骨組みの代表27枚、G3 glTF の6枚、固定 SPIR-V 31本は基点と一致した。配布 SDK の実行、統合、公開の結果は共通ルートの `artifacts/threejs-render-state/report.md` に記録する。
