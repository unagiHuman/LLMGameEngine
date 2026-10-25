# N2 草の密度・形状・材質・風の契約 v1

この文書の版はv1。2026-10-25に配置データ `RenderGrassPopulation.Version=3` を追記した。v1／v2の固定配置契約は下記の履歴として保持する。実行結果・画質の判定・未確認範囲は[進捗](../plans/nature-grass-quality-progress.md)へ記録する。

## Population v3：カメラwindowと世界固定の株

v3は同じ12個のJSON fieldに明示version=3を指定する。中心X/Zは0必須、columnsは1〜96、spacingMmは500〜8000、最大入力丈H、間隔s、列数Nに対して `H*1105+s*1000 <= N*s*3000/32` と `H*2100+s*4000 <= N*s*250` 必須。セルがwindowへ入る位置の最大1セルのoffsetと、近景／遠景それぞれの最大風・幅をfade外へ収める。capacityは`2*columns²`、近景間隔はspacingMm、遠景間隔はその4倍。camera XZは有限・絶対値100万m以下。v1の旧constructor／JSON／1024 ID予約域、v2の最大56²／capacity予約域とcanonical byteを変えない。Scene9／Web13／package2の外側の版は維持し、内包Populationと明示`_window_`材質でv3を選択する。旧Compute／Quality Compute Sourceも保持する。

各frameの既存384byte parameterのcamera Eye XZを間隔でfloorし、整数世界セルをwindowへ列挙する。負座標でもfloorする。CPUから株表／件数を送らない。window原点やslotを乱数に使わず、world cell indexとseedだけで株を決める。地形と道は静的所有入力、風時計は従来の64Hz／256秒周期。移動時にも同じ場所のroot、形、色、風位相が同じになる。

Sampleは96²×2=18432候補。近景0.5m／48m四方、遠景2m／192m四方のwindowがcameraへ追従する。近景はbase16＋detail32の最大48刃（名目192刃/m²）、遠景は別seedのbase8＋detail8の16刃（名目4刃/m²）。有効密度はnoise・道・斜面・地形範囲で低下する。近景detailは9〜15m、baseは15〜19.5mで連続coverageが減り、遠景は12〜18mで増え72〜84mで減る。色と影に同じ主observer／UV rankを使う。window端はそれぞれ24m／96mで、fade終了と最大株幅の外側になる。地形範囲外は除外し、無限地形・streamingとはしない。

セル内95%のjitter、8m間隔の格子へworld cell hashを置く非周期の整数bilinear value noiseで密度・丈・乾き・道端を変える。道からの距離に最大約1.5mのnoiseを加え、1.4mの移行帯で丈と出現率を減らす。株の幅は丈に対し0.5〜1.4倍、遠景はさらに1.9倍。yawは64方向、hashによる左右鏡映を使う。根元以外の頂点のCPU更新はない。地表の細かな明暗と道端の変化は作者側Surface式で追加し、材質・風の基本モデルは前工程を再利用する。

作者のSurfaceは配置Computeと同じ距離帯を使う。列数／間隔がSampleと異なる場合は、上記の距離を`columns*spacingMm/32000`で拡縮する。任意のcustom Surface式やfade uniformから、その意味を自動推定する機能ではない。

root32byteの第8wordはv3以後`widthPermille | dryByte<<16`。IDは各帯のterrain原点world cellからの非負セル座標を`band*0x01000000 + z*4096 + x + 1`へ符号化する。範囲外の無効セルIDは0。terrain寸法／最小間隔により有効セルの軸は4096未満、IDは0x02000000以下になる。base/detailに従来の0x10000000／0x20000000を加え、それぞれ0x02000000を予約する。camera／lightごとの安定scanはwindow内のworld Z/X順を保持する。v3 shaderとv1／v2定義の混用は拒否する。

`ReferenceRoots(Vector3 eye)`は指定cameraの全候補を独立CPU計算する。引数なしは原点cameraで、v1／v2では従来と同じ。`CaptureGpuGrassCompute(first,count)`／Web `readGrassPopulation(first,count)`はroot範囲と8リストそれぞれの同slot範囲、全40wordの引数を返す。1回`count*1312+160 <= 4MiB`必須。通常frameへreadbackを追加しない。引数なしの従来呼出は全capacityを要求し、大きなv3では予算拒否する。Sample検証は1024slotずつ取得して全root／圧縮順序を照合する。C#の全root参照はlittle-endian 8word／rootをBase64へpacked化し、18432候補でも1MiB/callを超えない。shader1MiB／数値64MiB／Web transaction256MiBと4MiB診断枠を維持する。

旧Sampleと旧SDKを変更せず、今回のSampleは`assets/showcase/nature-grass-quality-v2/`、生成入口は`new-nature-grass-quality-v2-game.ps1`。共通の試遊入口`eng/play-nature-grass-quality.ps1`は確認済み最新製品へ更新する。

## 配置と互換性

旧11引数constructorはv1のまま維持し、最後に `int version` を加えたoverloadでv2を選ぶ。v1は最大32×32、v2は最大56×56候補。`Parse` は両版を厳密に読み、未知版や範囲外を拒否する。既存fieldの順序・意味、v1のJSON出力は保持する。Scene schema9／Web packet13／GBuffer package2はそのまま使い、内包するPopulationの版で上限を分ける。旧Sample・既存SDKディレクトリを更新しない。

地形の整数mm三角形補間、600permille slope、道のpolyline、seedのhash／jitter、16方向yaw、安定IDとcamera／light独立scanは従来どおり。生成ID予約域はv1では候補数にかかわらず1024を維持し、v2では現在のcapacityまで確保する。v2の末尾IDもCPU instanceとの衝突を拒否する。所有定義の変更はowner再生成が必要で、失敗候補の旧画像保持を維持する。

新Sampleはseed `0x47121`、56×56、0.5m間隔、中心(-12,-6)mの28m四方、草丈0.70〜0.95m。道の半幅3.6mを除外する。近景48刃／株で候補格子内の名目密度は192刃/m²。道・傾斜・区画端fadeを含む実際のcoverageとは区別する。256mの地形全域へ草を配置したという契約ではない。

## 形状・LOD・材質

`VegetationMeshBuilder.GrassClump(id, selected, seed)` は16本ずつの非重複groupを生成する。group0をbase、group1/2をdetailに使い、近景は計48本。整数hashから各刃の向き、根元、丈、幅、前傾を決め、4segmentの湾曲形状と静止形状の解析法線をCPUで固定Meshへ焼く。その同じ頂点を両GPUへuploadし、GPUで別の形状乱数を再生成しない。

追加overloadの `wideBase=true` はgroup0の半幅を0.016〜0.025へ増やし、32本のdetailを距離で消した後も細すぎる葉だけにならないようにする。identity vertex／固定topologyを維持する。全頂点について `(|x|+.15*y²)²+(|z|+.06*y²)² <= .6²` を検査し、未参照bounds頂点を検査から外さない。boundsのXZ極値も最大風の形状を包む。

詳細22〜34m、通常48〜64m、保持群74〜90mの主observer基準と、色・影共通のUV coverageを維持する。新Sampleの配置区画端は4mのfadeに、刃のUV番号で固定したrankを使う。これは広域streamingや全距離の草の維持ではない。粗いLODの幅と本数、coverage fadeによるsubpixel対策であり、coverage mipやTemporal AAの代替としてちらつき解消を保証しない。

`indirect_quality_` 材質はcompaction時にPopulation seedとroot IDから株の明度・乾き色を作る。base/detailと色/影で同じrootの色を使い、風Tickによって色乱数は変えない。SampleのSurfaceは根元の暗さ、先端の明るさ、刃ごとの明度差、少量Emissionで薄い葉の明るさを近似する。地表の草色も合わせる。物理的な両面透過や新しいLighting Backendは追加しない。

## 風と費用

`RenderGrassWind.MaterialEntryPoint("indirect_quality_wind_grass")` を使う材質は、world XZを使う移動gustと整数hashによる株の位相差を選ぶ。64Hz非負Tick／256秒周期、高さ二乗の根元固定曲げ、逆Jacobian法線、色・masked影の同じ変形を維持する。振幅上限は従来と同じローカルX .15／Z .06。旧entryの風と旧Shader sourceを変更しない。`QualityBend(root,tick)` はこの新しい曲げのCPU参照入口。単一の草風profileを持つPlanを対象とし、新旧風profileの混在は対応範囲へ含めない。

数値64MiB、shader1MiB、Web transaction256MiB、配置診断4MiBを維持する。最大56²の全root・8batch instance・引数診断は4,114,592byteで部分読取を必要としない。65×65地形を使うSampleのPopulation GPU入力・出力は4,132,136byte。通常frameは件数readbackなし、色4／影4 indexed-indirect call。所有・資源寿命と失敗時保持は従来経路を使う。

Motion vector／Temporal AA、Hi-Z、impostor、接触、樹木カード修正、天候・水・streamingは対象外。性能値はGPU stage合計のwarmup4／近遠各12sampleとして記録し、全frame60FPSの達成とは扱わない。

生成は `eng/binary-sdk/new-nature-grass-quality-game.ps1`、試遊は `eng/play-nature-grass-quality.ps1`（初回既定Web8853）。公開C#の使用例は `assets/showcase/nature-grass-quality/SceneDemo.cs`／`SurfaceRecipe.cs`、CPU診断は `SceneVerification.cs`、配布検証入口は `eng/verify-nature-grass-quality-sdk.ps1`。

## v3作業指示書の被覆改善・Population v4（2026-10-25）

**作業指示書のv3とPopulationの保存versionは別物。** 旧v3のroot／Shader出力を変更せず、明示version4で高被覆を選ぶ。constructor／JSONのfield集合、Scene9／Web13／GBuffer package2、384byte parameter、32byte root／160byte instance／20byte引数を維持する。v1／v2／v3は従来のcanonical JSON・配置・Compute Sourceのまま扱う。

v4はv3と同じ世界セル固定の2window・最大96²×2候補を使う。jitter95%、8m整数noise、64 yaw・鏡映、世界セル由来ID、傾斜・地形外除外を維持する。道の移行帯は0.8m、縁のnoiseは約±0.64m、道端の丈scaleは0.8〜1とし、Sampleの中心線除外半幅は2.6m。旧v3の広い・低い道端で被覆を失う挙動を引き継がない。道移行帯外の出現thresholdを`218+density*38/255`（hash byte<218〜256、85.15625〜100%）にし、低周波noiseを主に丈・乾きへ残す。widthPermilleは700〜1400。Sampleの丈inputは700〜1400mmで、0.55〜1.315のnoiseと道端scaleを掛ける。

`RenderGrassWind.MaterialEntryPoint("indirect_quality_wind_meadow")` はv4専用。旧v3の`_window_`と混用するとVulkan／Webで拒否する。近景横scaleは丈×widthPermille×.00135、遠景横scaleは丈から独立して`2.2+widthPermille*.0012`（3.04〜3.88）、遠景の縦scaleは従来丈の0.6倍。法線は同じscaleの逆変換と風の逆Jacobianを使う。公開`GrassClump`の48刃は保持し、Sampleの近景はbase16＋detail16の32刃へ絞る。`GrassMeadowCover(id,group)` は12葉×2batchの24葉・2segment。葉の根元を株内6×4のjittered領域へ分散し、横広がりと低い草丈を分離する。葉の半幅0.025〜0.045、個々の向き・高さ・幅はhashで変える。未参照boundsを含むローカル最大風半径0.6の制約を維持する。

v4のcompactionはbatchの近景／遠景に対応する半分の候補領域からscanを開始する。不要な他帯の走査を省き、各帯の安定順序・端数lane・全8引数とcamera／light独立性を維持する。旧v3のscan Sourceは変更しない。

Sampleの近景detailは9〜14m、近景全体は18〜20.25m、遠景は10〜18mで増え72〜84mで減る。遠景detailは35〜50mで連続fadeして以遠は12刃とし、GPUも完全fade＋保守半径の外側で当該batchを除去する。384byteの未使用word51へv4だけ遠景detail終端を入れる。作者のnamed `farBand` uniformは近遠帯を明示し、同じ主observerのSurface式を色・影で使う。別寸法ではv3と同様に`columns*spacingMm/32000`を掛ける。近景窓を48mのまま保つため、fadeを25〜35mへ延ばさない。cullingは`max(未縮小丈,横scale)*.92`の保守半径を使い、遠景の高さ短縮でcasterを過剰除去しない。constructorとWebで、近景の最大丈×2.287＋1セル、遠景のmax(最大丈×1.210,3.88m)＋1遠景セルが、fade終端から窓端までの余白に入ることを検査する。

地表のgrass／東側／低地色を草の下地へ近づけ、葉群の暗部に明度を合わせる作者側Surface式を新Sampleへ置く。既存64×64 Data normal/grainを、4m tile内の短い繊維とその勾配から生成する。整数hash・8方向の短いstrokeで決め、既存derivative mip・Linear samplerで遠方の細部を平均化する。道／岩のweightではnormal強度を抑える。追加Texture／samplerや描画passはない。風・時刻・Lighting Backendは増やさない。候補数18432／Population GPU buffer24,200,488byte、shader1MiB／数値64MiB／Web transaction256MiB／診断4MiBを維持する。

新Sampleは`assets/showcase/nature-grass-quality-v3/`、SDK生成は`new-nature-grass-quality-v3-game.ps1`。旧Sample・旧配布SDKを上書きしない。確認・実画像と残務は[進捗のv3修正工程](../plans/nature-grass-quality-progress.md)へ記録する。Motion／Temporal・Hi-Z・樹木カード縞・N3以後は対象外。

## v4作業指示書の区域回復・Population v5（2026-10-25）

作業指示書v4と保存version5を区別する。旧v1〜v4のJSON・root・Compute Source、Scene9／Web13／GBuffer package2を保持し、`RenderGrassWind.MaterialEntryPoint("indirect_quality_wind_region")` とPopulation v5を対応させる。異版材質との混用はVulkan／Webとも拒否する。field集合・384byte parameter・32byte root・160byte instance・20byte引数と全予算は変更しない。

`RenderGrassRegion`の区域基準はworld X=32〜78m、高さ10〜22m、max-axis rise=250〜600permille。それぞれを整数0〜1000へ線形化し、最大値を乾燥度rとする。整数式は乗算前にclampし、従来signed32の範囲を保つ。GPU配置とCPU参照は同じ高さ三角形・整数mm・rise算術を使う。地表Surfaceは同じ閾値・共有式をworld座標と地表normalへ適用する。地表normalは既存の滑らかな補間normal、配置は整数三角形のnormalなので、平滑化境界・1mm量子化の微小差まで同画素一致を保証するものではない。

v5はv4の出現thresholdへ`(1000-r*9/10)/1000`、丈へ`(1000-r*7/10)/1000`を掛ける。完全に乾いた区域は出現threshold10%・丈30%。乾きbyteは`max(旧noise*2/5,r*255/1000)`、株色の乾き色は(.36,.27,.09)・最大85%混合。適性の高い草地では候補位置・ID・出現・丈・幅・yawを維持し、乾きnoiseだけを抑える。新Sampleの草factorは(.16,.30,.030)、草の下地は(.070,.145,.016)、乾燥地表は(.36,.27,.12)とし、乾いた区域へ低地の緑を重ねない。道・岩肌の既存weightを保持する。

2window／18432候補、近32刃・遠24→12刃、Mesh・LOD距離・道端・風・影・normal補正を維持する。追加Texture／sampler／描画pass／通常readbackは0。v4の最大width／風を含む保守boundsをそのまま使い、丈短縮で過剰選別しない。

新Sampleは`assets/showcase/nature-grass-quality-v4/`、配布生成は`new-nature-grass-quality-v4-game.ps1`、確認は`eng/verify-nature-grass-quality-v4-sdk.ps1`／`eng/verify-nature-grass-quality-v4-browser.ps1`。共通試遊入口は`eng/play-nature-grass-quality.ps1`。結果・実画像・GPU費用は[進捗のv4節](../plans/nature-grass-quality-progress.md)へ記録する。Hi-Z／樹木カード／風Motion・Temporal・N3以後へ範囲を広げない。

## 草の性能工程・Population v6（2026-10-25）

v6は`RenderGrassWind.MaterialEntryPoint("indirect_quality_wind_perf")`で明示的に選ぶ。JSON field集合、Scene9／Web13／GBuffer package2、384byte parameter、32byte root、160byte instance、20byte indexed-indirect引数は保持する。旧v1〜v5の配置・canonical JSON・生成Computeを変更しない。v6のrootと区域・色のpaletteはv5と同じ。v6と旧材質の混用はVulkan／Webで拒否する。

compactionは64laneへ候補の連続区間を割り当てる。各laneが自区間の可視数を数え、64個の区間件数だけをprefix scanし、そのoffsetから元順でscatterする。最大96²候補の半帯を64laneへ分けるので、各laneは最大144候補。5個のprivate uintへ可視bitを保存し、scatter時に距離／視錐台判定を繰り返さない。世界Z/Xの安定順序を維持し、跨workgroupのatomic順序に依存しない。camera4＋light4の8リストと端数laneを維持し、v6で常に空の影3batchは全lane共通の分岐で引数を0件へ確定する。追加buffer／pass／bind groupはない。`_sperf`は段階比較用で、同じv6の影と旧tile単位scanを使う。通常Sampleの選択は`_perf`である。

影は主observerのXZ距離を使う独立した低費用の表現へ分離する。近景baseの先頭`min(indexCount,192)`個のindexだけを描き、近景detail／遠景base／遠景detailの影instance数は0とする。Sampleの先頭192indexは4segment×8刃。色は近32刃と遠12＋8刃（detail終了後12刃）を保持する。旧資料の遠24刃という記載と、v4保存製品の実Mesh12＋8刃の差は性能工程の進捗に記録する。影用indexは同じ所有vertex/index bufferのprefix viewで、別のCPU配置表やGPU資源を追加しない。

48m近景windowのSampleでは、影をrootから主observerまで12〜18mのsmoothstepで縮小する。根元は固定し、幅・丈を同じ係数で縮め、逆scaleの法線と既存の風を共有する。18m以遠のrootは影リストから除く。一般の寸法では`columns*spacingMm/48000`倍。色のcoverage fadeと影の縮小fadeが同じ関数であるという旧契約はv6には適用しない。これは影のcoverage mip／Temporalや遠景の接触影の保証ではない。草の根元の暗さ・地表の下地を保持し、木の影は変更しない。

新Sampleは`assets/showcase/nature-grass-performance/`、配布入口は`new-nature-grass-performance-game.ps1`、検証入口は`eng/verify-nature-grass-performance-sdk.ps1`／`eng/verify-nature-grass-performance-browser.ps1`。計測は`eng/measure-nature-grass-performance.ps1 -OutputDirectory <new> -CurrentReport <runtime-report.json>`で保存済みv2→v4→今回を同じChromeプロセスで実行する。`-ShadowReport <runtime-report.json>`を加えると影削減のみの段階を今回の前へ挿入する。比較用siteの変更はTick0固定・診断入口の`main.mjs`だけで、engine・game・WASM・WGSLは製品と同byte。各近遠warmup4／12sample、880×424を検査し、pass別とstage合計の中央値／p95・生query・CPU検証直後／10秒待機後を保存する。GPU clockそのものは未取得で、計測条件の差をShader高速化へ読み替えない。

最終の比較方法は、各製品の初期化終了から同じ10秒を待機して近遠を測る。`-SettleMilliseconds 10000`が既定。初期化直後の旧比較は0msとして原本を残し、同じ列へ混ぜない。最後の製品だけCPU検証直後と追加10秒待機後も測り、初期化・CPU負荷と経過時間による変動を分けて記録する。

shader1MiB／数値64MiB／Web transaction256MiB／診断4MiBを維持する。通常readbackは0、未使用instance領域のclearと独立camera／light選別・旧版保持・終了時回収を維持する。確認結果と性能・画質の採用判断は[性能工程の進捗](../plans/nature-grass-performance-progress.md)へ記録する。
