2026-10-15：[world流送場から生成する沿岸泡](../../plans/tidal-foam-eulerian-progress.md)／[実装契約](../../spec/tidal-foam-temporal-quality-v1.md)。固定成熟sheetの前線再配置を外し、標準C#で密度C・体積M・年齢momentと速度をGPU保持／流送し、現在場から局所Geometryを生成。v16は前線速度式を撤去し、保存速度の移流＋水面勾配の圧力＋指数摩擦へ変更。atlas上半(C,M,ageM,clock)／下半(seatY,depth,uX,uZ)、1History、6tile各64,512V／193,536I。共通の連続Hから高さ・Normal・透過を作り、浅水適用域と局所fanの反転を検査。限定Vulkan Build1／7.825秒・21runtime再利用。近遠の連続実映像・GPU数値・回収は専用進捗へ。広い白板／粗い孔縁・細片と全水際の見た目は未達、画質・自然な時間品質／60FPSは未受理。原本・不採用v1〜v15・保存点を保持。以下は履歴。

# AI向けの制作サンプル素材

[ai-samples.json](ai-samples.json)は、AIが目的に合うSourceと実画面を探すための索引。各Sampleの`ai-sample.json`に、Live入口、複製するC#、調整点、対応環境、品質上の残りを記録する。JSON内のpathはそれぞれのmetadataファイルのdirectoryから解決する。

preview GIFはローカルのみのLLM解析用で、リポジトリには含まれない。必要時に生成し、解析後は削除してよい。記録されたパスや録画情報は参照用で、ファイルの存在を保証しない。

この索引はrepository内のAI参照素材。現在のSDK exporterは`assets/showcase`を同梱しないため、SDK配布への登録は別工程となる。

| 素材 | 用途 | 参照 |
| --- | --- | --- |
| `material.venison-soft-cut` | 鹿肉の色・筋繊維・湿った艶、別の切断面画像、変形する肉片に追従する材料UV | [metadata](soft-meat-appearance/ai-sample.json)・[制作ガイドとPrompt](soft-meat-appearance/README.md)・[実録画](soft-meat-appearance/softer-preview.gif) |
| `vfx.campfire-volume-flow` | 夜の森の焚き火、立て薪と体積炎／細い補助層、炭床と石囲い、煙の横流れと巻き込み・火の粉・暖色光・Heat／Bloom | [metadata](vfx-fire-lab/ai-sample.json)・[制作ガイド](vfx-fire-lab/README.md)・[実録画](vfx-fire-lab/preview.gif) |

| `ocean.sunset-open-water` | 外洋の夕景、実GPU FFT波、青緑の海、金色の反射、近景・遠景と18秒のカメラ移動 | [metadata](sunset-ocean/ai-sample.json)・[制作ガイド](sunset-ocean/README.md)・[実録画](sunset-ocean/preview.gif) |
| `vfx.campfire-volume-flow` | 夜の森の焚き火、立て薪と体積炎／細い補助層、炭床と石囲い、煙・火の粉・暖色光・Heat／Bloom | [metadata](vfx-fire-lab/ai-sample.json)・[制作ガイド](vfx-fire-lab/README.md)・[実録画](vfx-fire-lab/preview.gif) |
| `vfx.magic-birth-path` | 二次曲線を飛ぶ芯、出生位置へ残る青紫の残光、時刻指定の着弾火花、青PointLight／Bloom | [metadata](vfx-magic-lab/ai-sample.json)・[制作ガイド](vfx-magic-lab/README.md)・[実録画](vfx-magic-lab/preview.gif) |
| `vfx.twin-ribbon-trails` | 台座を旋回する二本の連結帯、白い芯とcyan／violetの縁、先細りの尾、発光先端・火花・Bloom | [metadata](vfx-trail-lab/ai-sample.json)・[制作ガイド](vfx-trail-lab/README.md)・[実録画](vfx-trail-lab/preview.gif) |
| `render.point-lines` | 任意の動的点列、変幅とHDR色、丸い角と端、local変換した閉ループ、LineRenderer相当の公開engine helper | [metadata](line-renderer-lab/ai-sample.json)・[制作ガイド](line-renderer-lab/README.md)・[実録画](line-renderer-lab/preview.gif) |
| `vfx.lightning-strike` | 下降するleader、白い芯と青いhalo、6枝、二回の再放電、接地arc・ring、ballistic火花、同期する周辺光・Bloom | [metadata](lightning-lab/ai-sample.json)・[制作ガイド](lightning-lab/README.md)・[実録画](lightning-lab/preview.gif) |
| `vfx.sword-slash-combo` | 剣と同期する3連撃の三日月、白い刃線と青紫の内側、先細りの尾、短い火花・周辺光・Bloom | [metadata](vfx-slash-lab/ai-sample.json)・[制作ガイド](vfx-slash-lab/README.md)・[実録画](vfx-slash-lab/preview.gif) |
| `vfx.impact-sparks` | 飛来する弾、短い閃光、暖色／青白い方向付き火花、薄い衝撃ring・周辺光・Bloom | [metadata](vfx-impact-lab/ai-sample.json)・[制作ガイド](vfx-impact-lab/README.md)・[実録画](vfx-impact-lab/preview.gif) |
| `vfx.explosion-fireball-smoke` | 白い点火、膨らむ体積火球、立ち上がる煙、暖色の火の粉、地表衝撃波・周辺光・Bloom | [metadata](vfx-explosion-lab/ai-sample.json)・[制作ガイド](vfx-explosion-lab/README.md)・[実録画](vfx-explosion-lab/preview.gif) |

AIはまずSampleの用途と、ローカルにある場合はpreviewを読み、`sourceFiles`と`liveSource`を同じ作業directoryへ複製して公開C#を調整する。元Sampleを参照用に保ち、移植先のnamespaceとentry型を合わせる。APIの契約探索は既存の`shader catalog`、実行入口は既存Live manifestを使う。`ai-samples.json`／`ai-sample.json`はAI参照metadataであり、Live hostに渡すmanifestは各Sampleの`liveSource`である。

素材の品質所見と確認したRuntime／Targetを読んでから使う。previewの再生速度は実機FPSを表さない。新しい素材を追加するときは安定ID、Source、preview、調整点、確認範囲を登録し、機能確認と見た目の品質評価を分けて記録する。
