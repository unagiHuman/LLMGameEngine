# 速度と標準部品の統合：I1

2026-11-11。`origin/engine` の `ac8107c` から隔離 branch `codex/speed-parts-integration` を作り、SDK 試行時間、frame overlap、標準部品を順に統合した。GPU2 local window に明示 pipeline cache と package identity を接続し、不一致・破損の拒否、候補失敗時の旧 owner／History 保持を CoreCLR／NativeAOT の実 GPU で確認した。

代表確認は render thread 47／47、Temporal 46／46、tidal-cove 既定画像の指定 SHA-256 一致、隔離 SDK の新規ゲーム Build／Cook／180 Present、B 写しの GPU1／GPU2 同画像。B の View 7 では旧画像にない水平境界が残り、画質は未受理。画像・条件・切り分けと確認範囲は共通 root の `artifacts/engine-speed-parts-integration/I1/report.md` を参照。

I2 の時間測定は未実施。engine への統合、push、SDK の公開は行っていない。
