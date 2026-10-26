# 共通PreviousView／Motionの進捗

2026-10-11、`codex/webgpu`。Windows CoreCLR／Vulkanを維持する。[制作契約](../spec/render-authoring-motion-v1.md)／[公開C#例と操作](../assets/showcase/render-authoring-motion/README.md)。作業・検証は `artifacts/worktrees/webgpu` に限定し、rootの別作業branchを変更しない。

この文書は0History工程の凍結結果。後続の[Motion／View History併用](render-authoring-motion-history-progress.md)で一律拒否を解除した。以下の「次工程」「明示拒否」は当時の状態として読み、新しい実行結果と合算しない。

## 実装

共通Motion宣言、前Camera Project／IncidentDirection、packet4の小binding／instance incarnationを追加した。Browserは現在Depth／uint Identityを読み、最後の成功frameのCamera／World／asset identityから表を作る。GPU guardと候補交換成功後にbaselineを確定する。callerによる非同期draw中の変更は入力snapshotで遮断し、失敗候補のMotion観測は採用前に公開しない。

代表Sampleは通常opaque CPU Mesh2個、4Retained診断Buffer／4作者Pass／0History。既存budgetを維持する。生成Geometryは前後の対応が未実装なのでrigid Motion invalid。Motion＋Historyのtransactional resetは次工程として明示拒否する。

## 検証

最終host26（focused CPU21含む）、Windows32、Browser34が成功した。人の入口 `render check` もcanExecute=true／diagnostic0。製品・結果は `artifacts/webgpu-motion` に保存する。旧成功suite・全root／SDK／Nativeの認証件数へ合算しない。

最終集約は `completion.json`、49選択Source／11 loaded DLL／55公開site fileのhashは `source-products-v2.json`。15receipt checksで件数、入力同一性、公開JS／fixture一致、通常転送0と回収を照合した。選択Sourceの照合であり、全依存Source・全エンジン製品の再認証とは区別する。

WindowsはRTX4070 Laptop／121×81でnative Depth／uint ObjectIdと全診断pixelをCPU oracleへ照合し、最大誤差1.37091e-6（許容2e-4）だった。same-tick、Camera／World移動、適用済みjitter、cold／cut／identity再利用、perspective ray、CPU不正入力後の前成功frame保持、fresh125×83 ownerのcoldを確認した。GPU post-NaN rollbackや同ownerのin-place resizeはこのWindows確認に含めない。

BrowserはChrome／Intel gen-12lp、121×81から125×83。独立double CPU oracleの最大Motion／Project誤差1.71662e-7、Ray1.95241e-7（許容2e-4）。cut／epoch／rewind、caller待機中の入力変更、NaNに見えるuint bitのObjectId、明示post NaN拒否、失敗候補・前成功Camera／Buffer／Depth保持とresize coldを確認した。DOM `#report` のJSON値を `browser-report-v2.json` に転記し、元の表示整形bytesとは区別する。

公開run-v1の追加Cook3／process3、修正run-v2はCook0／validation Cook0。Plan／Scene入力はv1とv2で完全同一bytes。最後のSample修正は未使用RejectPass定数とBrowser fixtureのPass名だけで、Windowsに使った旧Recipe本文は `SceneRecipe-windows-v1.cs` に保持する。GPU描画IR／Sceneの変更として扱わず、成功Windows suiteを反復しなかった。

BuildはWindows4m46.17s、Tool最終修正4.42s、両方warning0／error0。前回のBuild時間・Cook件数を今回の高速化効果へ合算しない。

## 短期費用・回収

各4warm／12frameの小解像度確認。GPUと対象範囲が異なるためBackend間の速度比を主張しない。

| run | GPU stage中央値／p95 | wall中央値／p95 | peak |
|---|---|---|---|
| Windows121×81 | .225088／.228448ms | Capture14.9732／30.0938ms | native5,522,528bytes |
| Browser125×83 | .393216／.393216ms | Draw19.9／50.2ms | logical5,097,860bytes |

Windows GPUはreadback／diagnostic copy／hostとPresent／compositorを除き、wallはCapture／mapを含む。Browser GPUはCompute／guard／Forward／extract／postで、commit copy／resolve／Present、queue gaps／map／compositorは範囲外。Draw wallはGPU検査待ちを含む。小解像度の短期結果であり、1080p・安定60の認証ではない。

通常画像readbackは両側0。Windowsは2ownerの各125作成／125回収、live0／allocation0。Browserは47 live resourcesを最後に全回収し、resource0／logical0、uncaptured errors0。通常guard receipt1,216bytesは画像転送と区別し、明示tensor8,818,432bytes／Depth581,632bytesの診断転送を別記録する。

今回のpreview2processを照合・終了し、空stderr2本と終了済みPID記録だけ削除した。失敗site／Recipe／検証fixture、Build／previewの非空log、再利用可能なCompile／Cook cacheと共有toolsは保持する。

初回static publishはTarget内に残っていたSamples一覧のMotion禁止でCook前拒否になった。Program Resources側だけでなくSample側の同じ条件を更新した。Shaderや宣言を削除して通していない。

初回Browserは失敗注入の `user-motion-color` が実Pass `motion-color` と不一致で10項目後に停止した。PlanとShaderを変更せずfixture名と公開RejectPass定数を修正し、最終34項目を通した。初回の状態は `browser-failed-v1-summary.json` とrun-v1／旧fixtureで保持する。これはDOM reportの選択項目要約で、完全なraw report原本とは区別する。

## 次工程

MotionとView Historyのtransactionalなcut／epoch／rewind reset、その代表consumerを追加する。その後、生成Geometryの前成功頂点対応、必要なTemporal resolve／disocclusionへ進む。SDK／NativeAOT／一般game WASM、他Target／GPU、全海・VFX、長期性能・安定60は別工程。
