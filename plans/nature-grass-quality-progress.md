# N2 草の密度・形状・材質と時間品質

## v4 修正工程（2026-10-25）

[v4作業指示書](nature-grass-quality-workorder-v4.md)と元指示書§7に従う。証拠は `artifacts/instant-game-nature-grass-quality-v4-20261025/`。**乾いた区域・草地の彩度の修正を実装し、指定した主要経路を確認済み。写実品質・subpixel時間品質・安定した全frame60FPSは未受理。** commit／push／branch切替／既存未commit変更のrevertは行っていない。

### 変更と互換

旧Population v1〜v4の出力を保ち、区域対応を明示Population v5へ分離した。新Sampleは `assets/showcase/nature-grass-quality-v4/`、配布生成は `new-nature-grass-quality-v4-game.ps1`。世界固定2window／18432候補、近32刃・遠24→12刃、Mesh／幅／LOD帯／道端／64Hzの根元固定風はv3工程のまま。追加Texture／sampler／描画pass／通常readbackは0。

区域基準はworld X=32〜78m、高さ10〜22m、max-axis rise=250〜600permilleを0〜1000へ線形化し、その最大値を乾燥度rにする。GPU配置と独立CPU参照は同じ整数mm・高さ三角形・rise式。地表Surfaceは同じ閾値と共有式をworld座標と地表normalへ適用する。Surfaceは既存の補間normal／float32、配置は整数三角形／量子化なので境界の微小差まで同画素一致とは主張しない。[契約のv5追記](../spec/nature-grass-quality-v1.md#v4作業指示書の区域回復population-v52026-10-25)を参照。

出現thresholdへ `(1000-r*9/10)/1000`、丈へ `(1000-r*7/10)/1000` を掛け、完全に乾いた区域では従来比10%の出現threshold・30%の丈へ下げる。乾きbyteは `max(旧noise*2/5,r*255/1000)`。草地では位置・出現・丈・幅・向きがv4のままで、乾きnoiseを減らす。草factorを(.16,.30,.030)、下地を(.070,.145,.016)、乾いた地表を(.36,.27,.12)へ。低地の緑は乾いた区域へ重ねず、道・岩肌のweightは維持する。

最終SDK `sdk-c` は33profile／1252payload、manifest SHA256 `fede43297d44f3007d4cddd91212664a031c780f4849651826b01dc4a405bad1`。旧Sample42file・直前SDK1237payload・新SDK内の旧preset541payloadの同byteを確認した。旧4版のScene9 canonical／DPV・GBuffer package2、Web13・予約ID拒否を確認。旧rootはv1／v2の保存7word全値、v3／v4の保存8word全byteが一致し、旧4種類のCompute Sourceも同byteだった。この互換確認は先行SDK-bで一度行い、その後の変更はv5専用Surface式だけなので成功済み確認を繰り返さない。`final-audit-c.json`／`legacy-read.json`／`legacy-format-note.json`／`legacy-web.json`。

### 画像と自己評価

v4の固定Tick0・1920×1080・同camera／照明／露出／色処理・Historyなしの画像を `matched/v4/{near,middle,far,window-move}.png` に保存した。中景(-36,12,-36)、移動後X=-32.5、Far(-75,32,80)。旧Far camera(-100,70,110)も従来入口のまま保存。旧v1〜v3は前工程 `matched-cost` の同条件画像を同byteで再利用し、再撮影による条件差を増やさない。条件と出所は `matched/v*/conditions.json`／`reused-captures.json`。

4世代の並列PNGは `comparison-{near,middle,far,window-move}.png`（7680×1144、native画素を無変更で横結合）、閲覧用索引は `comparison-overview.png`。実近景・中景・遠景・短い移動をnative等倍でも閲覧した。実写参照は初回工程の `reference-meadow.jpg` と出典記録を再閲覧・継承し、ゲーム素材へ取り込まない。

右奥の丘が茶色に戻り、草地／乾いた斜面／道の区域差を確認した。草地の灰色がかりが軽減し、近景の左右の厚みと中景・遠景の面はv3の水準を維持した。固定画面領域の草pixel数は左右119403／146523、63.1762%／62.3502%でv3と完全同数。補助数値だけで画質を判定しない。移動で直線的な窓端の切れ目は目立たなかった。

大きな株の根元の反復、中景proxyの三角形、細い輪郭のざらつき、樹木カードの縞は残る。実写の薄い葉・透過・自然な重なりとの差も残り、写実品質は制作中・未受理。観察／確定したSource挙動／原因仮説は `authoring-observations.md` へ分けて記録した。

### 確認と失敗原本

最終 `consumer-c` はSourceなし・独立3空NuGet／CLI cache・空EM_CACHEからCoreCLR／NativeAOT／LLVM WASMを生成・Buildし、各125条件（Host31＋Scene94）成功。9game C#／Engine ProjectReference0／7DLLを維持。Host保存／PCM同byte、WASM Scene数値差0。最終対象Buildは警告0・error0。`consumer-c/report.json`／`runtime-report.json`。

両Windows各180Present・W/S／横・Far移動75frame、renderer450/450・presenter23/23・handle9/9回収。全18432rootがCPU一致し、乾燥区域を含む複数cameraで重なり24320root一致。色／影各4Indirect、選別前後のColor・Depth・ID・影完全一致。不正候補の旧画像保持、風だけでID350823pixel／影96301texel変化しroot／instance／引数不変。両Runtime12PNG組は同byte。`windows-c`／`core-summary.json`／`native-summary.json`。

実Chrome／Intel gen-12lp・fallback false、880×424で23描画＋Scene94条件成功。重なり27994root一致、Far草26752pixel、風だけで影96459texel変化・root／instance／引数不変、選別前後の色・影一致、拒否後の画像保持、GPU0／audio closed。既存のtrusted canvas／Space／Verify／Dispose入口を一度使用した。OS物理deviceの検証ではない。`browser-c/driver/report.json`／`browser-c/browser/005-browser-disposed.json`。

各RuntimeのCook SPIR-V38file・最大34016byte、Population GPU buffer24200488byte、1024slot診断1343648byte。shader1MiB／数値64MiB／Web transaction256MiB／診断4MiBを維持した。

初回Buildの誤ったregion参照と既存出力先拒否、先行SDK-b／consumerの純粋Surface式でのint cast拒否を保持。修正はv5専用Surfaceを同じ閾値のfloat32式へ直すもの。CPU事前94条件後、新SDK-cで未成功だった配布確認を実行した。互換probeのAOT設定継承・旧配列／Base64読取の失敗も原本を残し、入力形式に合わせて読取側だけ直した。fixture許容値・上限は緩めていない。

上限・window・buffer構成を変えていないため、追加のGPU端数／最大等5条件は繰り返さず、変更区域を含む複数cameraの全root照合に絞った。入力経路に変更がないため独立trusted14の移動suiteも再実行しない。全旧回帰・clean clone／CI・他OS／GPU・物理device・長期全frame評価は今回の通常確認範囲外。

### GPU時間とHi-Z判断

warmup4／近遠各12sample、GPU stage合計の中央値／p95、ms。CPU・queue／compositorを含む全frame時間ではない。別run間のclock／競合等は制御しておらず、速度比の証明には使わない。最初の測定を再測定の良い値へ置き換えない。

| Runtime／条件 | v3 近景 | v4 近景 | v3 遠景 | v4 遠景 |
|---|---:|---:|---:|---:|
| CoreCLR／RTX4070 Laptop・1920×1080 | 6.197056／7.105728 | 4.400480／33.612288 | 3.833888／5.438464 | 3.971808／4.368256 |
| NativeAOT／同GPU・同extent | 4.315840／4.732224 | 4.055968／32.785184 | 3.568000／4.030944 | 3.539808／3.639424 |
| Chrome／Intel・880×424、通常検証直後 | 25.231360／25.821184 | 29.425664／31.522816 | 30.408704／31.653888 | 31.588352／36.896768 |

Chrome通常値は悪化し、Native近景p95にも大きなsampleがある。原因は未確定で、v3の別条件の同process・Tick0限定比較15.532／13.304msとは置き換えない。今回は小規模の区域修正なので追加A/Bを増やさず、通常値と全sampleを保持する。

Chrome近景の配置中央値0.262144ms、compaction3.014656ms、Shadow10.682368ms、GBuffer7.012352ms。camera側Hi-Zだけでは独立した影casterの費用を解消できない。遮蔽率・Hi-Z生成／走査の費用は未測定で、今回Hi-Zを必須とは判断せず、raster／proxyと計測条件の切り分けを残す。安定60FPSは未達。

### 試遊と残務

`pwsh -NoProfile -File eng/play-nature-grass-quality.ps1 -Runtime CoreCLR`／`NativeAOT`、既定WASMは `http://127.0.0.1:8871/`。最新 `consumer-c` に固定し、実公開先とSDK hashを `play-entry.json` で照合した。総括は `completion.json`。

終了済みの今回専用export中間物2領域とChrome profile、検証Temp2領域を整理した。Build log／binlogを同byteで保存した上で、論理4477619658byteを回収（`cleanup.json`）。失敗SDK・製品・原本、旧runと共有cacheは保持した。

次は既存Backlogの樹木カード縞・草proxy／根元の反復・coverage mip／subpixel、風Motion／Temporalと費用条件。Hi-Z、streaming、N3以後／49カテゴリ、写実品質・安定した全frame60FPSの未達を継続する。今回それらの機能を追加しない。

## v3 修正工程（2026-10-25）

[v3作業指示書](nature-grass-quality-workorder-v3.md)と元指示書§7に従う。証拠は `artifacts/instant-game-nature-grass-quality-v3-20261025/`。**実装・指定した主要経路の確認を完了。写実品質・subpixel時間品質と全frame60FPSは未受理。** commit／push／branch切替／既存未commit変更のrevertは行わない。

### 変更と互換

旧Population v3の結果を保つため、新しい被覆を明示Population v4へ分離した（作業指示書v3とは別のversion）。近0.5m／48m・遠2m／192mの世界セル固定2window、最大18432候補、95% jitter・整数noise・64 yaw／鏡映を維持する。出現thresholdは道移行帯外85.15625〜100%。noiseを主に丈・乾きへ残し、幅variationを700〜1400permille、近景横scaleを丈×variation×1.35にする。

道の半幅2.6m、縁noise約±0.64m、0.8mの移行帯、丈80〜100%へ変更した。旧v3の広く低い道端が右側の被覆を失わせていた。近景は太いbase16＋細いdetail16の32刃、detail9〜14m／全体18〜20.25m。遠景は丈と独立した横scale3.04〜3.88・縦0.6倍で、24刃を株内6×4へ分散する。2segment・96三角形/株で旧v2の128三角形/株より25%少ない。遠景detail12刃は35〜50mでfadeし、以遠はbase12刃、全体は72〜84mでfadeする。近遠は10〜18mで重なる。

v4 compactionはbatchが属する半分の候補だけをscanする。未使用だった384byte parameterのword51へ遠景detail終端を入れ、完全fade＋保守半径の外側で当該batchを除去する。作者のnamed `farBand` uniformと主observerのSurface式を色／影へ共通適用する。最大風・幅・セル進入を含むwindow marginをC#／Webで検査する。CPUから株表・可視件数を送らない。

草の下地を葉群の暗部に近づけ、既存64×64 Data textureへ短い繊維／勾配を生成して既存mipで平均化する。道／岩のnormal強度は抑える。追加Texture／sampler／passは0。根元固定の風・64Hz時計／256秒周期・移動gustは前工程のまま。契約は[仕様のv4追記](../spec/nature-grass-quality-v1.md#v3作業指示書の被覆改善population-v42026-10-25)。

新Sampleは `assets/showcase/nature-grass-quality-v3/`、SDK生成は `new-nature-grass-quality-v3-game.ps1`。最終 `sdk-cost` は33profile／1237payload、manifest SHA256 `1bc4e09a11d72ac7c4d3fe381d6069776d374b4226a3be9bd01b5cff8ad05ed3`。旧Sample28file・元品質SDK1207payload・直前SDK1222payload・旧preset526payloadの同byteを確認した。旧v1／v2／v3のScene9 canonicalとDPV／GBuffer package2を読み、旧v3の全rootは前工程の保存値とも同byte。旧Web13の読取・予約ID拒否を維持する。`final-audit.json`／`legacy-read-cost.json`／`legacy-web-cost.json`を参照。

### 画像・制作判断

同じ近景・中景・Far・短い移動を3世代で撮り、`matched-cost/v{1,2,3}/{near,middle,far,window-move}.png`へ保存。全て1920×1080、Tick0、同じ照明／露出／色処理、Historyなし。中景は(-36,12,-36)、yaw.68／pitch-.18、移動後はX=-32.5。Farはv2の(-75,32,80)に揃え、旧v1の(-100,70,110)も `far-v1-camera.png`として3世代を追加撮影した。旧製品のC#／Cookを最終executorで描画し、条件は各 `conditions.json`へ記録する。

並列PNGは `comparison-cost-{near,middle,far,far-v1-camera,window-move}.png`（5760×1144、各画像のnative画素を無変更で横結合）。`comparison-cost-overview.png`は閲覧用縮小索引。近景・中景・遠景と移動後をnative等倍で閲覧した。実写参照は初回工程の `reference-meadow.jpg`／出典記録を継承し、素材へは取り込まない。

近景は道の両側がv1以上に覆われ、v2で広かった右の空白が減った。固定画面領域の補助集計では、草pixel率は左 v1 46.14%／v2 37.81%／v3 63.18%、右51.17%／25.13%／62.35%。画質合否をこの数値だけで判定しない。旧28m区画の直線的な切れ目がなく、中景の低い葉群と草の下地がつながる。window重なりのroot一致とfade後の進入余白を維持し、短い移動でwindow端の出入りは目立たなかった。

大きい根元の反復、遠景proxyの三角形、細い輪郭のざらつき、樹木カードの縞は残る。全距離の自然な時間品質・写実品質を合格扱いしない。観察と原因仮説、各不採用案は `authoring-observations.md`へ分けて記録する。

### 確認と失敗原本

最終 `consumer-cost` はSourceなし・独立3空NuGet／CLI cache・空EM_CACHEからCoreCLR／NativeAOT／LLVM WASMを生成／Buildし、各121条件（Host31＋Scene90）成功。9game C#／Engine ProjectReference0／7DLL。Host結果／保存／PCMは同byte、WASM Scene数値差0。対象Buildは警告0・error0。記録は `consumer-cost/report.json`／`runtime-report.json`。

`windows-cost` の両Runtimeは各180Present、W/S・横移動・Far自由移動・中景移動75frame、renderer450/450・presenter23/23・handle9/9。全18432rootがCPU一致、複数cameraの重なり27108root一致。色／影各4Indirect、選別あり／なしのColor・Depth・ID・影が完全一致。風だけでID350921pixel／影100965texel変化し、root／圧縮instance／引数は不変。不正候補後の旧画像保持も成功。両Runtimeの12PNG組は同byte。

実Chrome／Intel gen-12lp・fallback falseで23描画＋Scene90、重なり30380root一致、Far草27209pixel、風だけで影100708texel変化・root／instance／引数不変、拒否後の画像保持、GPU0／audio closed。独立したtrusted入力14条件で右drag・W/S往復・横歩行・Far cell越え／Q/E・保存復元・Pause・終了を確認。入力はCDP Inputのbrowser-generated isTrustedで、OS物理deviceは未確認。`browser-cost`／`trusted-input-cost`を参照。

配布DLLの95²端数×2／96²最大×2／小window／全除外／負高さのGPU5条件も全root・安定順序・引数範囲・セル越えの重なり一致、全owner GPU0。`compute-edges-cost.json`。配置buffer24,200,488byte、1024slot診断1,343,648byte、各Runtime38 SPIR-V・最大34016byte。shader1MiB／数値64MiB／Web transaction256MiB／診断4MiBを維持する。

失敗原本を保持した。sdk-aはexport中の入力変更検知、sdk-b／game-aは65文字entry拒否（最終63文字）。8枚葉の `windows-c` は点在感が残り不採用。24枚葉・48刃近景の `sdk-final` 候補は、右側被覆不足とChrome25.36／28.97msで不採用とし、32刃・道端・遠景detail範囲を修正した。最初のSource-free WASMはNode18の親path lstat EPERMで失敗し、成功したWindowsを繰り返さず同じSDKのWASMだけ新空cache・sandbox外で再確認した。最終 `consumer-cost` はこの既知のsandbox制限を避けて3形式を一度確認した。失敗Source／obj／stdout／stderr／binlog、途中SDK・製品と画像を残し、許容値・上限・解析器を緩めない。

### GPU時間・費用判断

従来と同じwarmup4／近遠各12sample、GPU stage合計の中央値／p95、ms。GPU stageはCPU・queue・compositorを含む全frame時間ではない。最初の測定を良い再測定へ置き換えない。

| Runtime／条件 | v2 近景 | v3 最終 近景 | v2 遠景 | v3 最終 遠景 |
|---|---:|---:|---:|---:|
| CoreCLR／RTX4070 Laptop・1920×1080 | 3.588608／3.956128 | 6.197056／7.105728 | 3.426816／3.765856 | 3.833888／5.438464 |
| NativeAOT／同GPU・同extent | 3.551168／27.900608 | 4.315840／4.732224 | 3.291456／5.269600 | 3.568000／4.030944 |
| Chrome／Intel・880×424、通常検証直後 | 15.204352／15.990784 | 25.231360／25.821184 | 15.204352／15.794176 | 30.408704／31.653888 |

修正後もChromeの通常記録は歴史値から増え、Shadow以外のSky／Tone／Lightingも一様に重かった。この差を切り分けるため、保存済み旧v2と最終v3を同じChrome processで順に測る限定A/Bを追加した。製品のengine／game／WASM／WGSLは同byteの私有site copyで、変更は `main.mjs` の診断入口と起動時Tick0固定だけ。両者880×424、同じ近遠camera・照明、各warm4/sample12、各終了GPU0／audio closed。`paired3-provenance.json`／`paired3-timing.json`へ全sampleを保存する。

| 同一process・Tick0の限定A/B | 旧v2 中央値／p95 | 最終v3 中央値／p95 | 中央値の増分 |
|---|---:|---:|---:|
| 近景 | 14.745600／15.794176 | 15.532032／16.580608 | 5.33% |
| 遠景 | 11.403264／12.648448 | 13.303808／14.090240 | 16.67% |

同条件A/Bの近景compactionは2.097152→1.638400ms、影5.701632→5.898240、GBuffer2.686976→3.735552。走査範囲／LOD変更と被覆増量を合わせた費用であり、scan単独の速度比とはしない。通常検証の25.23／30.41msと限定A/Bの15.53／13.30msは、計測前CPU検証・経過clock等の条件が異なる。GPU clock／競合の実測で原因は確定しておらず、通常記録と絶対性能未達を消さない。診断入口の最初の2回はcaptureラベルと未作成AudioContextのfixture不具合で停止したため、その原本を保持し、入口だけを修正した。最終fixtureでは各製品1回の対応比較を保存した。

この限定比較では被覆を増やしながら近景の大幅な費用増を抑えたが、遠景増分・通常検証負荷・安定60FPSはBacklog。Hi-Zは今回追加しない。camera側Hi-Zだけでは独立した影casterの費用を解消できず、現時点ではLOD／proxy・rasterと計測前負荷の切り分けを優先する。遮蔽率とHi-Z生成／走査費用は未測定。

### 起動・残務

`pwsh -NoProfile -File eng/play-nature-grass-quality.ps1 -Runtime CoreCLR`／`NativeAOT`、または既定WASM（Web8865）。最終 `consumer-cost` の製品に固定し、`play-entry.json`で実公開先のSDK hashを照合した。総括は `completion-cost.json`。専用export中間物5領域・終了済みprofile・3つの検証Temp等、論理8,476,312,305byteを整理した（`cleanup-v3.json`）。失敗原本・途中SDK／製品・旧runは保持する。全旧suite・clean clone／CI・他GPU／OS・OS物理input・長期全frame評価は今回の通常確認範囲外。樹木カード縞、proxy形状・coverage mip／subpixel、風Motion／Temporal、Hi-Z、streaming・N3以後／49カテゴリを継続する。

## 初回制作の記録（以下は各時点の履歴）

2026-10-24。[作業指示書](nature-grass-quality-workorder.md)に従う制作。契約は[草品質v1](../spec/nature-grass-quality-v1.md)。既存の未コミット変更を保持し、commit／push／branch切替は行わない。

## 実装

Population v2の最大56×56候補、48刃の湾曲clump、粗いLODの幅、seed由来の株色・根元の暗さ／先端の明るさ・Emission、地表色、区画端fade、移動gustと株位相を追加する。v1／Scene9／Web13／package2を維持し、新しいSample／SDK生成・試遊入口へ分離する。上限や検証の許容値を緩めない。

## 制作観察

証拠rootは `artifacts/instant-game-nature-grass-quality-20261024/`。実写写真は[Pixnioの草地](https://pixnio.com/media/grass-plants-grass-herb-plant-field)を取得し、`reference-meadow.jpg` と観察・出典を保存した。素材としてゲームへ取り込まない。写真では刃の交差、傾きと湾曲、明暗差、根元の密な重なりを確認。浅い被写界深度の背景ぼけを、ゲームの遠景品質や時間品質の証拠には使わない。

- A／`windows-a/`：0.75m間隔への増量で裸地は減ったが、刃が柵に見え、配置区画の端が直線で途切れる。画質未受理。
- B／`windows-b/`：48刃の独立方向へ変更。平面の櫛は解消したが、湾曲不足で筒状の株に見えたため、そのまま完成扱いせず根元半径と前傾を修正する。

詳細な観察・原因仮説・画像は `authoring-observations.md` へ残す。機能・性能・画質の結果は別々に判定する。

## 確認と証拠

新Sampleは56×56候補・0.5m間隔、28m四方、2325有効株。近景は48刃／株、名目192刃/m²（道・区画端fadeを除く）。旧版の64m四方・227株とは密度だけでなく配置範囲も異なる。刃は丈・幅・向き・前傾をhashから固定し、根元固定のGPU風と同じ逆Jacobian法線を色とmasked影へ適用する。色はseed／root ID、根元AO近似・先端明度・刃差・乾き色と少量Emission。地表色も合わせた。

最初の配布SDKは33profile／1207payload。Sourceなし、独立した空NuGet／CLI cacheと空EM_CACHEから3Runtime各106条件（Host31＋Scene75）、両Windows各180Present・W/Sを含む65移動frameを確認。選別有無のColor／Depth／ID／影が完全一致し、風Tickだけで輪郭・影が変わり、root／圧縮instance／引数は不変。不正候補後の旧画像保持とrenderer442/442・presenter23/23・handle9/9の回収も成功した。

実ChromeはIntel gen-12lp／fallback false。23描画＋Scene75、trusted入力12条件（右drag、W/S、近遠、保存復元等）、GPU0／audio closed。GPU配置の55²端数、56²上限、単体、全除外、負の高さ5条件も全root一致・安定順序・引数範囲・終了GPU0。

最終レビューで旧v1の予約域を候補数まで縮めてしまう抜けを発見し、v1は常に1024、v2はcapacityを予約するよう修正した。旧Web13の実packetをそのまま受け入れ、v1のpadding ID1024だけを変えると拒否するJS検査も成功（`legacy-web.json`）。専用CPU拒否テストを加えた最終SDKの結果は後記の最終記録へ残す。

初回NativeAOTは、短いPATHからVS Installerが欠け、`vswhere.exe`のエラー文がlinker pathへ混入して失敗した。検証器のPATHへ既存Installerディレクトリを追加し、成功済みCoreCLRは再実行せずNativeAOT／WASMを続行した。`consumer/`の失敗stdout／stderr／binlog、`consumer-remaining/`と統合`verified-consumer/report.json`を保持。CのShader入力二重登録、Eの64文字超entryも作者コードだけを修正し、原本を保持した。予算・許容値・baselineは変更しない。

旧Sample14file、旧SDK1192payload、最終SDK内の旧preset496payloadが同byteであることをSHA256で確認した。3RuntimeのCook SPIR-Vは各38file、最大34016byte。shader1MiB／数値64MiB／Web256MiB、配置診断4MiBを維持する。最大候補の診断は4,114,592byte、SampleのPopulation GPU bufferは4,132,136byte。

## GPU時間とHi-Z判断

同じwarmup4／近遠各12sampleのGPU stage合計。中央値／p95、単位ms。先行品質SDKの最初の計測を置き換えず保持する。

| Runtime／条件 | 直前N2 近景 | 品質SDK 近景 | 直前N2 遠景 | 品質SDK 遠景 |
|---|---:|---:|---:|---:|
| CoreCLR／RTX4070 Laptop・1920×1080 | 3.270816／4.949184 | 3.864928／4.042464 | 2.760704／5.096832 | 3.015040／3.760960 |
| NativeAOT／同GPU・1920×1080 | 2.522784／3.772064 | 4.535296／4.859168 | 2.892800／3.767456 | 2.798688／3.169376 |
| Chrome／Intel・旧1088×520→新1032×496 | 24.707072／37.158912 | 16.449536／17.104896 | 24.379392／28.377088 | 7.536640／10.616832 |

Native driverRaw2559803392。WebのCSS native extentは両方1207×579で、既存transaction予算に収めるactual extentが変わった。密度・形状・配置範囲・別runのGPU状態も異なるため、同一画質の速度比とはしない。stageSumの範囲は両Web記録で一致し、queue gaps／map／compositor等を含まない。全frame・安定60FPSは未認証。

品質SDKのNative診断後allocationBytesは348,156,336byte（画像・明示診断readback等を含む総量で、数値buffer64MiB上限とは別）。Web peak logical GPUは147,613,744byte。Chrome近景の配置0.065536、compaction0.589824、影4.325376、GBuffer raster4.063232ms。

現時点でHi-Z必須とは判断しない。Nativeの代表stageは約4.5msで、Chromeは密度増量後も影・raster・照明の費用があり、camera側のHi-Zだけでは独立した影のcaster費用を解消しない。遮蔽率やHi-Zの実費は未測定なので採用効果を断定せず、影／材質・頂点費用と残る画質を先に改善する判断材料とする。

## 画像と自己評価

証拠root以下の先行品質SDK：`windows/CoreCLR/near.png`、`far.png`、`mouse-move.png`、`patch-after.png`、`walk-back.png`。NativeAOTも同じ構成。Chromeは`browser-check/browser/001-near.png`、`002-far.png`、`003-mouse-move.png`、実入力画像は`trusted-input/evidence/`。近景は1920×1080のnative等倍、Webもactual extentで実画像を閲覧した。

孤立した櫛・柵から、道の両側に密に重なる湾曲した葉群へ改善。根元の暗さ・葉の方向差と色差、区画端のfadeを認める。一方、同型の株と道端の規則性、遠景で地表だけになる範囲、控えめな逆光、細い輪郭のaliasingが残る。写真だけで風の自然さを認定しない。**機能の主要経路は確認できたが、写実画質と時間品質は制作中・未受理。** 全256mの地形を草原化したという成果ではない。

## 最終記録

旧v1予約域を維持した最終SDKも33profile／1207payload。manifest SHA256は`c9431998d21fa245d91a1f4ccaecb35efe2958c4aeab4085bcb909bc219d80fe`。Sourceなし・3つの独立した空NuGet／CLI cache・空EM_CACHEからCoreCLR／NativeAOT／LLVM WASMを生成・Buildし、各107条件（Host31＋Scene76）が成功。9game C#／Engine ProjectReference0／配布7DLL限定。Host結果／保存／PCMのSHAは3Runtimeで一致し、WASMのScene比較も成功した。

最終両Windowsも各180Present・65移動frame、選別有無のColor／Depth／ID／影完全一致、風Tickだけの輪郭・影変化とroot／instance／引数不変、不正候補後の旧画像保持。renderer442/442、presenter23/23、handle9/9。最終Chromeは23描画＋Scene76、trusted12条件、終了GPU0／audio closed。55²端数・56²上限・単体・全除外・負高さのGPU5条件も全root一致・安定順序／引数範囲・終了GPU0。最後の入力検証器は絶対path二重結合で開始前に失敗したため、path処理だけを修正し、入力確認のみ再実行した（`gpu-final-v2-driver.log`／`last-input-driver.log`）。

最終Buildは警告0・error0。追加の互換読取probeは最初にReflection JSONを使いIL2026／IL3050で拒否されたため、fixture出力をUtf8JsonWriterへ修正してそのprobeだけ再実行。旧Population v1を含むScene9のcanonical byte一致、旧DPV／GBuffer package2の読取が成功した（`legacy-read.json`）。旧Web13 packetの受入とpadding ID拒否は`legacy-web.json`。失敗したfixture Source・Build logを保持し、解析器を無効化していない。

最終の対象Engine source9file・Sample14fileと配布snapshot／presetは完全一致（`final-audit.json`）。旧配置Compute Sourceも同byte。旧Sample14file／元SDK1192payload／旧preset496payloadの不変を再確認した。最終shaderも各Runtime38 SPIR-V、最大34016byteで上限内。

互換guardを加えた製品での追加計測は次の通り。形状・材質・配置・風Shaderは先行計測と同じで、前表の最初の計測を消したり良い方へ置き換えたりしない。

| Runtime／同じwarm4・各12sample | 最終近景 中央値／p95 ms | 最終遠景 中央値／p95 ms |
|---|---:|---:|
| CoreCLR／RTX4070 Laptop・1920×1080 | 3.758048／4.724544 | 2.037216／2.491264 |
| NativeAOT／同GPU・1920×1080 | 3.460512／4.200448 | 1.843840／2.470848 |
| Chrome／Intel・1032×496 | 15.728640／16.646144 | 8.912896／8.978432 |

run間の変動を含む限定GPU stage測定であり、CPU・queue・compositorを含む安定60FPSの認証ではない。Hi-Zについての判断と未測定範囲は前節のまま。

最終の近景／遠景／移動／S後退は証拠rootの`windows-v2/CoreCLR/{near,far,mouse-move,patch-after,walk-back}.png`（NativeAOTも同様）。Chromeは`browser-check-v2/browser/{001-near,002-far,003-mouse-move}.png`、trusted入力画像は`trusted-input-final/evidence/`。最終表示の見た目も前節と同じ限定改善で、写実・自然な時間品質は未受理。

最終集計は`completion-v2.json`、Sourceなし実行記録は`consumer-v2/report.json`／`runtime-report.json`。先行結果は`completion.json`と各stageへ保持。今回生成したSDK-a/bと5つのexport中間物・3つの検証Tempだけを整理し、合計11,620,322,849byte論理を回収した。旧run・他worktree・既存未コミット変更は整理しない。失敗Sourceとログ、SDK-c／先行・最終SDK、生成ゲーム／実行製品と証拠は保持する。

試遊は`pwsh -NoProfile -File eng/play-nature-grass-quality.ps1 -Runtime CoreCLR`、`NativeAOT`、または既定WASM（Web8853）。最終consumer-v2に固定する。全旧回帰・新規clone／CI・他GPU／他OS・長期全frame性能認証は通常確認の範囲外のため実行せず、Motion／Temporal AA・Hi-Z・樹木修正等は今回の対象外として残す。

## 既知の問題と次

樹木カードの `sin(uv.x*91…)` による縞、写実的な植生素材・物理的な葉透過、coverage mip／subpixel時間品質、風Motion／Temporal AA、impostor、Hi-Z、広域草地／streaming、接触、N3以後と49カテゴリ・全frame60FPSは継続する。

## v2 修正工程（2026-10-25）

[v2作業指示書](nature-grass-quality-workorder-v2.md)に従う。証拠は `artifacts/instant-game-nature-grass-quality-v2-20261025/`。既存未コミット変更と旧Sample／SDKを保持し、commit・push・branch切替・revertは行わない。契約は[Population v3追記](../spec/nature-grass-quality-v1.md)。

### 配置・不規則さと制作判断

Population v3は近景0.5m／48m四方と遠景2m／192m四方の2window、96²×2＝18432候補。cameraを間隔でfloorした世界セルをGPUで列挙し、world cellとseedからID・95% jitter・丈・幅・乾き・64方向yaw・鏡映を決める。8m整数bilinear noiseで密度／丈／道端を変え、道の縁1.4mの移行帯で背と出現率を落とす。毎frameは従来の384byte parameterを更新し、CPUから株表や可視件数を送らない。

近景48刃（base16＋detail32、名目192刃/m²）、遠景16刃（8＋8、名目4刃/m²）。detail9〜15m、近景15〜19.5mで減り、遠景は12〜18mで増え72〜84mで減る。地形外は除外する。最大風・株幅とセルが入る位置を含めたmarginをconstructorとWebで検査し、window端で未fadeの株が入る定義を拒否する。地表の細かな明暗は作者側Surface式へ追加した。材質・根元AO・移動gustの基本モデルは前工程を再利用する。

最初の8192候補／遠景8刃（`windows-a`）は近景から中景への切替が早く疎だったため不採用とし、48m／192m・遠景16刃へ広げた。`windows-b/CoreCLR/{near,far,middle,mouse-move,window-move}.png`をnative等倍で閲覧し、旧28m区画の直線的な切れ目がなく、中景とFarにも株が続くことを確認した。丈の突出・株幅・向きの違いは改善したが、遠景の疎な株立ち感、細い輪郭のざらつき、樹木のカード縞は残る。**写実画質・自然な時間品質は未受理。** 実写参照と観察／原因仮説は証拠rootの`authoring-observations.md`へ記録する。

新Sampleは`assets/showcase/nature-grass-quality-v2/`、配布入口は`new-nature-grass-quality-v2-game.ps1`。旧品質Sample自体も保持する。新Far cameraは(-75,32,80)mで、旧(-100,70,110)mから変更した。高い俯瞰だけで草の帯を判定しないための変更であり、旧Farとの同条件の速度比にしない。

### 主要確認と失敗原本

SDK-cからSourceなし・独立3空NuGet／CLI cacheと空EM_CACHEでCoreCLR／NativeAOT／LLVM WASMを生成・Buildし、各117条件（Host31＋Scene86）を確認した。WASMのScene数値差0、Host保存／PCMの結果は3Runtimeで同byte。9game C#／Engine ProjectReference0／7DLLを維持する。記録は`consumer-final/report.json`／`runtime-report.json`。

`windows-final`の両Runtimeは各180Present、W/S・横移動・Far自由移動と中景の短い移動を確認。renderer450/450、presenter23/23、handle9/9。18432全rootのCPU一致、4指定cameraの全root一致と重なり19696株の完全一致、色／影各4Indirect call、選別有無のColor・Depth・ID・影一致、風のみのID158378pixel／影26667texel変化とroot／instance／引数の不変、不正候補後の旧画像保持を確認した。

配布DLLの追加GPU5条件（95²端数×2／96²最大×2／小window／地形外の全除外／負高さ）は、全root・安定順序・引数範囲・cell境界の重なりが一致し、全ownerのLive／Allocation0。1024slotごとの診断は1,343,648byte、全18432候補を一度に読む要求は4MiB上限で拒否する。`compute-edges.json`へ保存。旧v1／v2のScene9 canonical同byte・DPV／GBuffer package2読取は`legacy-read.json`、旧Web13の受入と予約末尾ID・v3安全域の拒否は`legacy-web.json`。

SDK-bのWASMはsandboxのEmscripten Node18が`C:\Users\tiger`のlstatをEPERMで拒否され失敗した。原本のstdout／stderr／binlogと生成Source・SDK・製品を`consumer-b`へ保持し、成功したWindowsを失敗として置き換えない。最終SDK-cは通常権限で3Runtimeが成功した。後者はセル進入offsetと遠景最大幅を含める安全域検査も加えた版。

最初の実Chromeは20条件まで進み、全root一致・重なり22061株一致・Far草7113pixelを確認したが、風テストがcameraを戻した後に同じ時刻を比較するfixture不具合で失敗した。`browser-final`の原本と最初の時間測定を保持し、テストの比較時刻を明示0秒／1秒へ修正する。描画実装と検証の許容値は変えない。修正した配布・Web確認の最終記録は後記へ追記する。

初回ChromeのGPU stage中央値は近17.039360ms。前工程の15.728640msから約8.3%増で、候補・配置範囲を広げた条件のため今回は遠景16刃を維持する。大幅悪化時の密度削減を回避するために値を取り直す扱いにはしない。配置0.131072／compaction2.293760／影6.488064／GBuffer2.949120ms。画質と負荷の判断、最終Native／Chromeの近遠・extent・p95は最終記録へ追加する。

### v2 最終記録

Webの風fixtureを0秒／1秒へ固定したSDK-dは33profile／1222payload、manifest SHA256 `c104e4d1a37c445fd9f0d2e2f413dfb19b5119b9be5c04b9eb6f4181aad149c5`。SDK-cと比較し、Sample14fileの変更は`web/main.mjs`のみ。Windows描画DLLとC#9fileは同byte。毎exportで再生成されるBrowser Runtime DLLのMVID／PDB pathは異なるが、781methodのIL・signature・参照を照合して一致した（`runtime-il.json`）。描画実装は変更せず、成功済みWindows描画を反復しない。影響するSourceなし・新しい空cacheのWASM生成／Buildと117条件、実Webだけを再確認した（`consumer-webfix`）。CoreCLR参照のHost保存／PCM・Scene参照と一致する。

最終実Chrome／Intel gen-12lp・fallback falseで23描画＋Scene86条件、全18432root一致・複数cameraで重なりの延べ22061root完全一致、風だけで影26685texel変化・root／圧縮instance／引数不変、不正ID拒否後の旧画像保持、GPU0／audio closedを確認した。`browser-webfix/browser/005-browser-disposed.json`へ保存。

独立したtrusted入力14条件で右drag・W/S・横歩行・Farで16m以上の自由移動とcell越え・Q/E・保存復元・Pause・終了を確認した（`trusted-input-retry`）。key13／pointer9はChrome CDP Inputによるbrowser-generated isTrustedイベントで、OS物理deviceの確認とは区別する。最初の入力用Chromeは起動中にnetwork serviceが落ち、ゲームへ到達せず`UI_WAIT undefined`で終了した。`trusted-input-final`の原本を残し、同じ製品・同じ基準の入力確認だけを新profileで再実行した。再試行は14条件成功、GPU0／audio closed。両profileはその検証のものだけを回収した。

旧Sample28file、元の品質SDK1207payload、SDK-d内の旧template／preset511payloadはSHA256で同byte。旧配置Compute codeを保持し、最終Engine source7fileと新Sample14fileは配布snapshot／presetへ一致する（`final-audit.json`）。Scene9／Web13／package2のv1・v2読取は前節の直接probeを継承する。最終Shaderは各Runtime38 SPIR-V、最大34016byte。配置GPU buffer24,200,488byte、明示診断1回1,343,648byte。shader1MiB／数値64MiB／Web transaction256MiB／診断4MiBの上限を維持する。

GPU queryは従来と同じwarmup4／近遠各12sampleのstage合計。中央値／p95、単位ms。

| Runtime／条件 | 前工程 近景 | 今回 近景 | 前工程 遠景 | 今回 遠景 |
|---|---:|---:|---:|---:|
| CoreCLR／RTX4070 Laptop・1920×1080 | 3.758048／4.724544 | 3.588608／3.956128 | 2.037216／2.491264 | 3.426816／3.765856 |
| NativeAOT／同GPU・1920×1080 | 3.460512／4.200448 | 3.551168／27.900608 | 1.843840／2.470848 | 3.291456／5.269600 |
| Chrome／Intel・旧1032×496→新880×424 | 15.728640／16.646144 | 15.204352／15.990784 | 8.912896／8.978432 | 15.204352／16.121856 |

初回Chrome17.039360／17.956864、遠16.187392／18.022400msも`browser-final`へ保持する。Web fixtureの時刻比較は計測後の検査であり、修正をGPU高速化の原因としない。初回と最終の差は別runの変動を含む。CSS native extentは1207×579、actual extentの縮小は同じtransaction予算へ受理世代＋候補を収めるための既存処理で、密度・範囲・Far cameraも異なるため同一画質の速度比とは扱わない。Native近景の27.900608msを外れ値として捨てない。CPU・queue・map／compositor等を含む全frame・安定60FPSは未認証。

Native診断を含むallocationBytesは368,316,560byte。Chrome最終のstage・pass別値とlogical GPU量は`completion.json`、生queryは各`gpu/`とbrowser reportへ保存した。初回のshadow6.488064msとcompaction2.293760msに対してGBufferは2.949120msで、camera側のHi-Zだけでは独立したshadow casterの費用を解消しない。遮蔽率とHi-Z実費は未測定であり、必須とは判断しない。自帯だけのscanや影／遠景の費用、coverage品質を次の判断材料とする。Hi-Zそのものは今回実装しない。

最終画像は証拠rootの`windows-final/CoreCLR/{near,far,middle,mouse-move,patch-after,walk-back,far-move,window-move}.png`（NativeAOTも同名）。12 PNG組は両Windowsで全て同byte。Chromeは`browser-webfix/browser/{001-near,002-far,003-mouse-move}.png`、実入力は`trusted-input-retry/{near,far,far-move,mouse-move,side-move}.png`。Nativeは実1920×1080、Web計測画像は880×424、入力画像は別viewportの816×456で閲覧した。区画端の直線切れとそろった上面・格子感は弱まったが、遠景の株立ち・aliasingと樹木カードの縞は残り、写実／時間品質は未受理とする。全旧回帰・clone／CI・他OS／GPU・長期性能は通常確認の範囲外、Motion／Temporal・Hi-Z・樹木／N3等は対象外のため実行しない。

総括は`completion.json`、互換・配布照合は`final-audit.json`。失敗Source／log／実行製品とstage-a/b sourceを保持し、今回作成のsdk-a/b・4つのexport中間物・3つのTemp cache・入力profileだけを整理した。論理10,174,856,853byte（`cleanup-total.json`）。旧run・他worktree・既存未コミット変更を整理せず、AGENTS.mdは冒頭以外の全byteを保持した。初回監査helperはWindows path区切りの比較で失敗したため、区切りだけ正規化し、元helperも保持した。

試遊は`pwsh -NoProfile -File eng/play-nature-grass-quality.ps1`（Web8861）、Windowsは`-Runtime CoreCLR`／`NativeAOT`。WASMはfixture修正後の`consumer-webfix`、Windowsは描画変更のない確認済み`consumer-final`へpinする。ローカル入口のpublication SHAと0／1秒fixtureが検証済み製品へ一致することも確認した（`play-entry.json`）。
