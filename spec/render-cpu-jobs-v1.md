# Render CPU Jobs と host／Present の計測契約 v1

2026-10-08の後続[直接通知・私有Mesh再利用](render-host-publication-v1.md)では、typed GPU2のrenderer bridgeはexact私有sourceの成功copyを再利用し、missだけを本資料のcopy serviceへ渡す。公開Export・raw互換・同期GPU1のfresh copyは維持する。下記の全Mesh copy数と初回GPU比較条件はその時点の契約・観測で、現在の各GPU2 Frameが全Meshをcopyする意味ではない。

2026-10-08。専用[レンダースレッド](render-thread-v1.md)の CPU 準備を `Engine.Core.Jobs` へ接続する。Shader／Pass／Resource／History の公開 C# 制作と GPU2 の FIFO 契約を維持する。性能結果は[専用進捗](../plans/render-host-tail-progress.md)を参照する。

## 公開入口

```csharp
using Engine.Rendering.Vulkan;

await using var host = new RenderThreadHost(
    frameCapacity: 2, controlCapacity: 32,
    cpuJobs: new RenderCpuJobOptions(
        WorkerCount: 2, MinimumVertexCount: 8192, InstanceBatchSize: 8));

// Renderer、immutable RenderFramePacket と有界 Submit は従来と同じ。
RenderCpuJobObservation counts = await host.InspectCpuJobsAsync();
// Close 完了後は host.TerminalCpuJobs で worker join の receipt を読める。
```

既定は `WorkerCount=0` の inline 実行。worker は 0〜32、頂点閾値は非負、instance batch は正数とし、違反は `RENDER_CPU_JOBS_OPTIONS`。worker pool は host の permanent owner 上で一度生成し、frame ごとに thread を作らない。Live の比較入口は `ENGINE_RENDER_CPU_JOBS=0`／`2`。他値、または render thread を無効にした Jobs2 は具体的に拒否する。

`RenderCpuJobObservation` は owner thread、実 worker 数、closed、Mesh copy／culling calls と要素数、inline／parallel runs、batch 数、失敗数、各準備の host ticks、実 worker thread IDs を持つ。`ClockFrequency` は ticks の変換用で、GPU 時間を表さない。counter は host 内の discovery／cold setup／採用 renderer を含む累積値であり、測定区間だけの frame 数ではない。実 worker IDs は利用の証拠であり、全 worker が同時実行した証明ではない。

## 対象と所有

- immutable `RenderSceneFrame` から renderer の私有 `RenderInput` へ Mesh 配列をコピーする。workerが有効で総頂点数が閾値以上なら **1 Mesh／Job**。Material／Instance／UI コピーと validation token の生成は join 後の owner で行う。公開 `ForwardFrameInput` を受ける互換経路の caller-side freeze は維持する。
- Deferred culling は owner が dynamic Geometry／legacy の強制可視 flag を解決してから、instance の固定範囲を Job に渡す。worker は元の `PreparedRenderWorld.IsVisible(..., 1e-5f)` を呼び、独立した bool index へ書く。強制可視以外の総頂点数が閾値未満なら inline。固定順の output を join 後に使う。
- worker に Vulkan、GPU binding、cache の更新、ゲーム作者の callback、Simulation の書込を渡さない。検査・資産 upload・command record／Submit・Fence 後の guard・scheduled／completed History と共有出版は専用 GPU owner に残す。

Builder は登録・Geometry 置換時に頂点／index 配列を私有化し、内部で in-place 書込しない。BuildFrame はその immutable Mesh を共有して重複 deep copy を省く。公開 Export と renderer bridge は引き続き fresh copy。Geometry の成功置換・削除・失敗候補が過去の Frame を変えない。Builder の同時編集を新たに許可する契約ではない。

既存 Mesh128／instance4096 の制限と GPU 検査を維持する。並列 Job Graph は join を含め1024 node 上限で、過大な batch 構成は `RENDER_CPU_JOBS_CAPACITY`。inline の仕事は Graph を作らない。GPU resource 容量・保存形式・Shader IR は変更しない。Jobs option は host の実行政策であり、保存された描画 Plan の意味を置換しない。

## 完了と失敗

`Engine.Core.Jobs.JobGraph` は既存 node への依存と固定 range を宣言し、`JobScheduler.Schedule(...).Complete()` が独立した仕事を drain する。依存先の失敗はその dependent を skip し、失敗順は最小 Job index で確定する。Render bridge は drain 後に元の例外を再throwし、検査成功 token や部分出力を公開しない。

実行runの callback 参照を完了時に解放し、worker は Schedule／Complete／Dispose の呼出しを拒否する。汎用 JobGraph は再提出用の宣言delegate、失敗した Completion は例外を保持する。今回の render bridge はその私有 Graph／Completion を公開・保存せず、関数終了後に参照を残さない。render host の Close は renderer の退役処理に続き worker pool を Dispose／join する。GPU 退役が失敗しても worker の join は独立に試み、native recovery の成功を偽装しない。`TerminalCpuJobs.Closed` は CPU worker の完了であり、Native 資源全回収の代わりではない。

Jobs4ファイルは別作業 `codex/physics-controller-next` の共通 runtime（導入 commit `56efe2c8ff32b37d4d5031db9fa4bff6e70f655d`）から SHA256 一致で取り込んだ。Physics／ECS の変更をまとめて merge しない。原本は `artifacts/render-cpu-jobs-staging/core-jobs-provenance.json`。元の物理検査の成功を描画検査へ流用しない。

## host 計測

`ENGINE_RENDER_FRAME_TIMINGS=1` を owner 生成前に設定すると、対象GPU2の成功ticketの `RenderFrameCompletion.Execution` と consumer `SharedGpuPresenter.LastFrameTiming` に小さい scalar receipt を付ける。既定は無効。現在のGPU1 host経路は Execution を付けず null とする。producer は私有コピー／asset準備、Deferred 準備、記録／Submit、Fence 観測、commit を分離する。consumer は context／Acquire／record／Submit／QueuePresent／copy Fence／退役確認を分離する。

Fence 観測までの duration は queue と GPU 実行に host の poll／schedule 遅延が含まれ、GPU timestamp の Shader 時間ではない。consumer の退役確認は pipelined 時には poll の費用を含み得る。Present／退役は physical scanout 完了を認証しない。別 process の絶対 timestamp を差し引かず、それぞれの Frequency で duration を算出する。frame 間で区間が重なるため足し算で全 wall 時間にしない。

Live は `ENGINE_SHOWCASE_FRAME_TIMINGS=1` で入力・watcher・backpressure・通信・consumer UI と局所 GC 差分を保存する。最大16384 receipt と discard 数を明示し、毎 frame のファイル出力や GPU query、通常の画像転送を追加しない。GC は process 内の他 thread を含むため、同時発生を特定 phase の原因と断定しない。

## 発見と確認

focused CPU fixture は built `Engine.Rendering.PipelineProbe.exe render-cpu-jobs-api-probe`。所有／固定順／worker実行／失敗 drain と join を確認する。通常の旧 GPU2／Console regression suite は再実行しない。

`eng/measure-render-host-tail.ps1` は固定 built Live と Shader を受け、同 Scene、GPU2、fixed step1/60、true NoProfile、producer1080p／consumer1440×810の条件で Jobs0／2 を逐次比較する。既定6000通常frame＋120warmup＋診断用1frame。Captureを測定区間外へ分離し、全 receipt・4History世代・通常転送0・実Jobs政策・回収を検査する。Buildはhelperに含めない。

この変更は CPU Jobs への初回接続であり、任意 Geometry の全頂点検査／Shader Compile 等の全面並列化、正式SDK全export、NativeAOT／他Targetの完成ではない。main 再統合・長期安定60FPS・海の映像品質／LLM制作評価は別工程。平均 FPS と数値検査から[参照映像品質](../plans/ocean-reference-quality-roadmap.md)を認証しない。
