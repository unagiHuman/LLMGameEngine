# 反射の命中後・無効区間の不要計算削減

2026-10-09、描画制作10.74。10.73に続き、公開C#の条件付き評価でtraceの不要計算を削減する。仕様は[命中後trace契約](../spec/reflection-hit-skip-v1.md)と[汎用数値成分取得](../spec/numeric-shader-components-v1.md)。旧生成経路・step・厚み・bracket精密化・既存上限を維持する。

## 実装と公開契約

`WaterSceneReflectionOptions.SkipInactiveTraceWork`を既定falseの明示選択として追加し、Tidal Coveでtrueを選ぶ。各marchを`eligible && !found`の`When`へ接続し、命中後と対象外receiverでWorld位置、投影、donor depth取得・再構築、crossingとTakeを評価しない。step数、距離、厚み、roughness条件、同View donor／self exclusionは変更しない。`ReuseProjectedViewDepth`の有無どちらでも使える。

bracketが成立しただけではmarchを止めない。coarse hit後も先行bracketのrefinementを残し、より近いfine hitを採用する。refinementとfinal fineはalive=falseの後だけ省く。roughness、normal、origin、directionのcheckpointとconfidenceの有限性・範囲検査は条件付き範囲の外へ残し、全Uniform／Resource Bindingを検査する。未実行になった後続投影の数値結果を検査済みとは扱わない。

公開`ShaderGraphBuilder.Components<T>`／`Component`でFloat4／Noneの成分を型付きで取得する。stepのUVxy／rayDepth／Valid・candidate・takeのflagsを1つのFloat4として返し、When内部の式を範囲外へ漏らさない。成分取得を使うProgramだけIR27／`numeric-components-v1`を宣言する。Stage、型、意味、所有、整数index、保存とTarget能力を検査し、When／proof／outlined検査／ProjectWithDepth／ComputePair／Cubeと同居する。旧Temporal Surface IR26を保持する。

step packの再利用Native1件で、Tidalの反射は31→32Native。既存32Native、4096node、16重When、24Pass／4History、GPU資源・Uniform・所有保存の上限を維持する。新しい反射専用Backend分岐、Pass、Resource、Historyは追加しない。既定falseでは旧生成経路を使う。

## 代表確認

Windows CoreCLRのLive Buildは警告0／error0。新Productの純CPU91確認、小CPU／実GPU90確認、旧API10構成の比較84確認passed。

CPUはscalar／vector・並べ替え／繰り返し、caller／Inspect配列の隔離、型・意味・所有・範囲、Stage／明示Capability不足、JSON小数indexと旧schema混入、When内部漏出、未実行算術と常時Uniform検査、proof／outlined／投影Depth／pair／Cubeの共存を確認した。旧10構成のcanonical、生成Shader、Wrap、SourceMap、Manifestは前10.73製品と一致する。測定製品のCatalogはv72／Plan26、全7Target32,162bytesで32KiB内。現在ソースのCatalog v73へのmetadata追記を、このv72製品の実測へ合算しない。

小GPUでは旧inverse経路／投影Depth再利用の双方で、早いcoarse hitと先行bracket精密化、bracket-only hit、遅いhit、miss、対象外、画面外、roughness境界の記録とincident RGBが旧結果とbits一致。対象外でもzero normal／不正roughness／overflow roughnessは`COLOR_PASS_NONFINITE_RESULT`で拒否し、旧Revision・tensor・画面を保持する。6owner合計1,076／1,076・live0／allocation0、通常Drawの画像転送0を確認した。未対応Targetや一般の交差品質の認証ではない。

## 同一Productの1080p比較

RTX4070 Laptop／Windows CoreCLR、10.73の凍結ゲームSourceと新Sourceを新しい同一Live Productで逐次比較した。Shallows／Time6／Balanced可視16・反射8、各120共有Present、warm seq20〜120の101点。producer1920×1080、consumer1440×810 scaled、GPU query有効の短期比較である。

|項目|旧継続計算|条件付きtrace|
|---|---:|---:|
|全GPU中央値|19.138656ms|18.891200ms|
|全GPU p95|20.092192ms|20.274912ms|
|全GPU最大|21.398592ms|21.297664ms|
|反射中央値|4.776960ms|4.602880ms|
|反射p95|6.849536ms|6.583296ms|
|host Draw中央値|22.5417ms|22.6445ms|
|host Draw p95|26.5905ms|27.2149ms|
|host Draw最大|31.7892ms|39.8885ms|
|producer native peak|873,812,896bytes|同左|

反射中央値は約3.64%、全GPU中央値は約1.29%減。改善は限定的で、全GPU p95とhost Drawは改善していない。前工程の改善率を足さない。固定1920×1080 PNGの全RGBAは一致し、解像度・16 march／4 refinement・24Pass／4HistoryとVRAMを維持した。両runは通常readback／CPU画像転送0、producer807／807・live0／allocation0で正常回収した。明示Captureの転送を通常表示の0へ含めない。

BeachのCamera移動120frameは119回のCamera変更／480 parameter update、4Historyのgeneration各1／frame各121を保持して共有120Presentを完了した。High可視32／反射16も4frameの短期共有表示を完了した。両runで通常readback／CPU画像転送0、producerは移動807／807・High803／803、consumerは各25／25、discoveryは各76／76、export／NT Handleは各9／9、live／allocation／outstandingは0。Captureは診断として別に取得し、一般動画品質やHighの安定60FPSとは区別する。

反射Shaderは旧IR25／2,347node／31Native／SPV491,700bytesからIR27／2,747node／32Native／SPV509,444bytesへ変わる。Highは3,635node／32Native／SPV597,344bytesで既存上限内。逆復元と投影Depthの宣言22件自体は残り、選択されない命中後・無効区間の実行を省く。静的な式数の減少と混同しない。

原本は`artifacts/reflection-hit-skip/`。CPUは`components-cpu/results.json`、GPUは`focused-run-v2/report.json`、旧構成比較は`legacy/new.json`、1080p結果は[optimized-profile-comparison.json](../artifacts/reflection-hit-skip/optimized-profile-comparison.json)。[最終照合](../artifacts/reflection-hit-skip/completion.json)／Product19file／ゲームSource16fileのreceiptを保存し、旧Sourceは前10.73の最終Sourceに全file一致、新旧の差はPipeline.csだけと照合した。測定Productはv72の同一製品として保持した。そのBuild完了後に別セッション由来のVFX／Material／VulkanとCatalog v73の編集が現在ソースへ加わっているため、現在ソース全量を測定ビルドの原本や検証済み範囲とは扱わない。[PDB document checksum](../artifacts/reflection-hit-skip/built-source-checksums.json)は製品5assemblyのビルド時source hashを記録し、本工程のShader成分取得6fileとWaterSceneReflectionAuthoring.csの現在ソースが測定Productに一致することを照合した。現在checkoutのreceiptは後続overlayを含むことを明記する。

途中の失敗原本は保持する。初回小GPU fixtureは`SHADER_SYMBOL_DUPLICATE`で候補作成に失敗し、fixtureの登録方法を修正した最終runを採用した。CPU fixtureの旧schema23は必須policyキー不足が先に拒否されたため、妥当な旧Compute envelopeの1／9／24で新操作混入を検査する形へ修正した。productionの判定閾値や拒否を緩めて成功扱いしない。

## 残務と次

全GPU中央値18.89msで60FPSの16.67ms予算へは未達。命中後の削減は命中分布とGPU分岐に依存し、本Sceneの効果は小さい。残る反射先の逆復元・検査、Scene照明／raster、大気・雲の費用とhost外れ値を個別に検討する。step数や解像度を落とす品質選択と区別し、公開C#／Shader／Pass／Resourceで組み立てる方針を維持する。

長期60FPS、一般Scene／動画品質とLLM制作評価、完全owned保存容量、NativeAOT／SDK／他Target、全旧回帰／全GPU suite／Console全統合は本工程で認証していない。従来の保存容量残務を完了扱いにしない。
