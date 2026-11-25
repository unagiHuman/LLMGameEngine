# Three.js G6 描画状態の進捗

2026-11-25。`codex/threejs-render-state` の区切り1で停止。面・深度・描画順、glTF の面設定、Scene JSON schema 14 の候補を作成した。候補・基点を同じ G3 作例で撮影し、Three.js r187 の影の面の規則で床の23,143画素が変わることを確認した。色パスの Front を保ち、影の面だけを従来の両面にすると基点と全バイト一致した。

既存 glTF の影を維持するか、Three.js r187 に合わせて床の影の差を受け入れるかの判断待ち。統合・push・公開は保留。共通ルートの `artifacts/threejs-render-state/report.md` に比較画像、対照試験、照合結果と残作業を記録した。

## 区切り1の再開

2026-11-25。既定の影は従来どおり両面。色パスは glTF の `doubleSided` に従う。`ShadowSide = ForwardShadowSide.ThreeJs` で r187 の深度影の面選択を使える。シェーダーを使う側は Back／Double の `ForwardRasterState` を Cook にも渡すと、照明付き GLSL の裏面法線を処理できる。

CoreCLR の実 GPU で、Three.js r187 との 1080p の全景・近景・カメラ移動、GLSL の裏面、保存、WebGPU の事前診断、拒否時の色保持と資源回収を確認した。B-9、G0〜G4、骨組みの代表27枚、G3 glTF の6枚、固定 SPIR-V 31本は基点と一致した。配布 SDK の実行、統合、公開の結果は共通ルートの `artifacts/threejs-render-state/report.md` に記録する。

## 区切り2 複数の光

追加の `RenderLighting` から平行光・点光源・spot と半球光を Windows Forward に接続した。骨組みの `Describe`、Scene schema 15、照明付き GLSL に対応する。照明を追加した場合は専用データと製品を使い、固定シェーダー37本の全バイト一致を確認した。WebGPU は追加の場面光を診断する。

実 GPU の1080p 比較は両作例4視点。点光源16個と spot 4個の代表場面は RTX 4070 Laptop GPU の P0 で Forward 中央値0.5181 ms。配布版・統合・公開確認は共通ルートの `artifacts/threejs-render-state/report.md` を参照。

## 区切り3 点光源と spot の影

`ForwardLightShadow` を Windows Forward の点光源・spot に適用した。点光源は6面、spot は透視マップを使い、カメラの平行光に加えて合計4灯まで同時に影を描ける。`ReceiveShadow` はインスタンスの影の受光を指定する。Scene の schema 16 は新しい設定を保存する場面で使う。

実 GPU で r187 と3場面各4視点を比較した。DeviceBudget 超過の拒否で直前の RGBA を保持し、全 GPU 資源を回収した。回帰・配布版・統合・公開の結果は共通ルートの `artifacts/threejs-render-state/report.md` を参照。

## 区切り4 Windows Forward の MSAA

`RenderPipelineSettings.Msaa` と `RenderTargetProfile.WithMsaa` から 2・4・8 サンプルを選べる。骨組みは `GameShell.Msaa`、作者の GLSL は `ISkeletonMultisampling` を使う。既定は FXAA。Windows Vulkan Forward は HDR を線形平均し、整数 ID・深度・材質ガイドを同じ sample 0 から解決する。水面などの材質に不透明深度が必要な場合は、解決後の深度を渡して透過も指定したサンプル数で描画する。

WebGPU、透過時間フィルター専用のガイド、対象形式に未対応のサンプル数、FXAA の同時指定は具体的な診断を返す。比較、互換性、実 GPU の測定、配布 SDK の検証と公開の結果は共通ルートの `artifacts/threejs-render-state/report.md` を参照。
