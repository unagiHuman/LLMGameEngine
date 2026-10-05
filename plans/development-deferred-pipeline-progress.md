# DeferredのConsole／Reload統合

2026-10-05の「Console／Reload統合 よろしく」。[同G-bufferの画面効果](deferred-guides-progress.md)を、既存のConsole／SDK／候補交換・所有保存・GPU共有表示へ接続する。[限定契約とC#制作例](../spec/development-deferred-pipeline-v1.md)を参照する。

## 実装したこと

- owned DPV5／Plan10を既存`render-pipeline` Assetとして読み込み、ゲームのScene／Camera／Material／rigid MotionIdentityから描画する。専用ゲーム分岐を追加せず、既存のPackage・公開Pass／Resourceを使う。
- 完全Captureは実G-bufferのDepth／exact Object IDと最終Colorを取得する。History／Motion付きの保持frameからの追加Captureはcopy-onlyで、Geometry／Lighting／Guide／Post／Historyを再実行しない。通常GPU表示の画像readback／CPU画像転送は増やさない。
- 旧ShadowDepth診断planeはProfileに応じた512／128のclear-oneをhostで生成し、`legacy-absent-clear-one`と明示する。Deferredに存在しないlegacy Shadowを実行したり、作者Lightingの独立Shadow Mapを暗黙代替したりしない。独立ShadowのConsole選択／ROIは別工程。
- Console観測へ実Geometry／Lighting／Guideの製品、layout／Scene／View、完了Revision、native画像／bufferを追加する。既存Material情報と実G-buffer製品の出所を区別する。Reload観測のdefault Vertex／Fragment／Reflectionも実G-buffer製品を参照し、実行しないForward Fragmentをactive Shaderとして登録しない。
- SampleとSDK v2テンプレートの同じPresentationコードを維持する。候補失敗時は旧Simulation／Visual／RenderEpoch／HistoryとGPU接続を保持し、成功時は新Renderer・新共有接続へ交換する。別RunnerではGPU pixels／前Camera・poseを保存せずcold再蓄積する。
- producerの1920×1080は固定し、consumerの表示領域／Swapchainを1280×720へResizeして1080pへ戻せる。任意producer extentの変更とは区別する。

保存512KiB／展開8MiB／製品1MiB／要求・完全Snapshot4MiBの予算は維持する。1080pの要求時画像8,294,400bytesは通常wireから分離する。

## 確認結果

最終結果は`artifacts/deferred-console/integration-v2/report.json`の`passed`。Windows x64／RTX 4070 Laptop／Vulkan 1.4.341で、CoreCLR Console→Sample CoreCLR・Sample NativeAOT・SDK v2 CoreCLRの各51検査と、統合script137検査を確認した。

| 確認対象 | 3経路の結果 |
| --- | --- |
| owned宣言と同frame producer | DPV5／Plan10、4 History、相対Buffer／rigid Motion、layout／製品hash／実画像handle／完了Revisionを照合 |
| 完全診断／保持Capture | 実G-bufferのDepth<1と非zero exact IDを確認。History／Motion付きの保持取得で再advanceなし |
| 保存と別PID復元 | 完全Snapshot850,783bytes、2別Runnerのcold診断一致。warm→coldの画素一致は要求しない |
| Asset Reload／Runner再起動 | RenderEpoch更新・新共有接続へ交換。exact交換2回のSnapshot全状態一致／PID変更receiptを確認 |
| 不正候補 | 破損headerを拒否し、旧Snapshot／frame／History／RenderEpochとGPU接続を保持 |
| 実Present／Resize | 各14回／Present Fence14回。うち1080p 13回、1280×720表示1回。producerは1080p固定 |
| 通常表示と要求時画像 | 通常画像readback／CPU画像転送0。要求時1080p Color8,294,400bytesを別artifactへ保存 |
| 容量 | 最大要求716,610bytes、最大compact wire1,849,722bytes。512KiB payload／4MiB wire等の予算を維持 |
| 正常回収 | 各producer11 Renderer／Created=Destroyed3,333、consumer4 Renderer／Created=Destroyed93、全live／allocation0 |
| 共有handle | 各producer NT36／36・process4／4、consumer NT36／36、outstanding slot0 |

3経路合計の正常観測はproducer33 Renderer／consumer12 Renderer。各producer内訳は初期の旧Forward1、bounded診断6、共有表示4で、受理済みDeferred描画のGraphには旧Forward／extract／legacy Shadow実行を含めない。consumer ResizeのPresent内訳は累積counterと操作順から確認した。共有producerのpeak native allocationは1,057,608,760bytes、bounded診断は4,906,024bytes。Dedicated MemoryBudgetや全VRAM使用量とは区別する。

保存したMaterial／Lighting／Guide／Postは今回のGravity Gate／SDK Sceneから描画する。同じ4 Historyの蓄積順でcold再開した表示を比較し、制作fixtureのAO／SSR品質をゲームScene全体の品質認証へ広げない。今回の失敗保持は破損header候補で、実GPU非有限候補の保持は[前段Direct確認](deferred-guides-progress.md)と分ける。実C# method更新／失敗Buildの新しい検証は追加していない。

`artifacts/deferred-console/discovery-v1/inspect.json`は更新したproduction CLIのread-only確認。owned DPV5の検査に成功し、同G-buffer診断／legacy clear-one／候補・Reload経路を実装に合わせて出力した。device query／GPU実行は行っていない。GPU確認後のCLI文言と文書同期を、機能検査の再実行や新しい正式保存点と混同しない。

```powershell
eng/verify-development-deferred-pipeline.ps1 -OutputDirectory <new> -Pipeline <owned.dpv> -ShaderDirectory <pipeline-shaders/a> -DevelopmentShaderDirectory <development-shaders/a> -Runtime Both -SdkV2
eng/engine.ps1 project open --path <game.csproj> --pipeline <owned.dpv> --gpu-game-view
```

Build／GPUは排他とし、確認中はSource inventory対象の`src / eng / assets / tests / spec / third_party`を編集しない。Playが製品差分を検知してexact Runner交換を行った場合は、実ClientとPresent counterへ再bindし、完全Snapshot一致のreceiptから接続数を求める。

## 失敗runと残務

`integration-v1`は新probeの必須Guide参照にnullable注釈がなく、Console BuildでCS8602を検出した。上段のGuide必須検査と一致する注釈を追加し、実行前の失敗runを保持した。

今回の対象はWindows x64、CoreCLR Console、Sample CoreCLR／NativeAOTとSDK v2 CoreCLR、単一View・opaque rigid・4 History／Motionの主要経路。既存Frameの`DrawCalls`はPost側の0を返し、実Geometryの描画数は`deferred.geometry.drawCalls`を参照する。全Deferred GPU時間・容量削減・長期安定60FPS、一般Sceneの画質、反射元追跡、skin／deformer／透明／MSAA／複数View、GPU pixels checkpoint、SDK NativeAOT・Console AOT／他Target、LLM制作評価・DF5、全旧回帰／Clone／CI／正式保存点の認証とは分ける。
