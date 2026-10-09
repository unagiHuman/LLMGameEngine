# AI向けの制作サンプル素材

[ai-samples.json](ai-samples.json)は、AIが目的に合うSourceと実画面を探すための索引。各Sampleの`ai-sample.json`に、Live入口、複製するC#、調整点、対応環境、品質上の残りを記録する。JSON内のpathはそれぞれのmetadataファイルのdirectoryから解決する。

この索引はrepository内のAI参照素材。現在のSDK exporterは`assets/showcase`を同梱しないため、SDK配布への登録は別工程となる。

| 素材 | 用途 | 参照 |
| --- | --- | --- |
| `vfx.campfire-volume-flow` | 体積炎、煙の横流れと巻き込み、火の粉、暖色光、Heat／Bloom | [metadata](vfx-fire-lab/ai-sample.json)・[制作ガイド](vfx-fire-lab/README.md)・[実録画](vfx-fire-lab/preview.gif) |

AIはまずSampleの用途とpreviewを読み、`sourceFiles`と`liveSource`を同じ作業directoryへ複製して公開C#を調整する。元Sampleを参照用に保ち、移植先のnamespaceとentry型を合わせる。APIの契約探索は既存の`shader catalog`、実行入口は既存Live manifestを使う。`ai-samples.json`／`ai-sample.json`はAI参照metadataであり、Live hostに渡すmanifestは各Sampleの`liveSource`である。

素材の品質所見と確認したRuntime／Targetを読んでから使う。previewの再生速度は実機FPSを表さない。新しい素材を追加するときは安定ID、Source、preview、調整点、確認範囲を登録し、機能確認と見た目の品質評価を分けて記録する。
