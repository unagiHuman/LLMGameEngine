# 薄い水際の泡支持・厚み・実Geometry Normal

2026-10-10、10.93。[参照画質の制作順](ocean-reference-appearance-plan.md)の第1工程を継続する。[制作契約](../spec/ocean-shore-foam-relief-v1.md)。ゲーム側の公開C#を変更し、受理済みEngine／Liveの19製品を再利用した。参考品質、第1工程全体、自然な砕波の完成は未達。

## 変更と実画面

輸送泡の尾部は、従来の持上げ後水深`.2〜.4m`による支持をやめ、既に求めた持上げ前のcontactと地形を使う。高さは既存readerの年齢付きreliefを二乗し、浅水帯`.025〜.12m`の立上り・`.18〜.6m`の減衰と滑らかなdepth capを掛ける。最大3.5cmかつunlifted contact depthの35%以下とし、泡とdepth双方の積微分を実頂点の接線へ加える。別bumpやNormal textureを追加しない。保存coverage／mean age／物質座標と既存Motionは維持する。

表示coverageには現在描画位置と正確な地形による水深`S(.01,.07,depth)`を掛け、最薄域の白い塗りを抑える。この表示depthとGeometry支持のcontact depthは別の値である。出生shellの8cm上限、Film自体の支持・形状・Depthは変更しない。

CameraLodの中心を岸へ寄せるためoffsetを`(0,-2)`、maximum cornerを`(-24,-24)`へ変更した。64×56m／97×97／三段密度／SmoothCellは維持し、描画とShadowのworld Z上限を32mへ揃えた。初期Shoreの代表水際点が近景coreへ入るCPU診断を追加する。全移動frame・全岸の配置品質をこの診断だけで保証しない。

初回[stage-v1](../artifacts/ocean-foam-relief/stage-v1/freeze.json)の[Shore run](../artifacts/ocean-foam-relief/shore-v1/live.json)で、沖端を動かすと灰色の隙間が広がる問題を目視した。GPU実行は終了していても画質候補としては受理せず、原本を保持した。原因は遠景背景海の2m接続が旧固定矩形のままだったこと。最終[stage-v2](../artifacts/ocean-foam-relief/stage-v2/freeze.json)ではCamera格子の現在完了した頂点bufferの先頭XZを読み、接続位置を追従させた。FFT位相は固定し、clear背景だけの表示・固定Geometryの旧経路を維持する。Skyのbinding／texel読取が各1増、Native追加0。遠景Depth／Motionや近遠の光学一致を完成させる処理ではない。

[12秒の実画像](../artifacts/ocean-foam-relief/shore-v2/consumer/aureole-720.png)では、初回の灰色の隙間が消えている。水際の細かい形状と光の変化は見えるが、広い平たい白い部分とFilm境界の筋は残る。白い部分には泡だけでなく反射とFilmも含まれるため、全てを泡の不良へ分類しない。波頭から短い尾部へ崩れる体積・輪郭はまだ不足している。

[旧10.92／新10.93の同clock比較](../artifacts/ocean-foam-relief/comparison-v1/comparison.gif)は同sequence12〜1080の実PNG90組、5fps／18秒で、表示用縮小のみ。格子配置・Shadow fit・tail・表示depth・背景接続の同時変更であり、泡一項目の純費用や参照品質のmetricにはしない。

## 凍結と限定実行

最終stage-v2は10.92 stage-v2の24game入力／16C#のうち`CoastalRecipe.cs`／`Pipeline.cs`／`Module.cs`／`SkyCloudRecipe.cs`の4fileだけを変更した。[10.91受理製品](../artifacts/ocean-lod-filter/vulkan-build-receipt-v2.json)の全19製品をhash一致で再利用し、Engine Build・旧成功suiteの再実行・全root検査は行わない。[Inspect-v2](../artifacts/ocean-foam-relief/inspect-v2.json)はCPU Compile1263.1086ms・error0。実LiveではShore1315.1ms、CoastSun1386.7msでgame sourceをCompileした。Cook／初期GPU準備の時間はこれと別である。

[CPU-v2](../artifacts/ocean-foam-relief/cpu-v2.json)の5 focusedはpassed。実private envelopeのtyped Fragment IRを505条件の独立binary64 oracleへ照合し、最大値差`8.38084e-8`／微分差`1.44913e-6`。dry／offshoreの値・導関数0、61,105の宣言厚みbound、非平坦contact／groundの積微分、実Shore／CoastSunの初期配置metadataを確認した。材質sampler全体・全GPU field・画像品質の認証とは区別する。[最終fixture Build-v3](../artifacts/ocean-foam-relief/cpu-build-receipt-v3.json)は5378.86ms・警告0／error0。

初回[Build-v1](../artifacts/ocean-foam-relief/cpu-build-v1.log)はfixtureの非対応`Dot(Float2)`で4error。fixtureだけFloat3のXZ表現へ直した後、[CPU-v1](../artifacts/ocean-foam-relief/cpu-v1.json)は数学4確認後にfixtureが非SHA identityでSceneを作り`FRAME_BINDING`へ失敗した。constructor引数だけを64文字hashへ修正した。旧fixture2版、失敗ログ・receiptを保持し、oracle／許容差・凍結game・実GPUを変更して失敗を隠さない。修正後5だけを最終CPU確認として扱う。

[completion](../artifacts/ocean-foam-relief/completion.json)はselected24入力の最終origin／frozen一致、19再利用製品、CPU／Inspect／最終2run／同clock比較と失敗原本の限定照合verified。旧確認数やsummary件数を足した機能認証、全workspace／並行VFX一致とはしない。

| 対象 | 最終Shore | 最終CoastSun |
|---|---:|---:|
| 実GPU／共有Present | 1080／1080 | 360／360 |
| Camera変更 | 1079 | 359 |
| clock・実録画 | 18秒・5fps | 6秒・5fps |
| producer／Swapchain | 1920×1080／1440×810 scaled | 同左 |
| 通常画像readback／CPU転送 | 各0bytes | 各0bytes |
| 作者Pass／History | 24／4、追加0 | 同左 |
| Cook最大Native／nodes／resources | 32／3256／8 | 同左 |

[Shore条件](../artifacts/ocean-foam-relief/shore-v2/run-conditions.json)／[Live](../artifacts/ocean-foam-relief/shore-v2/live.json)／[summary](../artifacts/ocean-foam-relief/summary-shore-v2/summary.json)と、[CoastSun条件](../artifacts/ocean-foam-relief/main-v2/run-conditions.json)／[Live](../artifacts/ocean-foam-relief/main-v2/live.json)／[summary](../artifacts/ocean-foam-relief/summary-main-v2/summary.json)を保存した。両ownerの4Historyは世代1、終了時producer／consumer／共有handleは正常回収、未回収0。確認件数や資源ownerの件数を合算しない。末尾Coast／causticsの明示Captureだけfiniteを確認し、全field全frameの認証と区別する。

[Shore実録画](../artifacts/ocean-foam-relief/summary-shore-v2/preview.gif)／[全景実録画](../artifacts/ocean-foam-relief/summary-main-v2/preview.gif)は実PNGから作成し、時間方向の補間はない。5fps Captureであり表示FPSや60fpsのflicker解消の証明にはしない。

## 費用と限界

Shoreのwarmup30とCapture frameを除く962 queryはGPU stage中央値20.166432ms／p95 21.706720ms、Draw wall中央値23.998ms／p95 30.4261ms、GPU最大181.380032ms。通常native allocationは859,700,048bytesで、旧10.92の859,699,984bytesから64bytes増えた。GPU stageは共有publication copy／Presentを含まず、Capture近傍の影響も残る。初回Presentは123.4465578秒。安定60未達。

同じ視点の旧10.92は中央値20.420640ms／Draw24.08885msだったが、連続固定clockのpairではなく、格子・Shadow・背景を含む別runである。中央値差を今回の式だけの高速化としない。新Drawのp95は旧28.857msから増え、外れ値も残る。CoastSunはNoProfileでありGPU時間をこのrunから主張しない。

## 再現と次

workspaceの`assets/showcase/tidal-cove/run.ps1`へfresh出力先、`SourceDirectory=artifacts/ocean-foam-relief/stage-v2/source`、`ProductDirectory=artifacts/ocean-lod-filter/build/product-live-v2`、`ShaderDirectory=artifacts/ocean-quality-q1/fixed-shaders/a`と上記run条件を渡す。凍結wrapperを移動先で直接実行しない。

薄い水際の支持・厚み・接線と格子接続は実装したが、第1工程の「発生→崩れ→尾部→残留片→消散」と3回の遡上／引き波の完了判断は残る。次はFilm境界と広い白板を反射・泡・水膜へ切り分け、局所輪郭・短い尾部の立体感を仕上げる。その後、空／雲の積分帯・銀色の縁照明→太陽反射へ進む。参考品質、保存型砕波、一般choppy LOD／遠景Depth・Motion、完全owned8MiB、初回Cook待ち、安定60、全root／SDK／NativeAOT／他Targetは今回の完成に含めない。
