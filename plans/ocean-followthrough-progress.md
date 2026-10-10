# 泡尾部・水膜とCamera追従格子の制作進捗

2026-10-10、10.89。ユーザーの「その順で」に従い、[10.88](ocean-whitewater-refinement-progress.md)の泡尾部と破断→水膜・小型Spray→B4のCamera格子という順に制作した。[全体ロードマップ](ocean-brushup-roadmap.md)のB4〜B6全体を完成扱いにしない。

## 泡と水膜の変更

- 公開[現在Coastからの高さ・勾配reader](../spec/water-coast-material-relief-v1.md)を追加。輸送済みcoverageとmass-weighted mean ageから最大3.5cmの尾部を作り、同じ空間微分を実頂点・Normal・集光へ接続する。離散更新の現在状態であり、架空の連続時間rateを作らない。実Motionは前成功頂点を使う。
- 現在CoastをGeometryより先に制作し、contact／泡源は持上げ前の連続波面を維持する。既存8cmの瞬間白波と尾部の合計11.5cmをBoundsへ含める。地形atlasの登録は再利用する。
- [泡細部と小型Spray](../spec/ocean-foam-tail-and-spray-v1.md)。発生直後の強い穴を保持し、輸送済み泡には緩やかな破断・消散を使う。Reference atlasのRをconnected edgeへ変更し、固定周期の二段shearで直線を曲げた。patchを.9→.6m、代表cellを22.5→15cmへ縮小。Gのbubble ringsは保持し、clockによる模様の貼り直しを加えない。
- Reference Filmを`.2/.002/.06m`、白波・尾部のwet supportを`.2〜.4m`へ変更。同じGeometry／Color政策を使う。既存97格子を高解像度化した工程ではない。
- 同じCoastal Airへ8個の小さいanalytic ellipsoid chordを合成。同Opaque Depth、現在Coastのcoverage／age／clock、同Sun／Skyと一つの共通Shadowを使う。追加Pass／Buffer／History0、Air Nativeは実31、current Coast bindingを一つ共有する。固定水際支持点の現在層であり、砕波から放出された保存粒子ではない。

[独立Film解析](../artifacts/ocean-followthrough/film-sweep.json)は同じ局所平水面の1314ケース／41467点。高さRMS14.392→12.160mm、最大41.652→33.790mm、法線角RMS4.419→3.549度、最大12.638→10.276度。binary64の選択根拠であり、FFT／choppy／全時刻のGPU筋解消を証明しない。

## B4の初回単位

公開[CameraHeightfieldLatticeAuthoring](../spec/camera-heightfield-lattice-v1.md)から、有界の高さ矩形・Camera XZへのcell snap・前成功world地点のMotionを制作する。GeometryとMotionは既存1 NumericHistoryを共有し、新しく現れたstripはValid0。現在格子をworld座標で読む公開入口を集光へ接続し、固定receiver atlasにCamera移動のoffsetを混ぜない。

ゲーム側の明示`-GeometryGrid CameraHeightfield`はReference Surface／Spectral／Gridを要求し、Choppiness0を選ぶ。既定Fixedは従来のchoppy波面を保持する。高さだけの明示モードではguard済みworld restを直接使い、恒等の水平blendを省いてNativeを3本減らした。正J・rate・高さ／勾配guardは保持する。Geometry Native31／nodes1239／resources5、集光map31／988／5、Motion8／44／4。色の2HistoryはView scope、CoastとGeometryの数値Historyはworld stateを保持する。

これは97×97の一つの矩形で、ring・stitch・morph・密度LOD・choppy inverse mapping・floating originではない。FFT Repeat／Terrain Clamp／Foam Clearの固定領域も拡張しない。遠景clear海面のDepth／Motionとの完全接続は未実装。

## Source・製品と失敗原本

[Vulkan Build v1](../artifacts/ocean-followthrough/vulkan-build-receipt-v1.json)は受理済み231 Sourceを完全再利用し、上記公開helper2本を追加した233入力。Compile20.27秒／警告0／error0。Core／Rendering／Live等17製品は再利用、19 runtime製品を凍結した。全root Buildとは区別する。

[最終stage-v6](../artifacts/ocean-followthrough/stage-v6/freeze.json)は24game入力・16C#、10.88から変更9入力。初期19C#はLiveの最大16filesで拒否されたため、追加helperのbodyを既存CoastalRecipe／AirRecipe／AppearanceAssetsへ合体し、原本3fileはmanifest外に保持した。上限を変更していない。

stage-v2のfloatをstring診断へ代入したCompile失敗、stage-v3の地形atlas二重binding、Camera stage-v5のNative32拒否は保存した。前二者はgame修正、後者は上記恒等操作の省略で解決した。CPU InspectはCompile／構築のみで、Compose／Cook／GPUを含まない。

初回の30秒分[stage-v4 run](../artifacts/ocean-followthrough/recording-fixed-v4/live.json)は機能確認passedでも、実frame840に大きな直線networkが石畳のように見えたため、泡の制作品質を受理しなかった。固定warpと縮小を最終stage-v6へ追加した。数値passedを画像の完成へ置き換えない。

## 変更した契約の限定確認

- [Relief GPU-v2](../artifacts/ocean-followthrough/relief-gpu-v2/report.json)：30確認、CPU18内包。小さい合成fieldのbilinear商微分・clamp／Clear・age・clock、最大差1.119e-9。4不正候補の旧save／画面／revision保持と全回収。v1はfixtureのstate hash不一致でGPU前に失敗し、原本を保持した。
- [Lattice CPU](../artifacts/ocean-followthrough/lattice-cpu-v1.json)：26確認。配置／snap／clamp、旧三角補間との成分bit一致、cold／metadata拒否。GPU結果へ合算しない。
- [Lattice GPU-v3](../artifacts/ocean-followthrough/lattice-gpu-v3/report.json)：64×48／17格子の12確認。854画素の前成功三角とCamera oracle差最大4.47e-8、新strip138画素は全Invalid、全289頂点のworld高さ・勾配normalを確認。1History保持、owned cold復元、有限でもBounds外の候補は旧save／画面／revisionを保持し全回収。v2はfixture state hash不一致のGPU前失敗原本。
- [尾部の独立数式](../artifacts/ocean-followthrough/tail-relief-math-checks.json)、[network旧CPUモデル](../artifacts/ocean-foam-tail/network-policy-checks-v1.json)、[固定warpの3確認](../artifacts/ocean-foam-tail/network-policy-checks-v2.json)は別scope。doubleモデルと実C# byte／GPU samplerを同一視せず、旧14の再実行や件数合算はしていない。

旧成功suite、全root、SDK、NativeAOT、他Targetの検査は繰り返していない。

## 最終実表示と費用

同stage-v6／product-live-v1、Windows CoreCLR／GPU1、CoastSun＋青空CoastalDay、1080p producer／共有1440×810 scaled、通常画像readback／CPU画像転送0、24作者Pass／4History・Native32／nodes4096／resources8の既存上限を維持した。

| 実構成 | 固定格子の通常表示 | 明示CameraHeightfield |
|---|---:|---:|
| 実GPU／共有Present | 1800 | 480 |
| Camera変更 | 1799 | 479 |
| 進むclock | 30秒分、step1/60 | 24秒分、step.05 |
| 最終4History世代 | 全1 | 全1 |
| warm／Captureを除いたquery数 | 1622 | 440 |
| GPU stage中央値／p95 | 19.08096／21.042944ms | 19.044224／20.37232ms |
| Draw wall中央値／p95 | 22.96465／29.5447ms | 23.3074／43.442ms |
| native allocation | 859,699,664bytes | 859,699,856bytes |
| 初回Present | 113.544秒 | 113.165秒 |

[固定格子run](../artifacts/ocean-followthrough/recording-fixed-v6/live.json)／[273項目の集計](../artifacts/ocean-followthrough/recording-summary-fixed-v6/summary.json)、[Camera run](../artifacts/ocean-followthrough/recording-lattice-v6/live.json)／[131項目の集計](../artifacts/ocean-followthrough/recording-summary-lattice-v6/summary.json)はpassed、正常回収を確認。queryは共有publication copy／Presentを含まず、Capture近傍の影響は残る。構成・clock step・期間が異なり、両欄を厳密な速度pair比較にしない。安定60FPSは未達。

[30秒分の実録画](../artifacts/ocean-followthrough/recording-summary-fixed-v6/preview.gif)は150PNG、5fps／960×540、frame補間0。表示FPSを示すものではなく、3回の水際品質受入も未認証。小型Sprayの低解像度再構築／鮮明さ、自然な細部の破断、泡の輪郭と尾部の時系列品質は継続する。

末尾[固定泡field](../artifacts/ocean-followthrough/tensor-summary-fixed-v6/tensor-summary.json)／[Camera泡field](../artifacts/ocean-followthrough/tensor-summary-lattice-v6/tensor-summary.json)各131072 floatと、[固定map](../artifacts/ocean-followthrough/map-summary-fixed-v6.json)／[Camera map](../artifacts/ocean-followthrough/map-summary-lattice-v6.json)各65536 floatは全finite。Camera mapは有効11318点、最大残差5.98756cell。末尾tensorの確認を全frame有限性へ読み替えない。[completion](../artifacts/ocean-followthrough/completion.json)が今回の凍結Source・製品・実結果を照合する。並行workspaceの全Source一致は主張しない。

## 次の制作

B4のmulti-resolution rings→継ぎ目とmorph→遠景filter・Depth／Motionへ進む。height-only矩形から始め、choppy追従は別の明示契約で追加する。Filmの粗い三角筋、泡の規則的なmask、SSR／fallbackの変化は残っており、近景の密度と時間品質を同時に調整する。その後B5の連続水上／水中切替、B6の実crest放出・航跡・CPU浮力へ進む。参考品質、完全owned8MiB、初回準備待ち、安定60、SDK／Native／他Targetは残務。
