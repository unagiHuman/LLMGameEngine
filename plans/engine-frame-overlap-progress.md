# CPU／GPU フレーム重複：区切り1

2026-11-10。`origin/engine` の `ac8107c` を基点に、区切り1として既存 GPU2／SDK 経路と毎 frame の検査を調査し、代表 workload の Profile なし実時間測定と次工程を設計した。本体の変更はない。

B の NativeAOT SDK ローカル Presenter は同期 GPU1 固定で、Showcase 用環境変数の GPU2 指定を読まない。視点1／7の30秒平均は27.84／31.46 ms、p95は35.74／44.70 ms。GPU2指定の追加2回も同期GPU1で、GPU2の結果ではない。新規ビルドと元の配布製品のhashは異なり、画素一致は未調査。

tidal-cove の GPU1 視点1／7は平均56.21／57.49 ms、p95 75.47／106.84 ms、GPU2は平均36.88／51.40 ms、p95 51.08／142.72 ms。各1回、Profileなし、実時間clock、停止・計時欠落0。GPU2は容量2、peak pending2、提出／完了が各881／881と633／633。順序・CPU負荷を制御した反復や物理的な重なり時間の測定はなく、因果効果・安定60 FPSを認証しない。

推奨は既存 GPU2 owner と SDK local Presenter の有界接続、static asset の所有済み検査証明の再利用、View History の安全な drain を保った CPU準備の先行、および slot別の軽量timestamp。具体的な条件・phase別の依存・代替案・失敗時の契約・測定原本・GPU lock を取らずに一度 Cook を開始して停止した逸脱は、共通 root の `artifacts/engine-frame-overlap/stage1/report.md` を参照する。区切り2の実装、engineへの統合・push・SDK公開は行わない。
