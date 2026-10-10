# 水際・泡の時間品質 → Q4の反射・屈折・caustics

2026-10-08のユーザー依頼に従い、[Q3](foam-detail-q3-progress.md)の公開C#構成を維持して進める。[海の品質ロードマップ](ocean-reference-quality-roadmap.md)。

## 順序と今回の終了条件

1. 15mmの水膜閾値で頂点が切り替わる処理を連続な高さ／勾配へ変え、同terrainから画素の水膜coverageを合成する。泡／細波／照明の色変化に対する明示appearance confidenceを既存Temporalへ接続する。
2. 動くCameraの代表映像、対象API、直接関係する候補失敗／正常回収を確認する。成功済み全GPU suiteは繰り返さない。
3. 同Viewの水面receiverと水を除いたLayer donor、同shading Normalの反射／屈折、同波・Sun・地形の近似causticsを公開recipeへ接続する。初回反射／光学品質とphysical caustics・一般TIRを分ける。

Pass／Resource／History／Shader／保存の既存上限を増やさず、必要な同期と所有検査は共通の実行基盤を使う。大容量owned保存、全品質Console、一般広域海・完全砕波／透明spray・安定60FPSは今回の完成認証に含めない。実装／実GPU／品質の確認結果は各工程の完了後に追記する。

## 水際・泡の時間品質

`WaterFilmAuthoring`はwet/dryのGeometry高さと解析勾配を同world X/Zの地形から構成する。surfaceはgroundよりDrySeparationだけ下から滑らかに水面へ移り、画素coverageは同じ地形と実Geometry高さを読む。流体stateやwetnessの積分を変更しない。Color合成のcoverageは透明Depthではなく、独立した一般の公開契約である。

`TemporalAppearanceAuthoring`は幾何guideが受理したnearest HDR donorに対してだけ、現在／旧resolved HDRの差または作者のreactiveをconfidenceとして掛ける。追加Pass／Historyはない。泡粒子の前位置や旧raw appearanceを保存する処理ではない。

先行のCoreCLR Live v1は警告0／エラー0でBuildした。`time-source`の移動Runup Cameraを実1920×1080のproducer／1440×810に縮小した共有Presentで1,200 frame、固定step 1/60の20秒表示した。Camera変更1,199、4 Historyを維持、通常readback／CPU画像転送0、producer 703／703・consumer 23／23・NT handle 9／9、live／allocation／未回収ALC 0。producer peakは802.4082 MiB。実Captureを使った[映像](../artifacts/water-time-and-optics/time-video-v1/preview.gif)と[原本](../artifacts/water-time-and-optics/time-video-v1/live.json)を保存した。Captureを含むrunを通常FPSの測定に使わない。

15mmの不連続切替と色変化の旧像保持への対処は接続したが、固定格子の三角形・波frontの輪郭、泡粒子の追跡、一般の動画品質は完成認証していない。API／GPUのfocused数値結果は後段へ追記する。

## Q4接続で見つかった実行基盤の不足

初回`optics-video-v1`はgame側のinternal API呼出しでCompile拒否し、明示したgeometric Normalへ修正した。次の`optics-video-v2`はgame Compile成功後、Deferred G-bufferのMaterial Shadowに対する`GBUFFER_RESOURCE_STAGE_UNSUPPORTED tidalCausticSun`で候補を拒否した。いずれも0 frameでありQ4のGPU成功扱いにはしない。拒否原本を保持する。

Q4のcausticsには同frameのSun Shadowが必要なため、一般のDeferred MaterialでShadowを実行できる基盤を補う。宣言だけ受理してGuardを消すのではなく、Shadow／Geometry／Lightingの順序、Fragmentからの参照、Descriptor layout、所有と回収を接続して小型GPU確認する。

一般Material Shadowを実装し、同frameの全casterを一回描画、main／Layer／追加Lightingから同じmapを借用する。借用者のShadow描画は0。Geometry Compute→Shadow VertexとShadow Depth→Fragment／Computeの同期、成功SubmitのFrame hash／Projection receipt、単一所有と回収へ接続した。`material-shadow-gpu-v2`は独立PCF比較、caster移動・削除・再追加、Layer除外と全Scene caster、owned cold、低水準G-buffer→Lighting、未受理Frame／Projection拒否の33確認passed。冷たいCaptureはGPU profilingを開始しない既存契約なので、そこで空のtimingを「Shadow時間0」と読まない。実SceneのProfileでShadowを含むGeometry区間と重複計上無しを確認する。

`optics-video-v3`／`optics-check-v4`はgame Compile成功後、32 Native関数上限でSceneを拒否した。改良した診断は限度超過になった関数名`waterSceneReflectionOrigin`を示す。上限を増やさず、Cloud／Reflectionの宣言を整理する。causticsは同じ数値・guardのままcore10→9、6tap込み13→11 Nativeへ減らした。

## 対象API・実GPUのfocused確認

Windows CoreCLRのAPIはFilm／appearance40、Scene optics22、caustics31確認passed。Time GPUは19確認でFilm CPU double参照最大差2.38419e-7、appearance最大差1.19209e-7、消えるpatchの旧像棄却、失敗候補旧版保持、3owner計506／506の回収を確認した。causticsのNative削減後はCPU31・GPU18確認passed。flat／陸／夜／Shadow0／深度外／footprintとphase変化、独立double Jacobian、owned cold・候補失敗・回収を確認し、GPU比較許容は3e-4を維持する。

原本は[`time-gpu-v1`](../artifacts/water-time-and-optics/time-gpu-v1/report.json)、[`caustics-gpu-v2`](../artifacts/water-time-and-optics/caustics-gpu-v2/report.json)、[`material-shadow-gpu-v2`](../artifacts/water-time-and-optics/material-shadow-gpu-v2/report.json)。Scene opticsの初回fixtureはidentifier、Compute Uniformの意味、Material libraryの不足で拒否された。原本を保存し、実Sceneの成功結果やエンジン表現の完成と混同しない。

最終Scene opticsの`probe-v8`／[`optics-gpu-v4`](../artifacts/water-time-and-optics/optics-gpu-v4/report.json)は12確認passed。実反射hit502／miss1,802、water coverage650画素。独立donor RGBとのconfidence合成最大差6.82857e-8、coverage0の背景最大差1.90735e-6、半coverage誤差0、Snell方向fallback最大差2.53320e-7。owned302,952bytesのcold復元、coverage／Normal失敗候補の旧版保持、通常転送0、全回収観測のcreated＝destroyed／live0／allocation0を確認した。重複可能な回収観測を合算しない。fixtureのみのBuildでは既存Engine2 DLLのSHA256一致を確認して再利用した。

## 最終Scene・20秒動画と性能

Cloud compactの[`cloud-compact-gpu-v2`](../artifacts/water-time-and-optics/cloud-compact-gpu-v2/report.json)は14確認（CPU5を含む）passed。独立した旧経路／compact ownerで同じ8×8×8 self LUT・density・大気透過・world visibilityを使い、S／Tの最大差はともに0。zero-length rayでも非有限／非unit Sunと非有限／範囲外densityを拒否し、旧所有宣言／画面保持と全owner回収を確認した。現ソースの旧署名と明示falseのCanonical IR一致はCPUで検査し、過去のbinaryを比較した証拠とは分ける。callback内のLUT再Bindによる初回fixture拒否も保存し、sample前に一回Bindする公開例を明記した。

ReflectionのCloudに明示`compactDeclarations:true`を使い、同式のguard共有・phase融合と未使用宣言の削減、Sampleのnormal正規化共有と公開Graph roughnessで5 Native減らした。SSRを含め32 Native以内、23 Color／Compute Pass、4Historyを維持する。追加Pass／Resource／Historyはない。Cloudの旧署名と明示falseは旧IR・登録順を保持する。

`live-v6`／`optics-source-v3`の[`optics-video-v4`](../artifacts/water-time-and-optics/optics-video-v4/live.json)は1,200 frame、固定step1/60の20秒、Camera1,199変更、4Historyの世代1を維持して各1,201frame。producer1920×1080／共有Swapchain1440×810縮小表示、通常readback／CPU画像転送0。producer699／699・consumer23／23、NT／export9／9・process handle1／1、outstanding／allocation／ALC0、consumer終了を確認した。producer peak786.4082MiB。先行Time構成802.4082MiBとの差16MiBは2048 Shadow mapの単一所有・共有による容量差で、GPU速度の同条件比較ではない。実Captureの[20秒映像](../artifacts/water-time-and-optics/optics-video-v4/preview.gif)を保存した。

同Product／同SourceのBeach動画でProfile180とtrue NoProfile600を別runした。初期32frame／Captureを測定から除く。Profile147点の全GPU raw timestamp span中央値13.178816ms／p95 15.159258ms、報告stage合計と一致した。共有copyのquery無し区間・consumer／physical scanoutは含まない。Material Shadowは最初のGeometry queryに含まれ、後段の別Shadow stageは0件で重複計上しない。GPUの主費用はReflection約4.10ms、可視Cloud transport約1.74ms、water signal約.85ms、water colour約.77ms、Temporal resolve約.71ms。

NoProfile600はGPU query無効、通常画像転送0。初期32frame後の成功reply間隔566点の短期throughput51.8016FPS、p95 25.7474ms／最大45.0386ms、16.67ms超443点。Draw中央値16.6517ms／p95 21.1853ms。安定60FPSは未達。原本と集計は[`optics-profile-v1-stats.json`](../artifacts/water-time-and-optics/optics-profile-v1-stats.json)、[`optics-noprofile-v1-stats.json`](../artifacts/water-time-and-optics/optics-noprofile-v1-stats.json)。別ProductのQ3結果から改善率を計算しない。

## 最終探索情報と再開用製品

Catalog最終v62／schema1／21契約、Target状態を含むoverview32,553bytes、完全numeric-buffer6,430bytes／volume.fog4,938bytes。既存32KiB／8KiB上限内。API・入力・限定範囲・公開例・specへのリンクを接続した。共通CPU確認は73（Catalog65を含む）passed。旧確認に残っていたShadow caseの`ApiVersion==v57`固定は、先頭の独立version／schema／容量検査へ役割を戻し、ShadowのAPI／Stage／Capability／資源／limits／21契約の検査は全て維持した。LLM制作評価の問題・検証器・承認baselineには変更していない。

最終`live-v8`／`probe-v12`はCatalog文言の最終修正を含む。描画・GPU・Liveのコードは20秒映像／性能の`live-v6`から不変で、Rendering source overlayの差はCatalogだけ。Vulkan／Live／GraphicsShowcase 3 DLLはSHA256一致。Catalog文字列修正ではcoreだけ再Buildし、実定義signature／default／attributeの一致を検査して既存依存DLLを新directoryへ再利用した。`optics-final-product-v8`の16frame実Presentでも通常転送0・旧同peak・正常回収／ALC0を確認した。Probeの既存DLL再利用はfixtureのみの更新に限り、古い結果を新Productの全GPU認証へ読み替えない。

最終Source snapshotは492file、[source-v15](../artifacts/water-time-and-optics/source-v15.json)。測定した`optics-source-v3`の7C#／5manifest／wrapperと現在Sampleのbyte hash一致を確認した。元のcheckout上の描画overlayであり、pure main・全外部依存snapshot・CI／正式保存点ではない。全結果の入口は[completion.json](../artifacts/water-time-and-optics/completion.json)。

## 残る制作課題

1. 固定格子の水際の角・薄膜被覆、泡の持続的な粒子対応と旧raw appearance。今回のresolved HDR confidenceは残像対策で、泡のSimulationや全動画品質の完成ではない。
2. 反射の評価予算・hit再利用／解像度／roughness filterと、Reflection後の出力帯域・host待ち。SSRは画面内の可視donorだけで、薄い形状・画面外／遮蔽裏は環境fallback。現16＋4stepを暗黙に低品質へ置換しない。
3. causticsの逆写像・ray-splat／光束保存、choppy／沿岸run-up全波面の照射、水中exit／TIR／連続横断（Q5）、physical breaking／spray。現在は同XZの局所FFT Hessian近似である。
4. 高品質Sceneの大容量owned・GravityGate Console完全統合、Native全GPU／SDK／他Target、一般品質／参照動画の受入、LLM制作成功率・手数、長期安定60。小型fixtureの保存／cold確認と分け、旧512KiB保存・数値256MiB・Graph／History上限を維持する。
