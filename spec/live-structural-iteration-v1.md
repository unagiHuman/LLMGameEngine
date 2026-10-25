# Liveの構造変更待ちと実LLM制作の評価

2026-10-12。標準C#の独自Shader／Passを制作し、実出力を見て修正する工程を対象にする。数値差分のGPU owner再利用と、構造差分の完全候補を区別する。

## 候補準備

Shader IR、Pass、Resource、History、Target等の変更は、現在も別Device／RendererでGPU検査する。旧Historyや前成功Geometry Motionを書き換える一時的なPipeline交換を行わない。受理前は旧版を描画し、有限値検査と共有資源の接続が成立した境界で切り替える。

明示`IRenderLiveDeltaModule`では、まずimmutable宣言のCPU比較を行う。構造変更が分かった候補には、準備開始前の`DrainPendingPresentations`を行わない。互換候補だけをDrainし、その後に旧Moduleの同clock `Frame`／`SetViewCamera`と最終Scene比較を行う。初回Meshと現在の変形Meshを直接比較して、正常なanimationを構造変更扱いしない。真のScene不一致はこの最終検査で完全候補へ移ることがある。

Deferredの実ColorはG-buffer用Pipelineが担当するため、標準Forward／UIとnamed MaterialのForward用Pipelineを作らない。Shader製品の読込・契約検査と標準／named Shadowは保持する。Forward構成は従来通り作成する。これは公開の制作契約に対するexecutorの改善であり、特定Sample名で分岐しない。

## 計測の読み方

Liveの初回・背景候補・通常Reloadは`ProfileInitialization=true`へ揃える。各Reloadの`rendererInitializationTimings`はCPU wall timeで、GPU実行時間ではない。子の`compute-pipeline`／`graphics-pipeline`を親`render-pipeline`等へ重ねて加算しない。`deferred-skip-*`の0ms receiptは省略本数を表し、driver cache hitや削減時間の測定値ではない。

`driverPipelineCache`でdisk再利用の条件を記録する。`incrementalPreflightMilliseconds`と`incrementalDrainCount`で先行検査と待ちの有無を確認する。`firstNewPresentMilliseconds`は候補処理と最初のPresentを対応付けた時間で、watcher debounceを含む編集保存からの全時間ではない。`mainSwitchMilliseconds`も事前Drain全体を含まない。失敗GPU候補の時間と回収は`reloadGpuPreparations`のSetup／Validation／Teardownを参照する。

## 実制作の最小評価

1. 事前に制作課題、容量・公開API制約、画面の判定条件を保存する。
2. 作者LLMがC#を変更する。基準A、新規手法Bを同Camera／clock列で実Captureする。
3. 作者LLMが実画像を観察し、理由を記録してShader／Pass構造版Cを制作する。
4. 実行されたPass、Shader IR、製品、Captureと条件を照合する。Cook／Compile／GPU準備／切替を別計上する。
5. 制作のSource公開・Capture・Compare操作を数え、エンジンBuildと拒否・回収fixtureを制作修正数から分ける。

1課題の成功を一般的なLLM成功率にしない。画像上の色差、LDR飽和、作者の画質判断を別記録にする。Color Passは宣言された出力bufferを確保するため、Shaderの明示sample/input resource数0をGPU資源追加0と表現しない。CPU API fixtureは実LLM制作の代わりにしない。

[今回の進捗と対象製品](../plans/live-structural-iteration-progress.md)／[制作課題・原本](../artifacts/live-structural-iteration-20261012/authoring-task/README.md)。
