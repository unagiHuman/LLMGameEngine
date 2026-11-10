# CPU／GPU フレーム重複

## 統合 I1／I2（2026-11-11）

SDK local GPU2 に cache identity を接続し、実 GPU の候補拒否・資源回収と既定画像を確認。B GPU2 の30秒平均／p95は視点1で17.56／23.61ms、視点7で17.81／22.78ms。旧 B SDK GPU2 は非対応。tidal-cove の統合 GPU2 producer 間隔は26.34／40.26ms、24.84／29.37ms。timestamp の校正後、前 GPU と次 CPU の重なりを確認したが、平均16.7msと長期安定60 FPSは未達。単回・事前CPU記録の一部欠測を含む詳細は共通rootの `artifacts/engine-speed-parts-integration/I2/report.md`、反映・公開は `I3/report.md` を参照する。

## 区切り3a（2026-11-11）

既定 `game-skeleton` の `ForwardRenderer.CreateDefault` は fused Deferred ではないため、GPU1 のまま。B の隔離コピーに公開 C# GPU2 opt-in を追加し、CoreCLR 視点1／7と NativeAOT 視点1で GPU1／GPU2 の固定画像同 byte を確認。native 初期化後に拒否される local-window 候補の回収と旧 owner／History の保持も実 GPU で確認した。

`eng/measure-frame-overlap.ps1` と集計器を準備したが実行していない。基準 SDK の B GPU2 は入口がなく未対応と明示する。並行 `codex/sdk-iteration` との具体的な差分・統合順、各製品・実行証拠・制限は共通 root の `artifacts/engine-frame-overlap/stage3a/report.md`。engineへの merge、push、SDK公開は行わない。

## 区切り2（2026-11-10）

SDK local window に有界 render-thread GPU2 の明示 opt-in、slot ごとの GPU timestamp と CPU QPC、成功済み private mesh／material コピーの厳密一致再利用を追加した。同期 Presenter と新規 template の既定は GPU1 のまま。View History の drain と exact Release を維持する。local window の自動 Reload はなく、候補の準備・採用は呼出元が担う。

CoreCLR の対象 Build と CPU主要確認、実 GPU の local window GPU1／GPU2 画像・History readback 一致、4 History scene の固定画像・終了時回収を確認。tidal-cove 既定表示の旧／候補16 frame PNG は同 byte、12 History の世代・frame 数も一致。検証条件・失敗原本、Reload／SDKの結果、作業中の証明書に関する逸脱は共通 root の `artifacts/engine-frame-overlap/stage2/report.md` を参照。測定値は限定的な動作確認で、B の前後比較・安定60 FPS・画質の受理ではない。engineへの merge、push、SDK公開は行わない。

## 区切り1

2026-11-10。`origin/engine` の `ac8107c` を基点に、区切り1として既存 GPU2／SDK 経路と毎 frame の検査を調査し、代表 workload の Profile なし実時間測定と次工程を設計した。本体の変更はない。

B の NativeAOT SDK ローカル Presenter は同期 GPU1 固定で、Showcase 用環境変数の GPU2 指定を読まない。視点1／7の30秒平均は27.84／31.46 ms、p95は35.74／44.70 ms。GPU2指定の追加2回も同期GPU1で、GPU2の結果ではない。新規ビルドと元の配布製品のhashは異なり、画素一致は未調査。

tidal-cove の GPU1 視点1／7は平均56.21／57.49 ms、p95 75.47／106.84 ms、GPU2は平均36.88／51.40 ms、p95 51.08／142.72 ms。各1回、Profileなし、実時間clock、停止・計時欠落0。GPU2は容量2、peak pending2、提出／完了が各881／881と633／633。順序・CPU負荷を制御した反復や物理的な重なり時間の測定はなく、因果効果・安定60 FPSを認証しない。

推奨は既存 GPU2 owner と SDK local Presenter の有界接続、static asset の所有済み検査証明の再利用、View History の安全な drain を保った CPU準備の先行、および slot別の軽量timestamp。具体的な条件・phase別の依存・代替案・失敗時の契約・測定原本・GPU lock を取らずに一度 Cook を開始して停止した逸脱は、共通 root の `artifacts/engine-frame-overlap/stage1/report.md` を参照する。区切り2の実装、engineへの統合・push・SDK公開は行わない。
