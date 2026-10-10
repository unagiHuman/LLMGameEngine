# 海岸泡の密度塊・年齢応答の制作進捗

2026-10-10、10.92。[参照画質の制作順](ocean-reference-appearance-plan.md)の第1工程を開始した。[制作契約](../spec/ocean-foam-appearance-v1.md)。今回は既存Tidal Coveの泡atlas・source・appearanceを公開C#から変更する。参考映像の白波、薄い水際の体積、3周期の完成判断は残る。

## 変更した内容

固定4-cellの白いedge網を、面を持つ不規則な密度と小孔のowned Data atlasへ交換した。freshの低いbreakupと輸送済み泡の強いage／split erosionを分け、同じ平均年齢から尾部→薄い残留応答を作る。物質座標をclockで貼り直さず、現在の同じmaterial readerの年齢を再利用する。新しい保存cohortやHistoryは加えない。

瞬間coverageはscreenの浅さ／傾斜の結果であり、保存birth maskではない。現在world高さと岸向きNormalの有界gateで、低く平らな浅水全体への白sheetを抑える。このgateは水深・接触・砕波の分類ではなく、Film域の全ての白板を解消する契約でもない。

保存sourceは符号付き岸方向flowの前進を優先し、引き波の係数を`.12`へ減らす。岸sourceの厚さ帯も狭める。`Signal.z`はflow速度で、height rateではない。production3.2／decay.55、packingとClear境界、同Sun／Sky／geometry ShadowのFoamRadiance、8cm出生shellと3.5cm尾部Geometry、Filmの支持は維持する。注入sourceを変えたため保存coverage・年齢の値は旧版と一致しない。

## Sourceと限定確認

[stage-v1](../artifacts/ocean-foam-appearance/stage-v1/freeze.json)は10.91の24game入力／16C#からAppearanceAssets・Pipeline・Moduleの3fileを変更した。engine Buildは行わず、[受理済み10.91 Product-v2](../artifacts/ocean-lod-filter/vulkan-build-receipt-v2.json)の19製品をhash完全一致で再利用した。全rootや後発VFX Sourceとの一致を主張しない。

[stage-v2](../artifacts/ocean-foam-appearance/stage-v2/freeze.json)はModule内の旧説明文字列を新しい泡政策へ修正した。全景はstage-v1、低いShoreはstage-v2を使う。両stageの描画Sourceは同じで、Moduleの差はInspect文字説明だけ。[Inspect-v1](../artifacts/ocean-foam-appearance/inspect-v1.json)／[Inspect-v2](../artifacts/ocean-foam-appearance/inspect-v2.json)はCPU compile・設定検査passed、Compose／Cookを実施しないscopeである。

[CPU-v2](../artifacts/ocean-foam-appearance/cpu-v2.json)は12passed。実C# atlasのData／Repeat／Linear／mip、seed、FTX2 cold全byte一致、末端mean、452 filtered periodic samples、寸法拒否を確認した。実制作のtyped IRを独立double oracleへ照合し、2665高さ・front条件の最大差`9.911039650090103e-8`、601年齢条件の最大差`1.1809735922518882e-7`、平坦fresh0・前面1／背面.18、単調1→.55を確認した。数値合格を画質、保存solver、全GPU field有限性の認証にしない。

初回[CPU-v1](../artifacts/ocean-foam-appearance/cpu-v1.json)はatlas7後、fixtureが意味付きuniformをCompute ABIへBuildして`COMPUTE_SHADER_PARAMETER`で失敗した。fixtureだけ公開Fragment ShaderProgram＋CPU evaluatorへ修正し、描画Source・oracle・許容差は変えていない。失敗原本を保持する。修正fixture Buildは警告0／error0。旧成功suite・旧GPU regressionは再実行していない。

## 全景の実表示と比較

[completion](../artifacts/ocean-foam-appearance/completion.json)は193項目の限定証拠照合verified。24選択game入力の最終workspace一致、19再利用製品のhash、stage間の単一診断文字列差、CPU／Inspect／両実run／Cook／回収を確認した。全workspace、並行VFX、全画質の認証へ読み替えない。

stage-v1、CoastSun／CoastalDay／CameraLod＋Grid＋SmoothCell／Spectral／Material＋Gradient／SunSky、Sharp＋Rendered／SurfaceMatched＋Baked／Reflection Temporal／PSF Low、Half Air／Balanced Cloud。[実run条件](../artifacts/ocean-foam-appearance/live-v1/run-conditions.json)／[Live](../artifacts/ocean-foam-appearance/live-v1/live.json)／[集計](../artifacts/ocean-foam-appearance/summary-v1/summary.json)。

| 対象 | 全景720の実測 |
|---|---:|
| producer／Swapchain | 1920×1080／1440×810 scaled FIFO |
| 実GPU／共有Present／Camera変更 | 720／720／719 |
| 通常画像readback／CPU画像転送 | 各0bytes |
| 作者Pass／History | 24／4、追加0 |
| Native／nodes／resourcesの最大 | 32／3256／8、既存上限維持 |
| native allocation | 859,699,984bytes、10.91と同量 |
| warmup・Capture frameを除くquery | 632 |
| GPU stage中央値／p95 | 20.008864／25.544704ms |
| Draw wall中央値／p95 | 23.88015／31.2452ms |
| 初回Present | 140.1297788秒 |

GPU stageは共有publication copy／Presentを含まない。Capture近傍、run長、並行CPU fixture作業の影響もあり、全景720と旧360の中央値差を泡の純費用へ読み替えない。安定60未達。全景のsummary184は証拠ファイル・Cook予算・回収を監査する件数で、CPU12と合算しない。選択した末尾Coast／caustics readbackだけfiniteを確認し、全frameの有限性とは区別する。

旧10.91の360frameと今回の先頭360frameを、同じ31〜359の非Capture302queryへ揃えた結果も保存した。run条件はframes／sourceDirectory以外同じで、旧GPUを再実行していない。GPUclock固定の連続pairではなく、並行CPU作業・Capture近傍を含む別runの費用観測である。

| 同sequence302 query | 旧10.91 | 新10.92の先頭360 |
|---|---:|---:|
| GPU stage中央値／p95 ms | 18.998432／20.008192 | 20.104672／48.248416 |
| Draw wall中央値／p95 ms | 22.4378／27.9276 | 24.2078／51.3982 |
| Water Signal中央値 ms | 1.916928 | 2.011136 |
| Coast中央値 ms | .231424 | .233472 |
| native bytes | 859,699,984 | 859,699,984 |

費用とp95は悪化を観測した。新appearanceのGPU増分だけをこの差から断定せず、ばらつきや安定60の改善として扱わない。全720集計のp95が小さいことを使って先頭の外れ値を消さない。

旧10.91を再実行せず、同sequenceの実PNGを使う。基準画像[旧360](../artifacts/ocean-lod-filter/live-v1/consumer/aureole-360.png)と[新360](../artifacts/ocean-foam-appearance/live-v1/consumer/aureole-360.png)はclock6秒・同Camera・Sun・露出・空・Geometry設定で、広い規則的網が減って不規則な白い部分へ変わった。新しい泡の残り方も変わるが、まだ大きく平たい筋がある。白波の自然な崩れやreference品質の合格とはしない。

[旧→新の比較](../artifacts/ocean-foam-appearance/comparison-v1/comparison.gif)は左10.91／右10.92、同sequence12〜360の実PNG30組、6秒／5fps。[6秒時点の比較PNG](../artifacts/ocean-foam-appearance/comparison-v1/comparison-sequence-360.png)と条件／入力hashを同folderへ保存した。原本を変更せず、表示用縮小だけを行った。色差や参照品質のmetricではない。

[全景の実録画](../artifacts/ocean-foam-appearance/summary-v1/preview.gif)は12秒のclock・5fps・実PNG60枚、frame補間なし。表示FPSや60fpsのちらつき検査ではない。

## 低い水際の確認

最終stage-v2、Shoreの低いCamera（初期eye1.12m）で[1080実GPU／共有Present](../artifacts/ocean-foam-appearance/shore-v1/live.json)／Camera1079変更、通常画像readback・CPU転送0、4History全世代1・各1081Framesを確認した。[条件](../artifacts/ocean-foam-appearance/shore-v1/run-conditions.json)／[summary214監査](../artifacts/ocean-foam-appearance/summary-shore-v1/summary.json)は全passed、producer／consumer／共有handleは正常回収した。mainの720と回収ownerや確認件数を単純加算しない。

[Shore実録画](../artifacts/ocean-foam-appearance/summary-shore-v1/preview.gif)は18秒のclock、5fpsの90実PNG、frame補間なし。6／12／18秒の実画像では網は減ったが、近景に大きい平らな白い部分と水膜の細い境界筋が残る。18秒録画が存在するだけで、3回の遡上・引き波の全完了判断や自然な砕波を認証しない。残留片の変化は見える一方、波頭から短い尾部へ崩れる立体的な輪郭は不足している。

Shoreの962 queryのGPU stage中央値20.420640ms／p95 23.707136ms、Draw中央値24.08885ms／p95 28.857ms、native859,699,984bytes、初回Present140.6351735秒。GPU stageは共有copy／Presentを含まず、Capture近傍の影響も残る。全景と視点が違うため速度pairにしない。追加Native／resourceはなく、全Cookの最大32／3256／8・24Pass／4Historyを維持した。安定60は未達。

## 再現と次の制作

workspaceの[`run.ps1`](../assets/showcase/tidal-cove/run.ps1)で新しい出力先を選び、`ProductDirectory=artifacts/ocean-lod-filter/build/product-live-v2`、`SourceDirectory=artifacts/ocean-foam-appearance/stage-v2/source`、`ShaderDirectory=artifacts/ocean-quality-q1/fixed-shaders/a`を明示する。その他の設定は上記run条件へ固定する。凍結wrapperを移動先から直接実行しない。

第1工程はatlas・発生・年齢応答の初回改修である。次は薄い水際の泡支持と局所厚み・Normal、Film筋と白板、波頭から短い尾部へ崩れる輪郭を仕上げる。完了判断を満たした後、空・雲の配置／積分帯／銀色の縁照明→太陽反射・広い光学応答→全景へ進む。一般砕波solver、複数cohort、choppy広域格子、参考品質、owned8MiB、初回Cook待ち、安定60、SDK／NativeAOT／他Targetは今回の完了に含めない。
