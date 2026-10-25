# SSGI 可変step階層走査の実装・受入

2026-10-23。固定stepと同じGI画素を保ち、空cellの16／8／4候補をまとめて飛ばす階層走査を実装した。配布SDKだけからCoreCLR／NativeAOT／LLVM WASMを生成・Buildし、両Windows表示・実Chrome・trusted入力まで確認した。GPU時間の結果は下表の単一workstationでの測定で、全device／全frame60FPSの認証ではない。

## 実装

公開APIは `ScreenGlobalIlluminationOptions.HierarchicalTraversal`、`TraceHierarchical`、`ScreenSpaceHierarchicalRay.Trace`。[公開契約](../spec/scene-ssgi-traversal-v1.md)を参照。新presetは `new-ssgi-traversal-game.ps1`。一般APIの既定falseを維持し、新presetでtrue・HiZLevel6を選ぶ。

- 6段階のfused Hi-Zを生成し、6／4／2をbinding。両端が有効投影・正のclip W・同じcell内にあり、端から1pixel以上離れた空cellの区間だけを飛ばす。占有cell／不確かな区間は元の格子へ降りる。
- 長い区間はmiddle、4候補はfineを先に使い、包含しなければcoarseへ戻る。coarseに収まらなければ細かいgridの候補も検査しない。区間あたり実fetchは最大1回。
- 最大17格子点の投影をray内で共有する。背景receiverの走査を抑止し、coarse hit後は残りを打ち切る。最初の交差bracketと再sampleするrefinementを維持し、元と同じ早いhitを使う。
- 既存Fold内の固定深度When木を使う。新IR命令・nested Fold・backend専用SSGI処理は追加しない。実graphは2419node／22native。4096node／32native等の上限を維持する。
- `ssgiTraversal=0/1/2` は固定格子参照／階層走査／診断統計。2のRGBAは各ray平均の空cell skip／leaf候補／実階層query／hit後省略。leaf数を実texture命令数とは扱わない。

数値bufferは1080pで44,235,360byte、うちHi-Z11,057,760byte。既存64MiBとWeb二世代transaction256MiBを維持する。Nativeの記録上の最大allocationは両形式458,448,992byte。これは数値buffer予算とは範囲が異なる。Chrome計測時は125,253,784論理byteで、timestamp診断buffer65,536byteを含む。通常画像readbackは0。

## 固定SDKとソースなしビルド

- SDK manifest SHA256: `707f14c5177d061f2bd67c92a9740d0b994d44fb54ab05d9b0fddc94f29403d7`。
- 33profile／1045payload／参照2331file。採用したSourceなしSDKは `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/instant-game-ssgi-traversal-20261023/consumer-v3/consumer-runtime-ws7-324385e5/S`。
- 同じ親directoryの `G/CoreCLR|NativeAOT|Wasm` と `B/...` を保持。
- 3個の独立した空NuGet／CLI cache、空EM_CACHEから生成・Build。各runtimeはgame9source・engine ProjectReference0・7DLLで、package供給はSDK内local feedのみ。全runtime各163条件＝Host31＋Scene132。
- Host検証JSON・checkpoint・8192byte PCMは同byte。Scene数値差0。ランダムowner GUIDは全単射対応で照合する。旧303templateと全SSGI preset payloadは同hash。旧single-frame／静止temporal graphも従来SHAを維持。
- engine source16fileは保存した `accepted-source-audit` と照合。配布先Sにはsrc／sourcesを置いていない。

受入記録は [completion.json](../artifacts/instant-game-ssgi-traversal-20261023/completion.json)、[consumer report](../artifacts/instant-game-ssgi-traversal-20261023/consumer-v3/runtime-report.json)、[SDK summary](../artifacts/instant-game-ssgi-traversal-20261023/sdk-summary.json)。独立生成は `eng/verify-ssgi-traversal-sdk.ps1` で再現できる。

## 画質・表示・入力

両Windows各180Present、Camera Core52／Native45・移動各16frame。近景・遠景・反対側回転・正射影・近平面の5Cameraで、固定参照と階層走査のraw GI／合成HDR／Depth／IDが全値一致。全6階層のmin／max／any／allもCPU reductionと一致した。通常SSGI10条件、temporal9条件、rigid Motion／局所reactive11条件、5段階LOD遷移と保存復元を確認。時間品質の16phase平均への二乗誤差比は0.197256、Motion CPU oracle最大誤差3.73e-9。

Native診断統計のpixel合計（各pixelは8ray平均）は、空cell省略5886、leaf5,013,612.5、階層query5605.5、hit後省略132773.5。全receiverでskip＋leaf＋early=16、背景は0、queryは0..7。区間skipが実際に実行されることを確認した。

rendererは両形式392/392、presenterはCore24/24・Native23/23、handleは各9/9で全回収。Core／Nativeの31PNG組中30組は同byte。補間途中のcamera復帰1組は2298pixel・最大8階調差を原本のまま保持。比較用の固定frameは両形式とも参照／階層PNGが同byte、Scene JSONも一致した。

実Chrome headlessはIntel Gen12LP・software fallback=false。81＋Scene132条件、928×448と奇数65×33、近遠・回転・奇数extentのGI／HDR／Depth一致と6階層CPU一致を確認。別profileのChrome DevTools Inputで、browser生成isTrustedイベントを通す11条件を確認した。右drag／WASD、近遠button、LOD境界の中間weight0.234375と5段階遷移、GI on/offの画素変化・復帰、蓄積切替、終了GPU0／AudioContext closedを含む。

CUA初期化は0x800705AAで失敗したため、OS物理マウス／keyboard deviceによる追加操作は未測定。DOM dispatchEventで代替していない。実Chromeの近景・遠景・mouse移動PNGは視認も行った。

## GPU時間

単位ms、中央値。各mode4warmup＋12sample。同じframe・解像度・phase0・reuse0を固定し、階層生成費用は参照modeにも含める。Windowsは実Present producer timestampのordinal144..155／160..171、Chromeは同じfrozen frameのWebGPU timestamp。NativeとChromeは別device・別cameraで、相互の速度比較には使わない。

|Runtime／device／解像度|固定参照stage|階層stage|中央値短縮|GI traceのみ 参照 → 階層|
|---|---:|---:|---:|---:|
|CoreCLR／RTX 4070 Laptop／1920×1080|8.626|4.542|47.3%|4.293 → 1.322|
|NativeAOT／RTX 4070 Laptop／1920×1080|10.320|5.481|46.9%|5.143 → 1.647|
|Chrome／Intel Gen12LP／928×448|29.688|28.705|3.3%|17.891 → 14.156|

stageにはgeometry／shadow／guide／lighting／donor／6階層／filter／temporal／合成等を含む。Nativeのpresenter／compositor、ChromeのCPU prepare／queue gap／query resolve等は範囲外。Chrome all-stageにはcommit Resolve／Present等の計測spanも含み、legacy-stageと全sample・pass別集計も保存した。CPU wallとGPU stageは加算しない。

固定frameのp95はCore 9.429→8.547、Native 13.933→5.589、Chrome 32.309→30.474ms。特にChromeの総stage差は小さく、長時間／他deviceでの安定した改善率は未認証。background applicationのGPU負荷も完全には制御していない。

通常移動列（先頭10と比較32frameを除外）のstage中央値はCore 9.139／Native 5.954ms、CPU wall中央値は12.409／7.014ms。近景・中景・遠景・mouse移動の個別Present値も保存。旧選択level gateの15.110／17.535ms・Chrome41.353msは別runの履歴値で、今回の制御比較と混同しない。

[全sample／pass／容量／scope](../artifacts/instant-game-ssgi-traversal-20261023/performance.json)。集計入口は `eng/verify-ssgi-traversal-performance.cjs`。

## 修正と整理

試作v1の診断capture API timing0は実測として使えず、最終比較は実Present記録へ変更した。v3はshader1,080,476byteで既存1MiB上限に拒否された。各区間の階層選択を2候補へ絞り、最終shader936,640byteでCook。上限・画質baselineは変更していない。失敗SPIR-V／IR／生成source・候補Ray source／manifest・ログを `failures` 等へ保存した。

専用SDK候補、重複consumer、game obj／bin／Cook作業用、検証用profileとexport stageのみ整理。論理13909354074byte（workspace 6008657858＋所有Temp 7900696216）を削除した。Temp移送のcopy後deleteを含み、物理空き容量の増加量ではない。採用S/G/B、参照source、GPU raw log・画像・必要な失敗原本、既存の試遊製品は保持。[cleanup記録](../artifacts/instant-game-ssgi-traversal-20261023/cleanup.json)。

## 起動と次の範囲

```powershell
pwsh -NoProfile -File eng/play-ssgi-traversal.ps1
# Windows版は -Runtime CoreCLR または -Runtime NativeAOT
```

Web試遊は http://127.0.0.1:8818/ 。右dragで視点、WASD移動、近景／遠景・SSGI・蓄積・LOD遷移buttonを利用する。

今回のskipは厳密な空cell範囲。占有cellの深度区間を使う可変距離、画面外補完、変形とper-ray reactive、Cornell評価拡充、全frame費用／60FPS・49カテゴリの残務は継続する。
