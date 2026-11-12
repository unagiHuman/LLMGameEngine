# 動く太陽と名前付き影

## 区切り 1

`codex/moving-sun` で、Forward material の named shadow と照明、同じ影を読む Color pass、明示 uniform の値を一括更新する候補を追加した。既存 setter の方向検査、所有権、失敗時の旧状態、資源回収を維持する。独自 graph の依存は診断で知らせ、Deferred／雲の地面影と独立 owner は明示的に拒否する。

CoreCLR／NativeAOT 各 101 条件、適用途中の 4 書き込み後の巻き戻し、旧 shadow setter 270 条件、120 更新の資源・Cook 再作成 0、SDK 作例の高・中・低の近遠画像と camera 移動を確認した。隔離 SDK の索引・診断・文書容量も確認した。複数 cascade 更新と雲の構成単独の実 GPU 検証、画質・60 FPS は未受理。

具体的な測定条件・CPU と lock・画像・失敗原本・既存画像 hash は共通 root の `artifacts/engine-moving-sun/stage1/report.md` を参照。engine への merge・push・SDK 公開はしていない。
