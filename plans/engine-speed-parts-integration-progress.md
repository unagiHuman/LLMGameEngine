# 速度と標準部品の統合

2026-11-11。`origin/engine` の `ac8107c` から隔離 branch `codex/speed-parts-integration` を作り、SDK 試行時間、frame overlap、標準部品を順に統合した。GPU2 local window に明示 pipeline cache と package identity を接続し、不一致・破損の拒否、候補失敗時の旧 owner／History 保持を CoreCLR／NativeAOT の実 GPU で確認した。

代表確認は render thread 47／47、Temporal 46／46、tidal-cove 既定画像の指定 SHA-256 一致、隔離 SDK の新規ゲーム Build／Cook／180 Present、B 写しの GPU1／GPU2 同画像。B の View 7 では旧画像にない水平境界が残り、画質は未受理。画像・条件・切り分けと確認範囲は共通 root の `artifacts/engine-speed-parts-integration/I1/report.md` を参照。

## I2：時間測定

2026-11-11。B と tidal-cove を基点／統合後の各対応 GPU1／GPU2 で実時間30秒ずつ測定。B 統合 GPU2 の平均／p95 は View1 17.56／23.61ms、View7 17.81／22.78ms。tidal-cove 統合 GPU2 の producer 間隔は26.34／40.26ms、24.84／29.37ms。基点 B GPU2 は非対応。GPU2 の校正済み timestamp では CPU と前 frame GPU が重なるが、平均16.7msは達成していない。

B と新規ゲームの変更→撮影、Shader Cook、起動、NativeAOT と配布向け検証を各1回ずつ計測。新規 game の統合 NativeAOT は長い作業 path で失敗し、短い path・SDK参照の別診断では成功。B の初回 ZIP は計測 fixture の名前違いで失敗、修正後に元の全検査を通過。最初の B 3系列の事前 CPU 採取は不備で復元不能、失敗・単回値・監視負荷と cache 条件を含む詳細は共通 root の `artifacts/engine-speed-parts-integration/I2/report.md`。B の水平境界・画質は引き続き未受理。

## I3 と Backlog

engine への反映・公開結果と公開 SDK の短いパスでの NativeAOT 検証は、共通rootの `artifacts/engine-speed-parts-integration/I3/report.md` を参照。

- B の View 7 の水平境界は package に追随するが、その中の原因・画質は未受理。
- 新規 game のロジック変更は Scene の key 不一致で再 Cook し、I2 単回で34.85秒。Scene identity の分離と export／Build の短縮を検討する。
- I2 の深い game では NativeAOT DLL への未正規化参照が基点256文字／統合261文字。game 側の深い配置は共通で、SDK の公開版と I1 の隔離版の置き場所の差が5文字。長い相対参照の正規化・短縮による限界の緩和は別工程で検討し、この工程では SDK を変更しない。
- WebGPU Shader cache の総容量・件数の自動退役、既定 Forward template の GPU2、GPU2 overlay・動く方向光の影は別工程。
