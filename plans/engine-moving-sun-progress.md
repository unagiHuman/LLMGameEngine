# 動く太陽と名前付き影

## 区切り 1

`codex/moving-sun` で、Forward material の named shadow と照明、同じ影を読む Color pass、明示 uniform の値を一括更新する候補を追加した。既存 setter の方向検査、所有権、失敗時の旧状態、資源回収を維持する。独自 graph の依存は診断で知らせ、Deferred／雲の地面影と独立 owner は明示的に拒否する。

CoreCLR／NativeAOT 各 101 条件、適用途中の 4 書き込み後の巻き戻し、旧 shadow setter 270 条件、120 更新の資源・Cook 再作成 0、SDK 作例の高・中・低の近遠画像と camera 移動を確認した。隔離 SDK の索引・診断・文書容量も確認した。複数 cascade 更新と雲の構成単独の実 GPU 検証、画質・60 FPS は未受理。

具体的な測定条件・CPU と lock・画像・失敗原本・既存画像 hash は共通 root の `artifacts/engine-moving-sun/stage1/report.md` を参照。engine への merge・push・SDK 公開はしていない。

## 区切り 2

Deferred の主 lighting と共有 output に、Sun・named shadow・雲の medium・明示 uniform の一括候補を接続した。既存 cloud の方向・medium 検査と、既存 setter の方向・所有権・旧状態保持を維持する。独立 owner は未対応として診断で拒否し、独自 graph の依存は引き続き警告する。

実 GPU の Forward 101条件、Deferred／雲／3 cascade の CoreCLR・NativeAOT 各136条件、途中失敗の2箇所での旧画像・output・owner・revision・History 保持、120更新で資源／Cook 再作成0を確認した。layer の一括更新は実装したが個別の実 GPU 試験は未実施。屋外の箱・地面の作例では影の向きと近遠・短い移動を確認し、表面の格子状の陰影と粗い影を残す。画質・時間品質・60 FPS は未受理。

SDK 作例・旧画像 hash・診断索引・計測条件と GPU 時間の範囲、失敗原本は共通 root の `artifacts/engine-moving-sun/stage2/report.md` を参照。engine への merge・push・SDK 公開はしていない。

## 統合 S4

作例の箱の格子は、既存 API の device-depth bias を作例内で 0.001 から 0.02 に変えると大部分が消えた。高高度の屋外近景には薄い点、粗い影と黒い背景が残る。engine の既定値や既存参照画像は変えていない。画質・時間品質・60 FPS は未受理。

隔離統合 source の SDK で2作例、旧 shadow と cloud ground の suite、索引と文書上限、新規 skeleton の既定画像と C# 交換、tidal-cove と旧影作例の hash を確認した。独立 owner、Deferred layer 単独実 GPU、任意 graph に複製した依存の自動検出は未対応・未確認。公開を含む最終状態と実行条件は共通 root の `artifacts/engine-round3-integration/S4/report.md` を参照。
