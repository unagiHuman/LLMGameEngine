# 見た目の部品・区切り1（未完）

2026-11-11、`codex/visual-parts`。SDK の getting-started と Catalog の `visual` layer に水・海・空・雲・霧・Bloom・TAA の発見入口を追加。32 KiB の Catalog 予算は維持し、既存の overview と詳細 ID を残す。統合基点の既存 overview は 33,582 byte で検査失敗していたため、概要中の重複案内を短縮し、新 layer を明示的に別取得する。現行 overview は 32,591 byte、実行した CPU 100条件は成功。

公開 API の沿岸作例は FFT・泡・水面・同一Viewの反射と Scene の途中版。SDK生成ゲームを CoreCLR Build し、shader Cook まで実行したが、compute geometry が必要とする `shaders/geometry-validate.comp.spv` が SDK に無く、候補採用が `SPIRV_SIZE` で失敗した。固定 shader を別のエンジンcheckoutからコピーしていない。作例は明示診断を返す。コースティクス・遡上・膜は未接続、Native画像・動作は未確認。標準 WindowsDeferred の共通Planは WebGPU の Bloom で拒否され、Bloomなしの別条件は乾いた事前検査だけ通る。Browser動作の証拠はない。

template 既定は未変更。未変更の生成 Forward template を capture し、別コピーの明示 pipeline で FXAA 有無を測定。既定と明示 pipeline off でも画素が変わるため、FXAA 単独の差と分けて記録した。B 視点1・2・5・7・9 の比較は未実施、画質は未受理。実行条件・数値・制約・失敗原本は共通rootの `artifacts/engine-visual-parts/stage1/report.md`。統合・push・SDK公開なし。作例の完成、SDK不足固定shaderの正式な対応、両Target・B比較は残作業。
