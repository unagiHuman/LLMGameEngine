# Live制作の差分反映と比較Session v1

標準C#でScene／Shader／Pass／Resourceを制作し、実装を変更した後の確認を短い手順で行う。Windows CoreCLRのGraphicsShowcase Live hostを入口とする。エンジン専用の海分岐や固定Pass列を追加しない。

## 差分反映

`IRenderLiveBackgroundModule`と`IRenderLiveDeltaModule`を明示するModuleが対象。候補C#を別のcollectible contextでCompile・構築・Composeし、受理済み宣言と比較する。C#のCompile自体を省略する機能ではない。

| 変更 | 実行 |
| --- | --- |
| 同じShader IR／BindingのUniform値 | 既存RendererとGPU資源を再利用して数値を反映 |
| 同じMesh／Material／Instance構成のCamera・Transform・Material値 | 既存Rendererを再利用。生成GeometryがあるScene値変更は完全候補へ送る |
| Shader IR、Pass／Resource／History、Mesh内容、静的Texture、Target、解像度、外部製品の変更 | 従来の完全候補を準備・GPU検査・受理して切替 |
| Compile失敗、不正な宣言 | 旧ModuleとRendererを保持 |

Shaderの既定値と同clockの`Parameters`を統合して比較する。旧ModuleのFrameも候補と同じclockで評価し、通常のアニメーションをScene編集と取り違えない。受理済み外部製品のSHAを保存し、同じパスのファイル変更を検出する。Profileは内容で比較する。

markerを付けるModuleのFrame／Parametersは、準備clockで再評価してもゲームSimulationを進めない契約とする。Materialのlinear色・係数は数値変更だが、明示TextureがないMaterialの4byte sRGB色はnative 1×1 Textureを生成するため完全候補へ送る。宣言もScene値も同じコメント編集は`LIVE_DELTA_NO_CHANGE`と記録する。

候補のUniformは候補自身の宣言で型・finite・IR・Binding所有権を検査する。数値配列だけをコピーし、既存PlanのBindingへ再構築する。候補のProducer／History／Image／Buffer handleを旧Rendererへ混入させない。将来の毎frame `Parameters`も同じ経路を通す。

public `ColorPipelinePlan.ValidateShaderParameters(passId, values)` はGPU実行なしで契約を検査し、所有する数値コピーを返す。`ShaderValues(passId, values)` はそのPlanのShader／Bindingを使う型付き定義を作る。変更されたバッチは採用前に全件を検査し、適用エラー時は実際の旧Uniformへ戻す。値／Scene変更時はGPU HistoryとMotionを明示的に初期化する。HistoryもMotionもない構成は初期化不要。

数値差分は既存のlive parametersと同じ契約であり、任意の値が生成するGPU出力全体のfinite検査を再実行しない。`gpuValidationMode=accepted-numeric-contract`と記録する。新しい全出力検査が必要なModuleはmarkerを外し、完全候補を使う。`--save-pipeline true`も従来の完全候補経路を使う。インライン／legacy hostは完全候補経路を保つ。

`live.json`のReload記録に`rendererReused`、`changeKind`、`gpuValidationMode`、Cook／Compiler回数、Main切替時間を保存する。GPU資源の差分再構築、Material program自体の変更、任意topologyの再利用はこの版の対象外。

同じShader製品は制作Session内でも再利用する。`ShaderDevelopmentCooker.ExportCache()`は4種類のCook製品をowned byteで保持するopaque snapshotを返し、`RestoreCache(snapshot)`は別ownerの次jobの完全一致key sourceにする。実際に使った製品だけを次のsnapshotへ残し、古い未使用keyでjob枠を消費しない。32製品／64MiBのfile payload job上限を保ち、source snapshotも同じ上限とする。準備中の両file cacheのpayload上限は128MiB、idle時はsnapshotだけを保持する。公開snapshotからmutable byteやGPU handleは取得できない。

2026-10-12追加：通常のbyte検査を通過した不変engine Packageも検査済みreceiptとして共有する。current requestのkey／IR／Source／ABI照合とfresh inspectionは継続する。各job／snapshotのreceiptはfile cacheと別に32製品／64MiBの論理payload上限を持ち、超過時はbyte検査へ戻る。成功した依存生成descriptorも各32件／4MiBまで別計上する。node／CLR object等を含む実heap上限ではない。file＋receipt＋descriptorのcurrent／snapshot論理上限は264MiBで、共有receiptの重複計上があり得る。PackagePath、明示解放、別owner、計測の詳細は[CPU再利用契約](live-cpu-authoring-reuse-v1.md)／[依存生成契約](live-cook-dependency-reuse-v1.md)を参照する。

明示`ReleaseCookCache`はcurrent cacheとrestore sourceを解放する。途中でcacheを解放する制作では、前段の製品はdisk hitまたは再Cookになり得る。disk cacheが満杯でも、保持中のSession製品は再利用できる。Reflection encoding／Recipe違いはrestore前に拒否し、`memoryCacheHits`とdisk hitを分けて記録する。新Shaderの初回Cook、明示解放済み製品、全製品が常にCompile不要とはしない。

## 比較Session

実行中の同じLive hostへ`eng/render-session.ps1`で命令する。

```powershell
eng/render-session.ps1 -OutputDirectory artifacts/my-live -Command pause
eng/render-session.ps1 -OutputDirectory artifacts/my-live -Command bookmark-save -Name shore
eng/render-session.ps1 -OutputDirectory artifacts/my-live -Command capture -Name A -StartTime 0 -StepSeconds 0.016666667 -WarmupFrames 60
# C#を変更し、live.jsonで新しいrevisionの受理を確認
eng/render-session.ps1 -OutputDirectory artifacts/my-live -Command bookmark-restore -Name shore
eng/render-session.ps1 -OutputDirectory artifacts/my-live -Command capture -Name B -StartTime 0 -StepSeconds 0.016666667 -WarmupFrames 60
eng/render-session.ps1 -OutputDirectory artifacts/my-live -Command compare -Name A -Other B
eng/render-session.ps1 -OutputDirectory artifacts/my-live -Command camera-free
eng/render-session.ps1 -OutputDirectory artifacts/my-live -Command play
```

| Command | 動作 |
| --- | --- |
| `pause`／`play` | 独立した制作clockを停止／再開。WindowのPause返信で上書きしない |
| `seek -Time n` | GPU HistoryとMotionを初期化して時刻nへ移動し停止 |
| `bookmark-save`／`bookmark-restore` | Eye／ViewDirection／ViewProjection／Orthographicを保存／復元。現在の光源・露出・Shadowは保持 |
| `camera-authored`／`camera-free` | ModuleのCameraを表示／通常のFreeCamera操作へ戻す |
| `capture` | 同じCameraを一時固定し、GPU Historyを初期化して時間列を再生、最終frameを保存 |
| `compare` | 同条件の保存画像を検査して横並びHTMLとJSONを作る |

Captureは`StartTime + i * StepSeconds`のi=0..WarmupFramesを描く。WarmupFrames個の中間frameと最後のCaptureを区別する。同じ時刻を繰り返すウォームアップではない。既定は0秒から60中間frame、刻み1/60秒。clockは0..86400秒、Stepは0より大きく0.1秒以下、Warmupは0..240。これを超える入力はHistory変更前に拒否する。Seekは直接の移動であり、途中の泡蓄積を再現する場合はCaptureの時間列を使う。

Captureのrevision・Source SHA・Camera・時間条件をPending DrawとPresentへ運び、対応する実frameの共有slot release返信後にPNGとreceiptを確定する。ReplayからCapture完了までSource候補の採用を延期する。Cameraの一時固定は完了／画像取得失敗後に元のモードへ戻る。bookmark復元による固定は`camera-free`で解除できる。

`IRenderLivePreviewReplay.ResetPreview(startTime)`は任意のModule側preview状態を初期化する入口。GPU Historyはhostが初期化する。hookを持たないModuleは`moduleReset=false`を記録し、同じGPU History初期状態・clock列の比較に範囲を限定する。一般ゲームSimulationのsnapshot／rollbackや、任意CPU内部状態の再現は保証しない。pause中もFrameとParametersは呼ぶ。

Sessionの画像labelは8、bookmarkは16、命令IDは256を上限とする。名前は48文字以内のASCII英数字・`-`・`_`。処理前にrevision、名前、範囲、JSON field重複を検査する。不正入力は変更前に拒否し、Capture取得失敗は既存labelを保持する。Moduleのreset hook自体が失敗した場合のGPU History復元は保証しない。

`session/<label>-<sequence>.png`に実画像、`<label>.json`にSHA・Source・revision・clock列・Camera・実sequence・reset範囲を保存する。`comparison.html`／`comparison.json`は解像度、Camera、時間列、reset範囲が一致し、保存PNGのSHAが一致するペアだけを受理する。同じ条件で別Sourceを比較できる。ラベルを上書きしても以前の比較が参照するPNGは変わらない。Sessionの管理状態は同じhostの存続中に保持し、host再起動後の復元は次の工程。

CLIは命令IDごとのreplyを待つ。Captureは`completed`まで待ち、Timeoutは受理取消を意味しない。replyを確認してから再試行する。Active JSONは`FileShare.ReadWrite | Delete`で読み、hostのatomic置換を阻害しない。

hostのレポートは同directoryの新しいpending fileから原子的に置換する。Windowsの共有collisionを確認できた場合だけ最大500ms再試行し、Readonly／権限／diskの失敗は保持する。取得側は上記のDelete共有を使う。

## 完了範囲と次の工程

代表的なWindows実Present、値／Scene差分でのGPU owner保持、完全候補へのfallback、同条件A/B、条件違い拒否、Compile失敗時の旧revision、共有／native／context回収を限定確認する。成功済み旧suite・全Target・SDK・AOTを繰り返さない。

次は変更Pass／ResourceだけのGPU候補準備、Consoleの比較UI、永続Session復元、Moduleが宣言するclock／state replay能力、実制作課題の成功率・修正回数・完成時間の評価。今回の反復手順の短縮を海の参考画質達成や安定60FPSと混同しない。
