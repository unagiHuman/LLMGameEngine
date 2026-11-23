# Three.js G1 環境光

作業指示は共通 checkout の `plans/engine-threejs-environment-workorder.md`。Windows HDR Forward の明示 scene 入力を追加した。基点は `84132aaa`。

- `EnvironmentImageCooker` の RGBE/RLE・PNG/JPEG、線形 RGB の equirect、明示予算の `EnvironmentLighting.Cook` を接続。既存の `TextureCubeAsset.MaximumSize` と `EnvironmentLighting.Bake` は従来どおり。PDF と立体角を使用し、内容ハッシュで Cook を再利用する。
- `RenderSceneFrame.WithEnvironment` は既定の金属・粗さ材質向けの Forward variant を選び、既存の明示材質と無指定時の shader 経路を維持する。背景は深度1で描き、透明パスの前に解決する。他方式の大気背景との組合せには診断を返す。
- 256面を使う studio HDR、骨格付き Fox、近景と遠景、空の反射を収録した SDK 作例は `examples/scene-environment`。測定、比較、未確認項目と SDK 公開は共通 root の `artifacts/threejs-environment/report.md` を参照。
