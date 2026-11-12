# ビルド高速化・GPU2・見た目部品の統合

## R1：手元の統合

2026-11-11。`origin/engine` の `e4fba5d4ac148101f48a300fda19add1e11c74c9` から `codex/round2-integration` を作成し、build-speed `8abdd63`、gpu2-default `970ec63`、visual-parts `c73d257` の順に no-ff merge した。visual-parts の後続 commit は含めない。共有 engine worktree、engine branch、公開 SDK は変更していない。

Forward の FXAA 出力に明示 overlay を重ねた後、GPU2 の共有 publication を行う。FXAA の無効時と有効時の graph・query 枠を保持し、frame ごとの upload・fence と共有資源の同期を維持する。SDK receipt と固定 Shader 契約 v2、iteration Shader の Release 拒否を併存させた。検証、初回失敗、残件と環境は共通 root の [R1報告](../artifacts/engine-round2-integration/R1/report.md)を参照する。

通常 SDK 出力は `sources/` を省略する。参照 source の有無・改変がバイナリ検査に影響しないことを検証する際、実際の配布 source がなければ、検証用の隔離 SDK コピーに合成 fixture を作り、試験後に取り除く。配布済み SDK の書換えや検査対象・期待診断の緩和はしない。

## Backlog

- R1 時点では、新規 `browser-surface` の初回 restore による `packages.binary-coreclr.lock.json` 生成を入力変更とみなして `GAME_DEV_INPUT_CHANGED` で止まった。生成済み lock file がある新規 session では Reload と失敗候補後の旧世代保持を確認した。初回失敗を成功結果で置き換えず報告に残す。初回起動は R2 で修正した。
- R1 はローカル統合と限定確認である。engine への merge、push、SDK 公開、実 device loss、present-wait 非対応 device、長時間性能・自然画質の受理はこの段階に含まない。

## R2：初回起動の修正と反映

新規 game の初回 restore に限り、開始時に存在しなかった CoreCLR lock file の生成を初期入力に取り込む。それ以外の変更は従来どおり検出し、確立後の lock file も fingerprint に含める。非公開 SDK の新規 game で初回起動、Shader Reload、lock file 変更の検出と再起動を確認した。engine の統合・公開 SDK の確認結果と R1 の失敗原本は共通 root の `artifacts/engine-round2-integration/R2/report.md` を参照。

実 device loss、present-wait 非対応 device、B の Reload 接続、一般の C# Shader の Reload、ロジック再起動時間、弱いコースティクス、WebGPU の沿岸作例は継続する。

## R3：沿岸作例の黒化修正

見た目部品 `04c0ae0` までを統合し、`WaterFoamSource` を直接使う作者へ `Saturate` と History 汚染の注意を追加する。泡の入力検査は維持。既定画像、10秒以上の泡 History、engine 反映と公開 SDK の結果は共通 root の `artifacts/engine-round2-integration/R3/report.md` を参照。

Backlog：tidal-cove の黒化対策で未特定だった無効な画素の発生源も、泡入力が浮動小数点の丸めで範囲外に出る同種の原因かもしれない。これは仮説であり、まだ確認していない。

## R4：SDK 入口と最終検証の統合

SDK 入口 `c4ec21c` と最終検証高速化 `7420b85` をこの順に統合する。容量超過を避けるため検査共有と明示 cache 予算の説明を専用頁へ集約し、関連診断を検索索引へ追加。統合・検証・公開 SDK の結果は共通 root の `artifacts/engine-round2-integration/R4/report.md` を参照する。

Backlog：診断索引の未登録候補約5,000件（内部用を含み、到達性未確認）、formal 生成の180秒制限付近の遅延、旧 SDK の API 比較で消えた API と追加された API を区別する案、同じ source の NativeAOT 製品が11 byte異なり検証結果を再利用できない問題、B 独自の20,886 frame監査が最終検証の大半を占める問題。
