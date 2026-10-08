# Console大気統合・雲影・Cloud Temporalの進捗

2026-10-07、工程10.50。ユーザーの「Console統合、雲の地表Shadow、Temporalなどの残務」を対象とした。[公開C#・所有と保存契約](../spec/development-atmosphere-and-cloud-v1.md)。前工程[10.49](atmosphere-residual-progress.md)を再実装せず、そこから残る三つを接続した。

## 実装

- 完全Bundleとowned DPVをDPA1へ保存する`AtmospherePipelineAsset`、Sampleの`EnableAtmosphere/ObserveAtmosphereSource/AtmosphereCompletion`、Consoleの明示Sourceファイル・generic staged Asset・共有Game View再接続・snapshot exact Restart。legacy geometry Shadowは明示無効化したSample契約で、任意Shadowの完全大気世代ではない。
- `CloudGroundShadowShader`／`DirectionalLightShader`／`CloudGroundShadowAuthoring`による選択SunだけのRGB透過率とnamed geometry Shadow。他Lightをexactに保持し、Emission／IBLを分けた制作と`WithSource`の値更新へ接続した。
- `RenderPreviousViewShader.Project`と明示extentのNumericHistoryを一般APIとして追加。使用時だけIR21／Plan19。低解像度Cloudは3 Historyのworld midpoint／receiver depth検査と3×3 clampによるS/T resolveを公開Passから構築する。静止world密度の近似で、風のMotionではない。
- [Weather module](../assets/showcase/prism-atrium/WeatherModule.cs)で一人称Camera・雲LUT・geometry＋地表雲影・Temporalを組み立てた。[起動](../assets/showcase/prism-atrium/run.ps1)は`-Weather`。新構成だけHi-Z2段を明示し、Storage16／Native32／Extended Pass24／History4と256MiB上限を維持した。

既存の固定内部Pass分岐をSample向けに増やさず、公開型付きShader／Pass／Resource／保存から接続した。Binding ABI、旧IR／default Historyの旧Plan保存、既存DPA512KiB／Catalog32KiB／wireの容量を増やさない。

## 対象確認

Windows CoreCLR／NVIDIA GeForce RTX 4070 Laptop GPU／Vulkanの代表確認。PipelineProbe／Console／Sample／LiveのRelease Buildは警告0／エラー0。全旧回帰、Vulkan validation layer、NativeAOT全GPU／SDK／他Target、LLM制作評価は別受入。

| 対象 | 結果 | 原本 |
|---|---|---|
| 公開API | 145確認passed、Catalog v49／21契約／32,735bytes | `artifacts/atmosphere-followup/cpu-v4.json` |
| 地表雲影 | CPU込み38確認passed | `ground-v2/report.json` |
| Cloud Temporal | CPU込み33確認passed | `temporal-v2/report.json` |
| Console大気統合 | 20確認passed、2完全世代・strict拒否・exact Restart・consumer再利用と全回収 | `console-v5/console/report.json` |
| 全部入り一人称Sample | 1080p GPU描画・240共有Present、Camera239変更、通常画像転送0、正常Close | `artifacts/render-60fps-priority/weather-first-person-v1/live.json` |

地表影は全receiverの独立double Box Beer–Lambert／既存GGX oracleと照合し、HDR最大差3.21e-7、T5.96e-8、他Light2.75e-7。coverage0／vacuum／miss、斜めSun値更新no-Cook、Emission／IBL、geometry Shadow、失敗旧版保持、owned coldを確認した。5 owner Created=Destroyed=826、live／allocation0。

Temporalは低解像度の全texelを、独立CPU world投影／receiver depth／hit／3×3 clampと既存2e-6条件で比較。Camera移動36 donor受理、実geometry移動22受理／14 depth拒否、最大差約2.97e-8。behind／cut、lighting reset、完全medium候補cold、GPU不正候補の旧warm保持、compiler-free owned cold、通常画像転送0。5 owner Created=Destroyed=866、live／allocation0。

Consoleは旧Play／Present進行中にSource1→energy2の完全DPAを2回採用し、Sun／Sky／IBL／owned DPVのreceipt変更と共有接続chainを確認。stale準備／壊れたSourceを拒否して旧Asset・epoch・接続を保持し、必要時Capture、別PID exact Restartから1080p共有Presentへ復元した。旧consumer Deviceは3接続を2回Replaceで再利用し、Restart後を含む2 lifetime Created=Destroyed=66、native live／allocation0、全4接続のNT36／36、pendingPresent0、全submit／Fence／Present完了。通常画像転送0。recreate非再利用方式はfixtureを用意したが今回実行していない。

producer／私有候補の既存回収ledgerも読み取り、列挙21 native観測と6 handle観測の全live／allocation0、Created=Destroyed、export／process opened=closed、outstanding0を確認した。同ownerの重複観測を唯一の資源数として合計しない。最終の対象Source527／Probe・Console Product35と4 passed原本のhashは`artifacts/atmosphere-followup/final-receipt.json`。外部compiler／runtime閉包や無関係WIPは含まない。

## 一人称Sampleの費用

fixed animationStep=1/60、true NoProfile、FIFO最大2 pending、通常DrawはGPU同期型の同一Submit。warm sequence33以降の207観測から明示Captureと隣接intervalを除いた。producerは1920×1080、consumer Swapchainは1440×810 scaledで、物理scanoutや全Frame60FPSは測定していない。

共有peer Present ack平均62.9398FPS、中央値15.8758ms／p95 17.7269／最大29.4760ms、53／207が16.67ms超。host reply read平均62.9203FPS、p95 18.3265／最大28.623ms。renderer wall中央値15.3246／p95 16.8943／最大18.4355ms。GPU timestampではなくhost＋待機を含み、旧構成との同Product A/Bでもない。**安定60は未達**。

producer588／588、consumer23／23、native live／allocation0。producer native peak710,774,680bytesは全native資源で、256MiBの論理Storage予算と区別する。producer export9／9・process1／1、consumer NT9／9、outstanding0、正常consumer終了。captureは`consumer/aureole-240.png`。集計は`artifacts/atmosphere-followup/weather-performance-v1.json`。測定時Product16／対象Source401の記録は`artifacts/render-60fps-priority/product-render-weather-v1.json`／`source-final-weather-v1.json`で、外部compiler／runtime依存閉包の証明ではない。測定後にCatalogの入力／出力／Stage説明だけを補足し、32,712→32,735bytesを145 API確認で再検査した。GPU数値・描画式の変更ではないが、測定Productを最終metadata修正版と同一とはしない。

## 初回失敗と修正

原本を保持し、oracle／閾値／容量を緩めなかった。

- API v1: IR21のCompute parse whitelist漏れ。使用時だけのschema許可を補足。
- Ground v1: 検証Sceneに作者MaterialBindingが未接続。HDR差0.03741684が期待Emission長0.03741657と一致。両材質へ公開Bindingを接続し、期待値・配置・閾値を維持。
- Temporal v1: Anchor Native式の`any`が既存検査で未許可。成分比較ORへ同じ閾値で置換し、Anchor生成CPU確認を追加。汎用whitelistを拡張しない。
- Console v1: partial JSONの未指定半径が0となり起動前`ATMOSPHERE_RADII`。helperを全Source設定出力へ修正。
- Console v2: Cube resourceとShader entry名の衝突。entry名だけ修正。元の4096 Tick到達後の`DEV_RUN_MODE`は二次エラーだったため、最初のAutomatic失敗Code保存と即時停止を追加。
- Console v3: 古い固定Shader製品に`finite-validation.comp.spv`がなく保存拒否。Resize制限ではない。現行の固定Shader製品を指定し、helperへ不足製品の実行前検査を追加。既存finite検査を維持。
- Console v4: 2世代切替からexact Restartまで成功したが、再利用consumerに3回以上のDevice退役を期待したfixtureが失敗。実原本は2 lifetimeの全native回収・NT36／36。接続chain／2 replacement／4接続分のハンドルと全Present完了を検査するfixtureへ修正し、回収基準を維持した。

## 残る範囲

継続weather／風・変形密度のMotion、密度重心やjitterを含むTemporal品質、薄形状・雲輪郭の動画品質、地表影LUT／mapの再利用と費用、非局所multiple scattering／joint transportは後続。Consoleはstrict／単一更新laneで、自動GIとの同時有効化、任意callbackの同Bundle製品消費の自動証明、consumer import失敗の完全rollback、一般Shadowの大気完全世代、authoring UI、Source lag／age／時間blendは後続。安定60と残る外れ値、dirty CPU表の係数別reuseも未完。

代表確認入口は[API／GPU helper](../eng/verify-atmosphere-followup.ps1)と[Console helper](../eng/verify-development-atmosphere.ps1)。2 Probe完全保存容量の延期、GI同期予算、全旧回帰／CI／正式保存点の別受入を維持する。
