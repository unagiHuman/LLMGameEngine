# SSGIの遠景の帯を抑える受信面フィルター

2026-10-24。SSGIのscreen raw／filteredとGIなしの表示を分離して確認し、
斜めの床でView Z差の閾値によって縦方向tapが拒否され、横方向だけにぼける問題を特定した。
全解像度resolveでは半解像度代表pixelとの深度差だけで全tapが0になり、間接光が抜ける行も生じる。
画面外Probeを含むhybrid信号では、resolveで細い規則的な縞が目立っていた。
固定ray半径や影を原因と断定せず、フィルターだけを変更した。

公開契約は [scene-ssgi-surface-filter-v1](../spec/scene-ssgi-surface-filter-v1.md)。
`SurfacePlaneFiltering=true` で受信面からのworld距離を使う。
半解像度spatialと全解像度resolveの両方に適用し、旧既定・Plan・ray走査と既存予算を維持する。

## SDK前の比較

`artifacts/instant-game-ssgi-screen-20261024/` に今回の結果を保存。
`diagnosis-v2/` は旧版のscreen-only／GIなし、raw・alpha／filteredの分離表示。
`preflight/` は同じScene・8ray・Planのfilterだけを切り替えたCookと旧完全Planの同hash確認。

実Chrome／Intel Gen12LP・640×360で近景／遠景／mouseを確認。
各viewで旧／新のraw trace・Depth・normal／ID guideが完全一致。
画面外補完と時間再利用を切り、同じ0..31位相のunfiltered raw平均（coldの位相0も含む）を参照とし、
7×7全画素がfloor IDである領域だけで半解像度filtered GI信号のcold MSEと位相分散を比較した。
遠景の旧比はMSE **0.474637**、位相分散 **0.359123**、行平均残差power **0.356114**、平均energy **1.003861**。
この有限Scene・マスク・参照による値であり、一般的な不偏性や物理参照の誤差ではない。
画面外補完を戻した実画像でも遠景の規則的な横縞が解消された。

`quality-v2/report.json` は14条件passed／GPU0。先行`quality/` はfixtureがphase uniformを更新せず、
同じsignalを32回平均していたため失敗。fixtureだけ修正して対象比較を再実行し、失敗原本を保持。
`diagnosis/` の初回失敗は大きい配列をMath.maxの引数へ展開したため。reduceへ修正した。
新しい例のC#事前Compileは警告0／error0、Host31＋Scene173。

独立の解析平面oracleでも、同じfar Camera・y=0の遮蔽物なしの床に対し全tap拒否を再現。
640×360では27,379pixel中旧8,972／新0、1920×1080では246,400中旧4,688／新0、
奇数65×33では257中旧129／新0。guide法線は正確な+Yで、Sceneの物体／normal mapは含まない。
`plane-oracle/report.json` に条件と結果を保存した。

CoreCLR／Vulkanでも同じ32位相の比較を実行。1920×1080のfloor内側52,376pixelで、
旧比MSE **0.545652**、位相分散 **0.502419**、行残差 **0.433103**、平均energy **1.001164**。
低解像度256×144の449pixelでも方向は一致したが、energy比1.0623のため一般的なenergy保存を主張しない。
いずれもraw初期値は旧／新で同値、renderer終了後のGPU資源0。
このfocused native fixtureはCoreCLRであり、NativeAOT実ゲームの確認とは分ける。

Chromeの同じ640×360／近景、4warm＋12sampleのGPU中央値はspatial **0.393→0.459ms**、
resolve **0.918→1.245ms**、計測stage **21.823→21.561ms**。
法線復元の追加費用がある。clock／cache／背景負荷を固定しない短時間比較なので、全体の高速化とは扱わない。
timestamp範囲はWebGPU内のcommit Resolve／Presentを含み、compositor／displayは含まない。

## SDKと製品の確認

通常SDKの33profile／1,115payload・参照2,353fileへ接続した。
manifest SHA256は `2c0451395b83b779ba1b043882e21aed6212a7bfedc29c625ac7ade8d6c3a9c4`。
Sourceなしの正本は `artifacts/instant-game-ssgi-screen-20261024/consumer/consumer-runtime-ws7-cdafa921/S`。
同じ親のGに3ゲーム、Bに3製品、別の `accepted-source-audit/` に対応sourceを保持する。

- 個別の空NuGet／CLI cacheと空EM_CACHEから、CoreCLR／NativeAOT／実LLVM WASMを生成・Build。
  各 **Host31＋Scene173＝204条件**。C#9file／engine ProjectReference0、SDK DLL7参照。
  保存／8,192byte PCMを含むHost JSONは3形式で同byte。Scene数値の最大差0。
- 両Windowsは各180Present、renderer各456/456、presenter24/24・23/23、handle各9/9。
  補完15＋Mesh／Probe4条件、GI／Temporal／Motion・Hi-Z／区間skip・LOD、近遠／mouse移動を確認。
  通常画像readback0、不正GPU候補の拒否／同じRuntime内のHDR保持・候補資源0を確認。
- 実Chrome109＋Scene173条件。Intel Gen12LP／fallback false、880×424。
  別のCDP Input15条件で右drag・W/S・近遠、LOD途中weight0.296875／5段階、paused切替復帰。
  keys2／pointers2はブラウザー生成のisTrusted入力で、OS物理deviceの検査ではない。
  未処理例外0、終了GPU0／audio closed。
- 旧411template／SSGI payloadを同byteで維持。旧完全Planも同hash。
  3Runtime各34SPIR-V、最大862,968byteで既存1MiB内。追加buffer／pass0、64MiB numeric／Web256MiB枠を維持。
- Windows37PNG組中36同byte。`gpu-rejected.png` は戻り途中cameraの最大5e-6差がある既存撮影位置。
  4,243pixel／最大72階調差の原本を保持。固定条件26組の切替復帰は一致。
  独立した不正補完候補のHDR保持は各Runtime内で完全一致している。

完成ゲームの凍結near frame、phase0／reuse0設定、4warm＋12sampleのGPU中央値。
内部履歴は成功描画に伴ってcommitが進み得る。clock／背景負荷は固定しない。

| Runtime / GPU | extent | spatial | resolve | 計測stage |
|---|---|---:|---:|---:|
| CoreCLR / RTX4070 Laptop | 1920×1080 | 0.175ms | 0.578ms | 7.473ms |
| NativeAOT / 同GPU | 1920×1080 | 0.175ms | 0.575ms | 7.454ms |
| Chrome / Intel | 880×424 | 0.721ms | 1.966ms | 34.603ms |

Native stageはpresenterを含まず、Web stageはWebGPU Resolve／Presentを含むがcompositor／displayを含まない。
異なるGPU／extentの速度比や全frame 60FPSを示さない。

実画像：[近景](../artifacts/instant-game-ssgi-screen-20261024/accepted-browser/browser/003-offscreen-near-on.png)、
[遠景](../artifacts/instant-game-ssgi-screen-20261024/accepted-browser/browser/005-offscreen-far-on.png)、
[mouse移動後](../artifacts/instant-game-ssgi-screen-20261024/accepted-browser/browser/007-offscreen-mouse-on.png)。
[試遊](http://127.0.0.1:8841/) ／ [機械集計](../artifacts/instant-game-ssgi-screen-20261024/completion.json)。
起動は `eng/play-ssgi-surface-filter.ps1`。近遠button／右drag／WASD・QE、G／F／I／TでGI・補完・Probe・蓄積を操作できる。

専用中間物1,395,479,245byte＋専用Temp3,525,421,152byte、計 **4,920,900,397byte論理**を整理した。
最終SDK／G／B・source・結果／画像／失敗fixtureを保持し、以前のSDK export領域と試遊は維持。
shader footprintの初回集計はPowerShellのdictionaryへのMeasure-Objectで全体最大が0になったため、
各Runtimeの実測34file／862,968byteを使う数値列集計へ修正。該当する集計だけ再実行し、初回記録も保持した。

## 継続項目

少数rayの残る斑点、画面内発光面のsampling、frustum境界、薄い面や深度不連続でのguide品質、
大規模BVH／自動capture／変形・per-ray reactive、Cornell評価と全49カテゴリは継続。
写実画質／全frame 60FPSの正式受入ではない。
