# SDK モジュール 第2段階 c　2026-12-30

`origin/engine` の b6f0715e から `codex/engine-fir`。統合、push、SDK 公開は依頼側。
[仕様](../spec/engine-fir-v1.md) ／ [制作例](../eng/binary-sdk/docs/js-backend.md#fir-trees-for-walking-under)。
実行記録と画像は共通ルートの `artifacts/engine-modules/report-stage2c.md` と `fir/` に保存。

- アドオン fir は outdoor に依存する。3段で大枝を共有し、樹皮と針葉を生成する。
  近い房の一部を折り、中間は細い小枝、遠くは大枝に小枝の模様を載せる。影は遠景の形を使う。
  `land.reveal` では枝の途中と先を調べ、影を維持して幹側へ畳む。既存の pine の生成処理は変更なし。
- `engine modules remove` は lock 検査、依存解決、リテラルの使用検査をゲームの排他内で行う。
  `eng/verify-engine-modules.ps1` の小型配布でランチャーから add / remove、依存元・ソース行による拒否、
  旧記録保持、不要な依存の除外、共有依存と取得物の維持、コアだけへの復帰を確認。
- 目録90ファイル、エラー説明558件、JS の fir、terrain、Web 出力の検査に合格。
  Web 検査は公開 SDK の tools/compute/typescript.js を TYPESCRIPT_JS に指定。
  iPhone 用は Windows 上で JS 結合49モジュールまで。Mac のシェーダー収集、署名、実機は未検証。
- 公開 SDK 20261230-020416-b6f0715 の CoreCLR 検証ホストに変更した JS と見本を配置。
  Windows と Chrome 各12枚、1600×900、11時と18時半、通常照明の単木、移動5地点。Windows は連続12コマも確認。
  既存 land の近景・樹種、forest の960×540各3フレーム目は旧版と PNG 同一。
  GPU は共通の列を通し、909本の全景で1回、2400×1350、396フレーム。中央値10.74 ms、p95 11.80 ms、
  描画メモリ199.23 MB は場面全体。鹿肉の写しとの速度差やメモリ増分は比較していない。

樹冠内部の暗さ、真横の一部の房が細長い帯に見える点、斜面での樹形の反復が残る。次は小枝の断面と透過光。
全視点のちらつき、距離切替、写実品質、継続60 FPS は未受理。動的に合成した import 名の解析は対象外。
