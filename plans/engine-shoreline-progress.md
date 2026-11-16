# 水際の膜・濡れ・泡の作例

2026-11-16。作業指示は [engine-shoreline-film-foam-workorder.md](engine-shoreline-film-foam-workorder.md)。公開部品を組んだ `examples/coastal-shoreline` を追加し、既存 `coastal-water` は変更しない。検索・Three.js 対応表・視覚部品の入口も追加した。

256×256 の固定場は 32×38 m、約 0.125×0.1484 m/texel、流れを含む場と履歴の論理量は 4,194,304 byte。遡上の接触と流れを泡の発生・輸送・地面の濡れへつなぎ、同じ濡れを砂の色と粗さへ反映する。膜の連続被覆と、泡量に応じて崩れる細胞模様も使う。局所の作例であり、海岸全域を覆うものではない。

公開 SDK `20261116-035042-fee4d14` を使った 1920×1080・視点 1／2／9・近景の 5／10／20 秒と短い移動を撮影。0〜30 秒の毎秒値は非有限 0、泡と濡れは 0〜1。代表 frame の場 Pass は 0.052224 ms、History store 0.011168 ms、開発・表示とも資源全回収。単回値で性能認証ではない。２回の調整後も近景の密な縞、周期的な泡模様、水際のぼけが残り、画質・時間品質は未受理。

既存の固定 512 KiB 保存形式ではこの plan を `DEV_PIPELINE_SIZE` で拒否した。上限は変えず、作例は公開されたメモリ内 plan から表示 renderer を作る。保存・復元を確認したと扱わない。`scene-window` は `dev-game.ps1` に対応しないため、作例の直接 `PipelineDevelopmentSession` の capture と区別する。

撮影・数値・失敗原本と作業中の詳細は共通 root の `artifacts/engine-shoreline/report.md`。視点 2／9 の濡れ・膜・網目前後の灰色画像と histogram を取得した。診断では最終の雲合成を省いており、通常画像との条件差がある。候補 SDK の検査、統合・公開、公開 SDK でのゲーム確認は進行中。
