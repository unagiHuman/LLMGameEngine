# N2 入れ子LOD・草の連続密度

2026-10-24の「次よろしく」で、[初回の植生](nature-vegetation-progress.md)に続き、距離による葉・草と影の切替を改善する。公開契約は[仕様](../spec/nature-vegetation-transition-v1.md)。

## 実装

- 元のcardから保持部分と詳細部分を重複なく抽出する`VegetationMeshBuilder.CardSubset`を追加。近距離は元の全cardの和、遠距離は同じ保持cardとなる。
- `VegetationCoverage.Mask`のUV固定rankと距離の1−smoothstepを同じSurfaceへ置く。明示masked casterの`surfaceObserver`は色・影とも主描画eyeを使う。Shader ABI・160byte instance・既存材質の生成sourceは保持する。
- 草の詳細22〜34m、樹木の詳細84〜108m。草の通常群48〜64m、安定IDの4分の1は74〜90mで消失する。CPUのinstance除去はfade終了＋高さ×0.6の水平半径の外側のみ。
- 元の63樹木／227草株を保持し、保持・詳細・幹の659instance／37共有Mesh・8Materialにする。N1の地形・接地歩行と全leaf/casterの共通風matrixは維持する。
- 新しい配布wrapper`new-nature-vegetation-transition-game.ps1`と、9C#の独立ゲームを同梱。既存の植生presetは保持する。

## 確認

Engine.Renderingの対象Buildは警告0・error0、事前CPU確認53条件成功。最終SDKは33profile／1160payload、manifest SHA256は`7564fa6bdc1157e6466d4b73603ad7e292b2c7f037bd13226c680d95f57ced45`。

Sourceなし・3空NuGet/CLI cache／空EM_CACHEからCoreCLR／NativeAOT／LLVM WASMを生成・Buildし、各84条件（Host31＋Scene53）、Host保存・PCMの結果同byteを確認。9game C#／Engine ProjectReference0／配布7DLL限定で、参照source2364fileのexport時snapshotを保持する。

両Windowsは各180Present・接地歩行61frame／patch越え・マウス視点移動、renderer422/422・presenter23/23・handle9/9を回収し、通常readback0。8組のPNGは全て同byte。固定raster camera／light projectionでobserver距離60→84→96→108→130→96mとすると、葉の画素数48946→48936→31622→19→0→31622、shadow496→496→320→0→0→320となり、戻しはID・影とも完全一致。108mで残る19画素も保守半径内の部分で、CPU除去を先行させない。

実Chrome／Intel gen-12lp・fallback falseは18＋Scene53条件を確認。1088×520（CSS1207×579から既存256MiB内へ縮小）、葉34030→34030→22058→31→0→22058、shadow297→297→161→0→0→161で単調減少と戻しの完全一致を確認。終了GPU0／audio closed、peak論理GPU151552336byte。

GPU queryはwarmup4・近遠各12sampleのproducer stage合計。Windowsの実GPUはRTX4070 Laptop／driverRaw2559803392。1920×1080の近／遠中央値はCore2.365728／2.202944ms、Native2.391232／2.648544ms。Chrome1088×520は13.893632／12.845056ms。Windows近景p95は約18.56／19.79ms、Chrome近／遠p95は20.05／21.50ms。異なるGPU／extentを速度比較せず、全frameやcompositorの60FPS認証へ換算しない。

実Chromeの独立trusted入力12条件も成功。右drag・W/Sでのpatch往復・Near/Far・自由移動Q/E・接地時のE拒否・保存復元・Pauseと終了を確認。browser-generatedのtrusted key7／pointer9で、OS物理deviceの試験とは区別する。

旧template／SSGI／N1／初回N2の451payloadは同byte。3製品のCook SPIR-Vは各36file・最大34016byteで1MiB枠を維持し、数値64MiB／Web256MiB／診断1回4MiBも維持する。

結果は`artifacts/instant-game-nature-vegetation-transition-20261024/completion.json`。Source-free SDK・9C#の3ゲーム・3製品は同rootの`consumer/consumer-runtime-ws7-57265d1e/S`、`G`、`B`に保持。不要中間物はタスク内1929758578byte＋消費側Temp3457229072byte、合計5386987650byte論理を整理した。集計器のOrderedDictionary合計0を修正し、元の対象別記録`cleanup.json`を保持して`cleanup-total.json`へ正しい合計を保存した。初回preflightのNuGet audit接続失敗logも保持する。

試遊は`pwsh -NoProfile -File eng/play-nature-vegetation-transition.ps1`、既定Webは`http://127.0.0.1:8847/`。右dragで視点、WASDで歩行、Nearで接地／Farで自由移動、Q/Eは自由移動時のみ。Windowsは`-Runtime CoreCLR`または`NativeAOT`、N/Fで近遠を切り替える。

## 制限と次

入れ子の非重複cardを徐々に減らす方式で、任意の異なるtopology間のcrossfadeではない。従来のscreen-space LOD crossfadeとmasked casterの組合せ禁止は維持する。

試作の交差card／全体shearであり、実樹木の形状・材質、両面葉の透過、coverage mip・subpixelちらつき、impostor、枝階層・風Motion／Temporal・batch最適化は継続する。全49カテゴリ、写実品質、全frame60FPSの正式認証ではない。

共有`artifacts/binary-sdk-export`のこの作業で生成した`942a22fbe31b480c84f853108966732b`／`57a34cb76b54447fa884b2e45a96af98`は、自動承認レビューが成果物消失リスクを理由に削除対象追加を拒否したため保持する。
