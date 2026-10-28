# N2 樹木の形状・葉の質感

最新の不規則な層・葉房・樹皮の修正は[下記v3節](#v3-修正工程2026-10-25)を参照する。以下のv1／v2結果は当時の記録。

2026-10-25。[樹木の作業指示書](nature-tree-quality-workorder.md)、元の草指示書とv2〜v4・性能指示書、AGENTS.mdに従う工程。
証拠rootは`artifacts/instant-game-nature-tree-quality-20261025/`。最終採用は9層・保持5枝／詳細2枝、作者Meshの固定格子化を含む版。
主要経路の通常確認を完了した。Chrome近景は+10.80%、遠景は+15.33%で目安を0.33ポイント超える。層の量感を残す判断と超過を記録し、写実品質・安定60FPSは受理しない。
commit・push・branch切替・既存変更のrevertは行っていない。

## 1. 変更と保持したもの

[作者契約v1](../spec/nature-tree-quality-v1.md)。新Sample `assets/showcase/nature-tree-quality/`に、9層の放射状枝・垂れる葉房・10角の先細り幹を追加した。
保持45房＋梢273三角形、詳細18房108三角形、幹100三角形。3つのseed prototypeと色差を持つ。
初回9層版の総643から481三角形／木へ減らした。枝幅は1.1倍で房の空きを補う。
Positionは単位高さの1/8192格子、Normalは1/4096方向格子をdouble正規化して焼き付ける。
針葉は整数hash／整数線分による128×128 Data Textureとし、旧sinの周期穴を使わない。
距離mip0〜3のalpha閾値を元の面積へ補正し、色とmasked影は同じTexture・UV・主observer・風matrixを使う。
枝先の新芽色、内側の暗さ、房の明暗、樹皮の縦方向の色差を加えた。

新しいEngine能力・ABIは追加していない。Population v6／Scene9／Web13／package2、草の18432候補・近32／遠20→12刃、区域・地表・LOD・材質・風、近景8刃の12〜18m影fade／遠景caster除外・可視bit再利用は維持した。
樹木63個体のseed配置・ID・root・高さ・yawと根元固定affine風も同じ。草proxyの形状・根元反復は優先度Dとして保留した。

## 2. 制作・実写比較

`matched-a2`の初回画像では、板の交差と白い短い破線は減ったが、枝が薄い水平の傘に見えた。
枝ごとの高さをばらし、垂れる2三角形の葉房を追加した`matched-b`で厚みを回復した。
費用確認後の7層・保持5枝／詳細2枝は`matched-7x5-tuning`の7m画像で幹の露出と層間の空きが目立ったため不採用。
最終は9層を保って枝数を削り、固定格子化した`matched-tuned`。初回・不採用の画像、Source・製品・計測は保持する。

実写は[Yale Nature WalkのNorway Spruce](https://naturewalk.yale.edu/trees/pinaceae/picea-abies/norway-spruce-148)の全体写真を今回取得・閲覧した。
保存先は証拠rootの`reference-yale-spruce.jpg`。出典の写真は比較資料のみで、ゲーム素材へコピーしていない。
写真には放射状の枝、枝先の上がり、下がる小枝・葉の房、層内の厚み、幹が部分的に隠れる重なりがある。
今回の形状は層と奥行きを回復したが、水平段の規則性、尖ったcardの縁と細かな穴、幹の単純さは残る。
個別針葉・枝階層の実形状、樹皮Normal、透過・森林GIや自然な風は再現していない。写実品質は制作中・未受理。

## 3. 同条件の画像

CoreCLR／RTX4070 Laptop、1920×1080、Tick0、同じ地形・照明／露出1・色処理、Historyなし。
比較は旧性能工程の最終版と新Sampleを同一プロセスで描画し、元画像を縮小せず左右へ並べる。
近・中・遠・短い横移動に加え、同じ個体28の幹から水平7mの正面・真横を撮る。
Camera座標、yaw／pitch、個体のrootと回収は各撮影の`conditions.json`へ保存する。

| 条件 | 左：性能工程最終版／右：今回 |
|---|---|
| 近景 | [comparison-tuned-near.png](../artifacts/instant-game-nature-tree-quality-20261025/comparison-tuned-near.png) |
| 中景 | [comparison-tuned-middle.png](../artifacts/instant-game-nature-tree-quality-20261025/comparison-tuned-middle.png) |
| 遠景 | [comparison-tuned-far.png](../artifacts/instant-game-nature-tree-quality-20261025/comparison-tuned-far.png) |
| 短い横移動の終点 | [comparison-tuned-window-move.png](../artifacts/instant-game-nature-tree-quality-20261025/comparison-tuned-window-move.png) |
| 幹から7m・正面 | [comparison-tuned-tree-close.png](../artifacts/instant-game-nature-tree-quality-20261025/comparison-tuned-tree-close.png) |
| 幹から7m・真横 | [comparison-tuned-tree-side.png](../artifacts/instant-game-nature-tree-quality-20261025/comparison-tuned-tree-side.png) |

最終元画像は`matched-tuned/{baseline,current}/`。横移動と風は各24Presentの連続経路でも実行した。
始点・終点の静止画と短い実行の確認であり、毎frameの動画やsubpixel時間品質の認証ではない。
最終6組を目視確認した。板の交差と周期的な短い破線が減り、横からも枝の層と奥行き、葉房の上下の明暗が見える。
草の面と乾いた斜面は維持した。近景の尖ったcard端・不規則な小穴、樹皮の単純さ、層・個体の反復は残る。

## 4. SDK・通常確認

最終SDKは`sdk-tuned/`、Source-free製品は`consumer-tuned/runtime-report.json`。
CoreCLR／NativeAOT／WASMをRuntime別3空NuGet／CLI cache・空EM_CACHEから生成・Buildし、各Host31＋Scene108＝139条件成功。Buildは警告0・error0。
9 game C#／Engine ProjectReference0・配布7 DLL限定。Host保存／PCM結果は同byte、WASMのScene比較も差0。
SDK33profile／1282payloadは`eng/export-nature-tree-quality-sdk.ps1`で性能工程の確定SDKへ作者preset15fileだけを追加したもの。
旧1267 payload・参照engine Sourceを同byteで保持する。
通常SDK buildも実行した`sdk-a/`では、Source変更なしでも出力path等によるDLL／PDB差が生じたため、今回の配布・A/Bには使わない。
新しいC#の正本は追加presetの`tools/nature-tree-quality/`。SDKの参照sourcesの計画・AGENTSは元SDK時点であり、本報告とは時点が異なる。

両Windowsともrenderer544/544・presenter23/23・handle9/9、通常画像readback0。
全18432rootの独立CPU一致、移動重なり24320root一致、8リストの安定compaction／引数、選別あり／なしColor・Depth・ID・影一致、風のみの変化と不正候補の旧画像保持を維持した。
樹木単体のcutoutは1661texelの穴、1307texelの被覆、風で1461texelの影変化。
距離60/84/96/108/130/96の詳細枝は色39037/38172/23633/131/0/23633pixel、影759/745/499/1/0/499texel。
単調fade・96mへ戻した色ID／影完全一致を旧fixtureのまま確認した。
両Windowsの12PNG組は全て同byte。全Mesh hash・数値も一致し、owner GUIDは202instanceに対する全単射で照合した（`tuned-authoring-comparison.json`）。
実Chrome／Intel gen-12lp・fallback falseは23描画＋Scene108条件成功。trusted canvas／Space／Verify／Dispose、近遠・歩行／視点・保存復元・風・選別・拒否保持を確認し、終了GPU0／audio closed。
CDPのbrowser-generated trusted経路で、OS物理deviceは今回の通常確認外。
Shader1MiB／数値64MiB／Web transaction256MiB・診断1回4MiBを維持。配置buffer24,200,488byte／384byte parameterは不変、Web peak論理GPU147,774,868byte。
全旧suite・clone／CI・他OS／GPU・長期／全frame性能は通常確認の範囲外で省略した。草の配置／compaction本体は変更しておらず、旧5境界suiteの成功を再実行・合算していない。

## 5. GPU時間・費用の判断

同一Chromeプロセス、Intel gen-12lp・880×424・fallback false、同じ近遠camera／VP、Tick0、照明・露出・色処理／Historyなし、各製品の初期化後10秒待機、各warmup4／12sample。
`eng/measure-nature-grass-performance.ps1 -BaselineReport <性能工程> -PreviousReport <初回9層> -CurrentReport <最終版>`で3製品を逐次測った。
siteの差は`main.mjs`の固定時計・待機・計測入口だけで、Engine／game／WASM／WGSLの同byteを`paired-tuned/provenance.json`に記録した。
全sample・pass別中央値／p95は`paired-tuned/timing.json`。物理GPU clock・温度／電力と背景負荷は未固定。

| 同一Chrome processの製品 | 近景 中央値／p95 ms | 遠景 中央値／p95 ms |
|---|---:|---:|
| 性能工程最終版・Population v6 | 11.534／14.877 | 9.830／9.896 |
| 樹木初回9層・保持7枝／詳細3枝 | 13.304／13.566 | 11.928／12.059 |
| 最終9層・保持5枝／詳細2枝・固定格子 | **12.780／12.911** | **11.338／11.403** |

性能工程最終版に対し近景+10.80%、遠景+15.33%。遠景は+15%の目安を0.33ポイント（0.032768ms）超える。
層数と枝数を比較した結果、7層は近景の量感が後退したため採らず、9層を保って枝数を削る版を採用した。
目標を緩和して合格扱いにせず、遠景の僅かな超過を残す。成功を探す再測定は行っていない。

| pass中央値 ms（近／遠） | 性能工程最終版 | 初回9層 | 最終版 |
|---|---:|---:|---:|
| grass-placement | .131／.131 | .131／.131 | .131／.131 |
| grass-compaction | 1.245／1.311 | 1.245／1.245 | 1.245／1.245 |
| shadow | 1.573／1.638 | 3.015／3.080 | 2.621／2.687 |
| common-gbuffer | 4.063／2.425 | 4.456／3.080 | 4.260／2.884 |
| lighting | 2.818／2.753 | 2.818／2.753 | 2.818／2.753 |
| sky | .524／.524 | .524／.524 | .524／.524 |
| tone | .197／.197 | .197／.197 | .197／.197 |
| validate:resource-batch | .655／.655 | .655／.655 | .721／.721 |
| current-device-depth | .066／.066 | .066／.066 | .066／.066 |
| commit-resolve | .131／.131 | .131／.131 | .131／.131 |
| present | .066／.066 | .066／.066 | .066／.066 |
| history-copies | 0／0 | 0／0 | 0／0 |

中央値の合計とstage合計の中央値は一致するとは限らない。
初回の`paired-final`は性能版11.534／9.765→樹木13.304／11.993ms（+15.34／22.82%）で、影passの増加が主因だった。
7層の`paired-stage-7x5`では同processの初回9層に対しshadow近3.080→2.294／遠3.080→2.556msへ減ったが、層の空きが大きい画像のため不採用。
そのrunの性能版は13.828／11.731msと共通passも高く、別runの低い値への置換や9層版との異なるprocessの直接速度比には使わない。

最終版の同process補助条件はCPU検証直後13.959／12.321、追加10秒後13.238／12.321ms。
通常Chrome検証は19.071／16.843ms（p95 20.644／18.022）。通常値と固定A/Bを混ぜず、clock／負荷条件の未確定を保持する。

Windowsの同一CoreCLR process・RTX4070 Laptop／1920×1080、Tick0・同じ近遠camera・初期化後10秒待機・warmup4／12sampleは`native-pair-tuned/`。

| 同一CoreCLR process | 近景 中央値／p95 ms | 遠景 中央値／p95 ms |
|---|---:|---:|
| 性能工程最終版 | 3.390／28.501 | 3.044／3.202 |
| 最終版 | 3.421／3.655 | 3.102／3.299 |

通常self-test内のNativeAOTは近3.233／遠3.099ms、p95近31.380／遠3.335ms。CoreCLRは3.972／3.290ms、p95 4.459／4.353ms。
性能工程のNativeAOT通常3.176／2.833msとは別processで、同条件の速度比へしない。
初回9層のWindows A/Bでは新版近景p95 34.124ms、最終A/Bでは旧性能版p95 28.501ms、最終NativeAOT通常でも31.380msの外れ値を観測した。
初回の遅いframeはgeometry6.633・lighting6.249msに加え、変更していないsky5.477・tone5.050・scale5.343msも同時に高かった。
樹木の費用とは別の負荷／clock条件の影響が疑われるが原因は未確定。外れ値を隠さず、安定60FPS・全frame品質を認証しない。

## 6. 失敗原本・整理・残務・入口

初回Python起動、Python3.9の補助スクリプト引数、診断probeの反射JSON／AOT拒否、深い相対HintPathでの事前game Build失敗、診断package pathの誤り、実行中probe製品への上書きBuild拒否を保持した。
正しい短いSDK consumer／新しい診断製品へ切り替え、反射JSONはUtf8JsonWriterへ直した。検証閾値や予算を緩めていない。

最初の配布CoreCLRは新しいmip面積検査で失敗した（`consumer-final/`）。2値alphaの平均には同じ128/255等が多数並び、quantile境界の同値群が一括採用される。
整数hashで針葉内部のalphaを224〜255へばらし、元のmip0の二値被覆を変えずにplateauを解消した。
独立した`inspect-atlas.py`の再現ではmip1が基準29.83%に対して旧37.21%、修正後30.44%。修正後はCPU108条件が通った。絶対4ポイントの許容値は変更していない。
新しいmip値を持つ製品だけを再Buildして確認を継続した。旧失敗SDK／Source／logは保持する。
再開時の空Windows証拠dirへの上書き拒否も保持し、専用Temp作成前に出力dirを検査するよう新検証scriptを修正した。

初回のCoreCLR／NativeAOTの12PNG組は129〜634pixel、最大130階調の差で追加の同byte照合に失敗した（`windows-pixel-comparison.json`）。
作者Sceneの数値差は最大1e-7で、新しいMeshのhashも異なっていた。Positionの1/8192格子・Normal方向の1/4096格子とdouble正規化を作者Meshの最後へ追加した。
修正後の全Mesh hash・数値差0、12PNG組同byteは元の厳密比較で成功し、検証側の許容値は変更していない。
owner GUIDの202件は同一suffixを持つ全単射で検査し、描画資産の差と混同していない。
Chrome helperへの最初の引数が写像済みruntime-reportだったことによるbinding拒否も保持し、原本report.jsonへ修正した。成功済みの画像・Windows A/Bは再実行せず、未完了のChromeだけを再開した。

今回だけのSDK Tempと停止済み隔離Chrome profileを所有marker・絶対path・process参照で確認して整理し、論理**9,514,292,120byte**を回収した（`cleanup-summary.json`）。
各RuntimeのSource-free製品／SDK pinと生成Sourceを保存してからTempを回収し、全失敗・不採用Source／製品／log・生query・比較PNGを保持した。既存run・他worktree・既存未コミット変更は整理対象にしていない。

Hi-Zの遮蔽率・実装費は未測定。今回増えた主費用はcameraと独立した影であり、camera Hi-Zがそのまま削れる量だとは仮定しない。light側の保守性と段別の実費を測って採否を決める。
樹木の層の規則性・card端、細かい穴とsubpixel時間品質、枝階層の風／Motion／Temporal、物理的な両面透過、草proxy／根元反復、impostor、Hi-Z／streaming、N3以後／49カテゴリ、写実品質・全frame60FPSを残す。
試遊入口は`pwsh -NoProfile -File eng/play-nature-tree-quality.ps1`（Web8891）、Windowsは`-Runtime CoreCLR`／`NativeAOT`。
最終の`consumer-tuned/report.json`へpinし、原本と保存済みruntime-reportの結び付き・SDK hashを確認してから起動する。
公開SDKからの生成は`new-nature-tree-quality-game.ps1`。AGENTS.md冒頭と自然環境ロードマップのN2行・§6を今回の結果へ更新した。


## v2 修正工程（2026-10-25）

[v2作業指示書](nature-tree-quality-workorder-v2.md)、元の樹木・草指示書とAGENTS.mdに従い、作者Sampleのv2を追加した。
証拠rootは`artifacts/instant-game-nature-tree-quality-v2-20261025/`。最終SDK／製品は`sdk-stable`／`consumer-stable/runtime-report.json`。
主要経路の通常確認を完了した。写実品質・安定60FPSは制作中・未受理。commit・push・branch切替・既存変更のrevertは行っていない。

### 変更と互換

[作者契約v2](../spec/nature-tree-quality-v2.md)。新Sampleは`assets/showcase/nature-tree-quality-v2/`。
9層・保持5房／詳細1房にし、保持房の半幅を枝長.60〜.72、垂れ面を内側40%から始めて層を重ねた。
保持273＋詳細54＋幹100＝427三角形／木（v1は481）。木63個体、3 seed prototype／色、幹10角、根元固定風、固定格子・Normal正準化を維持する。
128針葉Textureの被覆は29.834→40.173%。24組の枝・12対の針葉、整数補間noiseの空隙と縁の欠けを使う。
深い青緑へ配色し、UVの枝内位置・層番号・垂れ面の法線から内側／下側を暗くする。新芽は小さな先端アクセント、Emissionは.12→.065。
UVのUに層番号を格納し、Textureとcoverageの前に復号する作者の形式で、頂点ABIは変えない。

旧Sample84fileとv1 SDKの1282payloadは同byte。SDKは33profile／1297payloadで、新preset15fileのみを追加した。
Engine DLL・Source、Population v6／Scene9／Web13／package2、草18432候補・近32／遠20→12刃、区域・地表・材質・風を保持する。
近景8刃の12〜18m影fade／遠景caster除外・compaction、shader1MiB／数値64MiB／Web256MiB／診断1回4MiBの上限も保持する。

### 近景・遠景・移動の制作判断

CoreCLR／RTX4070 Laptop、1920×1080、Tick0・Historyなし、同じ地形／照明・露出1・色処理・FOV60度。
`matched-refined/{baseline,previous,current}/`の元PNGを縮小せず3列へ並べた。順は草性能最終版／樹木v1／今回。

- `comparison-near.png`、`comparison-middle.png`、`comparison-far.png`
- `comparison-window-move.png`、`comparison-tree-close.png`、`comparison-tree-side.png`
- 短い移動と風の実Captureは`matched-refined/current/move-{00,06,12,18}.png`。各版24Present・全回収。静止画列を実測FPSや時間品質の認証としない。

幹から水平7mの正面（高さ+2m）・真横（高さ+3m）はv1と同じカメラ。木の量感が増し、幹が連続して露出する状態と草地へ同化する黄緑を弱めた。
同じ近接木の正面の樹冠／幹pixelは、baseline: 231139／11794、previous: 180952／9649、current: 232122／4569。
これは同じ画角での補助指標で、写実品質の機械採点ではない。
保存済みYale Nature Walkのトウヒ写真を再閲覧し、`reference-yale-spruce.jpg`へ同byteで保存した。出典はv1節のURL。写真は比較用でゲーム素材には使わない。
実写より枝の層が規則的で、近景のcard面・尖った端、下側の暗い塊、房内の小穴と樹皮の単純さが残る。個別針葉／枝階層・物理的な透過は未再現。

遠景の薄さはv1の約30%のTexture被覆・保持房の小ささ・詳細18房の消失が重なることによる。
v1もmip面積検査は通過しており、alpha保存の単独不具合とは断定しない。今回の保持房は広く重なり、消える詳細を9房へ減らす。
保持房はmip0〜3の元面積を維持する。詳細房だけmip1へ約36.4mまでに収束させ、84〜108mではordered coverageだけを変える。
通常の移動後カメラで、60／84／96／108／130／96mの色・影が単調fadeと復帰一致を満たした。`windows-stable/{CoreCLR,NativeAOT}/transition.json`と実Chrome原本を参照する。
詳細房の鋭いsubpixel輪郭とFOV／風の時間品質は別途残す。

### 確認結果と省略

Sourceなし・別々の空package／CLI cache・空EM_CACHEでCoreCLR／NativeAOT／実WASMを生成・Buildし、各139条件（Host31＋Scene108）を確認した。
対象Buildは警告0・error0。試遊入口の3Runtime製品・SDK pinの解決も`play-entry-check.json`で確認した。
9game source／engine ProjectReference0／7参照DLL、Host保存・PCM同byte、既存の全root参照と境界・最大風bounds、mipの絶対4ポイント未満の検査を保持する。
全rootはv1の参照結果とも同一。`audit.json`、`consumer-stable/`が原本。
両Windowsは各180Present・W/S／横・Far移動、Color／Depth／ID／影の選別前後一致、風だけの変化、不正候補の旧状態保持を確認。
CoreCLRはrenderer544/544・presenter23/23・handle9/9、NativeAOTはrenderer544/544・presenter23/23・handle9/9、通常画像転送0。
Windows PNG12組の同byte照合は全て一致。
実Chromeは23＋Scene108条件、trusted入力の近遠・右drag・W/S・保存復元・終了GPU0／audio closed。
headlessの実GPU経路で、OS物理device操作の確認とは区別する。

Engine Sourceを変えていないため全Engine Build・全旧回帰・新clone／CI・他OS／GPU・長時間試験は省略した。
新cloneの正式確認にはcleanな保存Sourceが必要で、今回はcommit禁止の作業範囲でもある。通常確認を正式保存点・全49カテゴリの受理へ読み替えない。

### GPU時間

同一Chromeプロセス、Intel・880×424、Tick0、各製品の初期化後10秒待機、warmup4／近遠各12sample。
`eng/measure-nature-grass-performance.ps1 -BaselineReport <草性能最終版> -PreviousReport <樹木v1> -CurrentReport <今回>`を使用した。
`paired-final/provenance.json`は診断入口以外のEngine／game／WASM／WGSL同byteを記録し、全sampleとpass別p95は`paired-final/timing.json`へ残す。

| 同一Chrome process | 近景 中央値／p95 ms | 遠景 中央値／p95 ms |
|---|---:|---:|
| 草の性能最終版 | 14.090／18.153 | 12.583／13.304 |
| 樹木v1 | 12.714／12.845 | 11.272／12.124 |
| 樹木v2・今回 | 12.255／15.729 | 11.076／11.207 |

草性能最終版に対し近-13.02%／遠-11.98%。正順・逆順の両測定では近遠とも+20%の目安内。ただしclock／共通passの差を含み、コードの速度改善量は認定しない。
今回のv2指示の目安は+20%であり、v1の+15%の評価結果を上書きしない。

最初の測定では草性能版のlighting近3.736msに対して今回2.556msなど共通passにも差があり、旧版のNative近p95も40ms台だった。
成功を探す再測定ではなく、順序依存の切り分けだけを目的に今回→v1→草性能版の逆順を1回追加した（`paired-order-control/`）。
プロトコル・製品・Tick・画角・10秒待機・warmup／sample数は同じ。正順原本を逆順の値で置き換えない。

| 逆順の同一Chrome process | 近景 中央値／p95 ms | 遠景 中央値／p95 ms |
|---|---:|---:|
| 草の性能最終版 | 13.828／14.942 | 13.042／13.107 |
| 樹木v1 | 12.845／12.976 | 12.452／13.631 |
| 樹木v2・今回 | 13.238／13.369 | 11.993／12.845 |

逆順の草性能版に対する比は近-4.27%／遠-8.04%。
そのprocessの草性能版はCPU検証直後17.236／14.549ms、追加10秒後11.534／10.617msへ変わった。
同process・同じ待機だけではclock等の条件差を固定できず、負の比率をそのまま樹木実装の高速化とは扱わない。追加の測定はここで終える。

| pass中央値 ms（近／遠） | 草性能最終版 | 樹木v1 | 今回 |
|---|---:|---:|---:|
| grass-placement | 0.197／0.131 | 0.131／0.131 | 0.131／0.131 |
| grass-compaction | 1.245／1.376 | 1.245／1.245 | 1.180／1.180 |
| shadow-sun-shadow-sun-shadow | 1.638／1.704 | 2.621／2.687 | 2.753／2.818 |
| common-gbuffer | 5.439／2.621 | 4.260／2.818 | 4.063／2.884 |
| current-device-depth | 0.066／0.066 | 0.066／0.066 | 0.066／0.066 |
| lighting | 3.736／3.015 | 2.818／2.753 | 2.556／2.556 |
| sky | 0.590／0.590 | 0.524／0.524 | 0.524／0.524 |
| tone | 0.197／0.197 | 0.197／0.197 | 0.197／0.131 |
| validate:resource-batch | 0.721／0.721 | 0.721／0.655 | 0.655／0.655 |
| history-copies | 0.000／0.000 | 0.000／0.000 | 0.000／0.000 |
| commit-resolve | 0.131／0.197 | 0.131／0.131 | 0.131／0.131 |
| present | 0.066／0.066 | 0.066／0.066 | 0.066／0.066 |

各pass中央値の合計とstage合計の中央値は一致するとは限らない。追加の同process補助条件はafter-cpu-verification: 近12.255／遠11.993ms、after-10s-idle: 近13.304／遠12.059ms。
GPU clock・温度・電力と背景負荷は固定しておらず、通常検証直後の値や別runの低い値へ置換しない。
通常Chrome検証は近23.724／遠23.790ms、p95 25.100／25.035ms。固定A/Bと別条件の原本を保持する。

Windowsは同一CoreCLR process、RTX4070 Laptop／1920×1080、同じ近遠camera・Tick0・初期化後10秒・warmup4／12sample。`native-pair/`が生query。

| 同一CoreCLR process | 近景 中央値／p95 ms | 遠景 中央値／p95 ms |
|---|---:|---:|
| 草の性能最終版 | 6.435／41.317 | 3.470／6.266 |
| 樹木v1 | 3.977／46.137 | 3.283／6.259 |
| 樹木v2・今回 | 3.142／3.872 | 2.725／4.094 |

通常self-testのNativeAOTは近7.591／遠3.646ms、p95 10.718／5.390ms。
通常CoreCLRは近5.756／遠3.552ms、p95 7.468／5.438ms。別processの通常値をA/Bの速度比にしない。
stage時間は全frame時間ではなく、安定60FPSの達成とはしない。
Native A/Bの旧性能版近p95 41.317ms・v1近p95 46.137msを観測した。通常NativeAOTの中央値もv1保存時より高い。
今回側の低い値だけで高速化や安定性を認定せず、元sample列と未確定のclock／背景負荷を残す。

### 失敗原本・整理・次の作業

`stage-a`の重複worldNormal入力、診断probeの引数／AOT非互換JSON、初回比較の未保存runtime-report参照を保持した。
入力を一度だけ宣言し、診断はUtf8JsonWriterへ直し、原本reportと保存済みruntime-reportを使い分けた。
`matched-stage-c`は厚い板状の初版、`matched-final`は四角い穴の版で不採用。整数補間noiseへ修正した。
`consumer-final`ではmip変更で色52006→52136／影870→876、`consumer-refined`では影862→868となって単調fade検査に失敗した。
後者はquantileを各mipで2%ずつ保守側へ寄せた版で、根本解決にならないため採らない。
最終の`consumer-stable`は詳細mipとfadeを分離した版。許容値・検証条件は変更せず、失敗Source／SDK／製品／logを保持した。

今回の所有marker・絶対path・process参照を確認して専用Tempと停止済み隔離Chrome profileだけを整理し、論理10,662,972,144byteを回収した（`cleanup-summary.json`）。
既存run・他worktree・既存未コミット変更は整理対象にしていない。

Hi-Zの遮蔽率・実装費は未測定。cameraと独立した影mapとcutout rasterの費用を、camera Hi-Zでそのまま削れるとは仮定しない。
card面／層の反復・樹皮、草proxy／根元反復、FOV・subpixelと風Motion／Temporal、両面透過・枝階層の風、impostor／Hi-Z／streaming、N3以後／49カテゴリ、写実品質と全frame性能を残す。
試遊は`pwsh -NoProfile -File eng/play-nature-tree-quality.ps1`（Web8901）、Windowsは`-Runtime CoreCLR`／`NativeAOT`。
`consumer-stable/report.json`を既定にし、生成入口は`new-nature-tree-quality-v2-game.ps1`。AGENTS.md冒頭と自然環境ロードマップのN2行・§6を最新へ更新した。

## engine統合確認（2026-10-25）

作業指示に従い、engineの`e7958bf`へ`codex/learning-walk-experiment`の`a701ed0`をmergeで統合。対象は`6349ab3`（GIF・計測ログの除外）と`a701ed0`（樹木品質v1・v2とSDK入口）の2コミット。

- `AGENTS.md`の衝突はengineの規則・現在地の構成を維持して解消。樹木v2・v1の2段落は原文のまま[自然履歴](history/nature.md)の先頭へ移し、現在地の自然の1行と証拠保存のGIF説明を更新。
- `assets/showcase/vfx-fire-lab/preview.gif`のmodify/delete衝突は追跡解除を採用。既存preview GIF8本のローカル内容を保持する。
- SDK exporterの樹木生成入口2本・SampleのCopy-SdkFile行2本と、engineのSurface toolのlocked Cook profile修正を保持。ロードマップ、索引・metadata、ignore規則は両側の変更を統合する。
- 確認はPowerShell 7のparserによる`eng/export-binary-sdk.ps1`の構文解析とGit差分レビュー。SDK全体の再Build・GPU試験は今回の指示により実施せず、既存の画質・性能の未受理範囲を維持する。

PowerShell 7.6.8でexporter本体と直接呼び出すSurface exporterを構文解析し、エラー0。樹木Sample・追加スクリプト等の非競合部分は取り込み元と同じblob、engineのlocked Cook修正と専用lockは変更なし。履歴の2段落は原文一致、対象GIF8本は開始時と同hashで追跡0、未解消衝突0、作業指示書2件は同hash。engine独自のsoft-meat GIF2本は今回の追跡解除対象に含めない。

`git diff --cached --check`はexit 2で、取り込み元由来のCRLF等の空白警告を保持する。元コミットのdiffとの照合では新しい警告0（元AGENTS.mdの1件は移動方針により消失）。Sampleのbyteを変更する空白整理は行わず、警告原本と照合結果を保存した。

実行証拠は`artifacts/engine-merge-tree-quality/run-20261025-124514/`。未追跡の作業指示書2件は変更・stageせず、push・ブランチ切替・root checkoutの作業ファイルへの書込みは行わない。

## v3 修正工程（2026-10-25）

[v3作業指示書](nature-tree-quality-workorder-v3.md)に従い、`c8a3859`から`codex/nature-quality`／`artifacts/worktrees/nature`を作成して実施した。
engine worktree・rootのbranchは変更していない。push・engineへのmergeは行わない。
証拠rootはnature worktree内の`artifacts/instant-game-nature-tree-quality-v3-20261025/`。
[作者契約v3](../spec/nature-tree-quality-v3.md)。写実品質と全frame60FPSは未受理。

### 変更と保持

新Sample `assets/showcase/nature-tree-quality-v3/`の`PineMeshV3`で、9層の段高・半径・枝数・方位・枝高・垂れ量をseedで変える。
保持房は層ごと4〜6本／詳細1本。房は6三角形のまま4隅の奥行き・高さをずらし、垂れ面を非共面にする。
3 prototypeは保持261／279／267＋詳細54＋幹100＝415／433／421三角形／木。v2は427。
幹は10角／6ringのまま断面半径・ring回転・根元の張り出しを変え、灰褐色とUVによる縦ridge normalを加えた。
樹冠下へ幹色を暗くし、葉の根元／下層／下向きのAOを弱める。葉のEmissionは.065→.08で、物理的な透過ではない。
128 Data針葉Textureは整数noiseの内部gap閾値90→78と孤立1texel穴の一回の補間を追加した。
被覆は40.173340→43.847656%。mip0〜3は43.847656／44.189453／44.140625／43.750000%で、旧絶対4ポイント未満の検査を変更していない。

旧v1／v2 SampleとSDK payloadは保持する。Engine DLL／Sourceの変更はない。
Population v6／Scene9／Web13／package2、木63個体の配置・ID・root・高さ・yawと根元固定風、Position／Normal正準化を保持した。
草18432候補・近32／遠20→12刃・区域・地表・材質・風、8刃の12〜18m影fade／遠景caster除外・compactionも維持する。
保持mip0〜3／詳細mip1と84〜108mのfade、shader1MiB／数値64MiB／Web256MiB／診断4MiBの予算は不変。
草proxyの三角形状・変種追加は優先度Dとして今回保留した。

### 比較画像と制作判断

CoreCLR／RTX4070 Laptop、1920×1080・FOV60度・Tick0・Historyなし、同じ地形・照明・露出1・色処理。
同一processでv2／v3を描画し、等倍の元画像を左v2／右v3へ並べた。
個体28のroot（-13.267,5.006,-10.8220005）から水平7mの正面・真横もv2と同じcamera。

| 条件 | 比較PNG（左v2／右v3） |
|---|---|
| 近景 | [comparison-near.png](../artifacts/instant-game-nature-tree-quality-v3-20261025/comparison-near.png) |
| 中景 | [comparison-middle.png](../artifacts/instant-game-nature-tree-quality-v3-20261025/comparison-middle.png) |
| 遠景 | [comparison-far.png](../artifacts/instant-game-nature-tree-quality-v3-20261025/comparison-far.png) |
| 短い横移動の終点 | [comparison-window-move.png](../artifacts/instant-game-nature-tree-quality-v3-20261025/comparison-window-move.png) |
| 木から7m・正面 | [comparison-tree-close.png](../artifacts/instant-game-nature-tree-quality-v3-20261025/comparison-tree-close.png) |
| 木から7m・真横 | [comparison-tree-side.png](../artifacts/instant-game-nature-tree-quality-v3-20261025/comparison-tree-side.png) |

元画像は`matched-finite/{baseline,current}/`、camera・個体・資源回収は`matched-finite/conditions.json`。
短い横移動＋風は各24Present、今回の連続経路の画像は`current/move-{00,06,12,18}.png`。
最終の6組と移動経路の元画像を目視確認した。静止画列を時間品質の認証とは扱わない。

等間隔の水平段と輪郭の揃いは弱まり、葉房の向き・張り出しの差が見える。葉裏と内側の暗さは少し持ち上がった。
初回`matched-stage`は近接個体の樹冠被覆195454pixel（v2:232122）まで減ったため、房幅と枝長を戻した。
最終は210245pixelで初回より量感を補ったが、v2比約9.42%少なく、上部の隙間と幹の露出は残る。この指標は写実の機械採点ではない。
遠景の輪郭は非対称になった一方、3prototypeの反復と単純な梢は残った。

v1で取得したYale Nature Walkのトウヒ実写を再閲覧し、`reference-yale-spruce.jpg`へ同byteで保存した。
出典はv1節のURL。比較資料であり、ゲーム素材やコミット対象には使用していない。
実写は小枝が細かく垂れ、輪郭が連続した針葉の束で途切れ、幹の見え方も不均一である。
今回も近景に広いcard面・尖端・大きめの房内穴、下側の暗い部分がある。幹は凹凸を増したが、樹皮の実物の割れ・細密な材質ではない。
原因仮説は、一房の投影面積に対して形状とTextureの枝階層が粗いこと、法線／透過が単純なこと。
次は房をより小さい枝階層へ分ける形と、針葉coverageの実投影サイズを先に比較し、単なるalpha増加だけを既定にしない。

### 通常確認

実装・最初のSDK検証は2026-10-25、GPU利用中断後の最終確認は2026-10-26に実施した。
最終SDKは`sdk-finite/`、Source-free製品は`consumer-finite/runtime-report.json`。
v2の1297payloadを保持し、新preset15fileだけを加えた33profile／1312payload。旧v1／v2 Sample28fileの差分は0。
SDK出力・生成時のpayload検査を通し、旧manifestの各長さ／hashが一致することも`audit.json`へ保存した。
Sourceなし、Runtime別3空NuGet／CLI cacheと空EM_CACHEからCoreCLR／NativeAOT／WASMを生成・Buildし、各Host31＋Scene111＝142条件成功。
Buildは各警告0・error0。9game C#／Engine ProjectReference0・配布7DLL限定、Host保存／PCM結果は3Runtimeで同byte。
新芽色の定義域修正により作者Planも変わるため、その修正が入る製品の3形式と材質経路を再確認した。修正前の成功結果を最終版へ流用していない。

Windowsは各180Present、renderer544/544・presenter23/23・handle9/9、通常画素readback0。12PNG組は全て同byte。
独立CPU全18432root・移動重なり24320root一致、8安定リスト／引数、選別有無のColor／Depth／ID／影一致、風のみの変化、不正候補の旧画像保持を確認した。
樹木cutoutは1718texelの穴／1421texel被覆、風影差1552texel。
固定投影・observer距離60/84/96/108/130/96mの詳細色は45787/45777/33537/187/0/33537pixel、影は771/769/586/2/0/586texel。
単調fadeと96mへ戻したID／影完全一致を旧条件のまま確認した。

実Chrome／Intel gen-12lp・fallback falseは描画23＋Scene111条件成功。近遠・歩行／視点・保存復元・風・選別・拒否保持とtrusted canvas／Space／Verify／Disposeを確認し、終了GPU0／audio closed。
browser-generated trusted経路であり、OS物理deviceの追加試験は省略した。
通常SDK全体の再Buildは行わず、確定Engine DLLを使う作者presetの追加SDKを確認した。通常exportへの追加配線は差分確認に留める。
試遊は`pwsh -NoProfile -File eng/play-nature-tree-quality.ps1`（Web8911）、Windowsは`-Runtime CoreCLR`／`NativeAOT`。
最終reportへpinし、入口の構文・3製品の存在・SDK hash bindingを`play-entry-check.json`で確認した。成功済みのGPU試遊を入口変更だけのために繰り返していない。

### GPU時間

最終A/Bは`paired-finite/timing.json`、`native-pair-finite/`、要約は`chrome-summary.json`／`native-summary.json`。
Chromeは同一process・Intel880×424・fallback false、同じ近遠camera／VP・Tick0・Historyなし、各製品の初期化後10秒待機・warmup4／12sample。
Vulkanは同一CoreCLR process・RTX4070 Laptop／1920×1080で同じTick0・camera・10秒待機・warmup4／12sample。
通常の`eng/measure-nature-grass-performance.ps1`を使用し、診断siteの変更は時計／待機／計測入口のmain.mjsだけ。正式な製品のEngine／game／WASM／WGSL同byteをprovenanceへ保存した。

| 同一process A/B | 近景 中央値／p95 ms | 遠景 中央値／p95 ms |
|---|---:|---:|
| Chrome・v2 | 14.352／16.450 | 13.042／13.042 |
| Chrome・v3 | 13.107／13.238 | 11.928／13.042 |
| Vulkan/CoreCLR・v2 | 2.694／3.825 | 2.507／3.155 |
| Vulkan/CoreCLR・v3 | 2.699／3.725 | 2.295／2.941 |

| Chrome pass中央値 ms（近／遠） | v2 | v3 |
|---|---:|---:|
| shadow | 3.211／3.342 | 2.884／3.015 |
| common-gbuffer | 4.784／3.342 | 4.391／3.146 |
| lighting | 3.015／2.949 | 2.753／2.687 |
| grass-compaction | 1.376／1.376 | 1.245／1.311 |

v2比のChrome stage中央値は近景-8.68%／遠景-8.54%。指定の+10%目安内。
stage合計は全frame時間ではなく、物理GPU clock・温度／電力・背景負荷は固定していない。安定60FPSの認証には使わない。
同じprocess内でもv3の補助条件はCPU検証直後19.595／17.826ms、追加10秒後11.272／11.010msと変わった。表には各製品共通の初期化後10秒条件を使い、低い補助値へ置き換えていない。
変更していないlighting・grass-compactionも低下しており、新形状による高速化とは断定しない。
NativeAOT通常self-testの中央値／p95は近3.318／3.772ms・遠4.309／5.675ms、CoreCLR通常は近2.837／3.434ms・遠2.428／3.532ms。
これらは別process／通常時計の値で、固定A/Bへ混ぜない。全sample・pass別内訳はローカルの生計測へ保持する。

### 失敗原本・残務

2026-10-26の再開では、中断で残ったbrowser-finalを退避して新規runへ切り替えた。再開最初の既存dir拒否も保存した。
最初の正式Chrome A/Bはv3の遠景Tick0で`WEBGPU_AUTHORING_GPU_INVALID: subject 0 element 610632`を返した（`paired-final/`）。
診断copyのguardを保持したまま、lighting bufferのpixel(418,173)とGBuffer3面だけをreadbackし、全3面が材質のNaN sentinelだったことを確認した（`paired-diagnostic-c/timing.json.failure.json`）。
針葉色の`pow(uv.y,12)`入力だけをclampする診断で同条件と補助条件が通った。補間端の負のUVによるpowの定義域外評価と推定し、作者C#を`pow(clamp(uv.y,0,1),12)`へ修正した。
有限性検査・許容値・予算は維持した。診断用module差替えの値は最終性能へ使わず、SDK／3Runtime／実Chrome／6cameraと移動／通常A/Bを修正版で確認した。
修正前のSDK・製品・画像・失敗原本、診断のWindows path区切りとbuffer binding参照の失敗は保存した。合格を探す同一条件の反復測定として結果を置き換えていない。

初回CPU検査は上層の枝高offsetが単位高さboundsを超えて失敗した。offsetを梢へ向けて小さくし、垂れ量に高さ下限を設けて修正した。
旧の高さ0〜1.001／半径.30／風半径.6・面積許容値は緩めていない。初回SDK、probe製品・検査の失敗、量感調整前の画像はローカルへ保存した。
C:のSDKとN:のゲームを混ぜた起動は相対bindingを拒否した。同じN:表記へ揃えた。SDK検査やbinding契約は変更していない。
N:はnature worktreeだけを参照する短いpathとして用意し、NativeAOTの一時cacheもworktree内へ置く。
既存のroot工具は読み取りで再利用し、engine worktreeのファイルには書き込まない。

最終SDK／Source-free製品・画像・失敗原本・生計測を保持し、初回SDKの追加preset15file／manifestを`retired-sdk-presets/`へ退避したうえで、重複する旧SDKコピー・仮ゲーム・cacheを整理した。
専用SDK Tempの論理6,977,033,320byteと、nature内の中間物2,289,449,653byte、計**9,266,482,973byte**を回収した（`cleanup-summary.json`）。旧run・他worktreeの整理は行っていない。
最終3製品とSDK bindingは恒久保存先のC:パスで解決し、N:に依存しないことを確認した。参照process0を確認して`subst N: /d`を実行し、V:の割り当ては前後一致した（`subst-removal.json`）。
コミットへ含める証拠は比較PNG・短い移動の代表PNGと条件／確認の要約に限定し、GIF・生計測／Buildログ・実写資料・SDK／製品／cacheは含めない。

残務はcard面・尖端・穴と上部の疎らさ、枝階層の形／風、樹皮細密化・透過、草proxy／根元反復、subpixel／Motion／Temporal、Hi-Z／streaming、N3以後／49カテゴリ。
Hi-Zの遮蔽率と実装費は今回測定しておらず、影側も費用を持つためcamera側のHi-Zで削れる量を仮定しない。
全旧suite・clone／CI・他OS／GPU・長期／全frame性能は、作者Sample変更に絞る通常確認方針に従って省略する。

## v4 修正工程（2026-10-28）

`codex/nature-quality`／nature worktree で段階1〜3を実施。主枝に沿う小枝房、各段の内側房、先細りの梢、描画時の個体差を追加した。Population v6 の record・root・高さ・yaw と旧 Sample を保持する。Stage 2 の初回は Vulkan 遠景 +19.52%、Scene 7,229,612 byte が既存4MiBを超えたため、保持房を２三角形へ簡略化し palette を整理、上限や閾値を変えず最終 Scene 3,992,680 byte とした。最終は1,006／1,042／1,018三角形／木、木28近景の樹冠247,632px（同SDK v3:210,245、過去v2:232,122）。同SDKの６camera・移動４時点と観察・仮説は[段階3報告](../artifacts/nature-tree-quality-v4/stage3/report.md)。

同一process・Tick0・初期10秒・warmup4／12sample の最終 Vulkan/CoreCLR stage中央値は v3近2.658／遠2.385 → v4近2.766／遠2.502ms（+4.09／+4.88%）。実 Chrome／Intel 880×424 は近13.304／遠12.059 → 近12.190／遠16.384ms（-8.37／**+35.87%**）。遠景は+15%目安未達。初回 v4 Chrome は4MiB超過のため計測不能、削減後の再測定は１回だけ。GPU clockは固定せず、p95・pass別内訳と失敗を報告に残す。

公開 SDK `4395764` を基に v3／v4 preset を加え、旧1,491 payload・v1／v2／v3 45ファイル同byte。Sourceなし生成ゲームの CoreCLR／NativeAOT／Wasm 各Host31・Scene111、Windows両180 Present・544／544・handle9／9、草18,432 rootのCPU参照と候補拒否保持、実Chrome23＋Scene111・GPU0／audio closedを確認。全63木のv3／v4 population record・rootも一致。通常 SDK exporter に v4 preset を接続し、試遊入口 `eng/play-nature-tree-quality.ps1` を今回の検証済み製品へ更新。明るい平面・孤立して見える房・暗い葉裏・card面／穴と遠景反復、Chrome遠景費用、時間品質、`--restart-state` のv3表示文字列を残す。写実品質と全frame60FPSは未受理。commitのみ、push・engine merge・SDK公開なし。
