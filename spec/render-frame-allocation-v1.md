# Shader値更新とGPU uploadの割当契約 v1

2026-10-08、`codex/render-thread` の追加工程。[Render thread](render-thread-v1.md)、[owner直接通知](render-host-publication-v1.md)、[CPU Jobsとhost時計](render-cpu-jobs-v1.md)の所有・完了契約を維持し、毎Frameの値更新とupload snapshotの管理割当を減らす。Build／CPU／実Scene比較の確定結果は [専用進捗](../plans/render-frame-allocation-progress.md)に記載する。

## Shaderの値だけを更新する

公開 `RenderShaderDefinition.WithParameter` のFloat／Float2／Float3／Float4入口はそのまま使う。初期DefinitionはKind、Program、Uniform、Resource接続、HistoryClock、Material bindingを従来通り検査・私有化する。新経路は受理済みのimmutable宣言を保持し、owner、NodeId、Uniform operation、名前、型と幅、有限値を検査して、private値辞書と変更値だけを差し替える。

未変更のprivate float配列、Resource辞書、Clockは内部共有し、その後に変更しない。公開 `Uniforms` は辞書と各配列のfresh copy、`Samples`／`Cubes`／`Shadows`はfresh辞書、`HistoryClockUniforms`とProgramのNodesはfresh exportを維持する。新値や公開exportの編集は旧Definitionに影響しない。有限な符号付きzeroを正規化せず、元のbitを保持する。

Program参照、CanonicalJson、IR hash／schema、生成ShaderとCook依存は値更新で変えない。Clockは既存のHistory appearance signatureの政策だけを保ち、Uniform dispatch／Compute依存から消さない。`WithLighting`等の完全宣言変更は従来の全検査を使い、Lighting／Shadowの対応検査を省かない。

`ValueUpdateMode`は将来の `WithParameter` に使う政策を `validated-values`／`legacy-declaration`で返す。初期宣言が検査済みかどうかを表す値ではない。`ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES=1`を初期Definition生成前に設定すると全宣言再検査の旧経路、未設定／0は値更新経路。子DefinitionとLighting変更は初期政策を継承し、環境値を毎更新で読み直さない。

## Frame別のCPU upload arena

GPU2の各native slotは独立したCPU byte arenaと順序付きstruct metadataを持つ。`Write`は呼出し時のbytesを即copyし、caller配列や次Frameから切り離す。target範囲、4byte整列、Frame累積payload64MiBをsnapshot前に検査する。複数recordでも累積量はリセットしない。64MiBはpayload上限であり、metadata／native staging／画像を含む総容量ではない。

arenaは必要時に有界の倍増を行い、既存prefixを保持する。metadataとarenaのwarm容量を再利用して、Writeごとの新byte配列を減らす。record cursorから新しくappendしたWriteだけを順にrecordし、同target範囲への後書きをTransferWrite間のbarrierで維持する。

| 状態／境界 | 所有契約 |
| --- | --- |
| Idle→Recording | `BeginFrame`。そのslotだけへappendできる。 |
| Recording→Pending | native Submit後の `MarkSubmitted`。全appendがrecord済みであることを検査する。 |
| Pending→Idle | 成功Fence・guard・frame Finish後だけsnapshot／metadataをresetし、容量を次Frameへ再利用する。 |
| Submit前の失敗 | native未Submitのrecordingだけをabortし、未採用metadataを解放する。 |
| Submit後の失敗 | Terminalへsealし、ticketをfaultにしてもsnapshotとnative参照を保持する。次FrameのBegin／Append／Abortを許可しない。 |
| 退役 | 安全なnative teardown後にprivate `Clear`。Retiredとなり、そのslotを再使用しない。 |

native staging BufferはCPU arenaと別の資源寿命を持つ。record後のnative Buffer拡張では、旧 `CmdCopyBuffer` が参照するBufferをRetainedUploadsへ残す。成功FenceまたはDeviceWaitIdle成功／DeviceLostの安全なterminal teardownまでFreeしない。native Submitが受理済みなら `MarkSubmitted` 前の例外もTerminal保持へ進める。

現在の対応GPU2はfused source／Postの1 Begin／1 Submit。record cursorは新appendの追跡であり、未Submit commandをResetした2回目Beginへ旧prefixを自動再recordする一般能力は追加しない。

Clear自体はFence成功を作らない。unsafe teardownやexact consumer retirementの不足は、資源保持／process exit境界という既存契約に従う。未出版guard失敗後のGPU pixel復元、同owner再開、通常回収へ置き換えない。公開Task完了と共有画像のexact Releaseも別の境界のままとする。

upload政策はrenderer生成時に固定する。`ENGINE_RENDER_LEGACY_GPU_UPLOAD_SNAPSHOTS=1`は旧Writeごとのsnapshot配列、未設定／0はslot arena。いずれも同じ順序・payload・GPU検査を使う。

## 公開観測と退役

`ForwardRenderer.InspectGpuUploads()`／`RenderThreadRenderer.InspectGpuUploadsAsync()`は `RenderGpuUploadObservation` を返す。threaded入口はnon-draining owner controlで、FrameのGPU完了を待つ証明ではない。観測はnative APIを呼ばず、正常Dispose後も退役counterを取得できる。

| field | 範囲 |
| --- | --- |
| `OwnerThreadId`／`Mode` | permanent ownerと生成時政策。Modeは `slot-arena`／`legacy-snapshots`。 |
| `SlotCount`／`WriteCount`／`WriteCapacity` | 保持中slotとmetadataの件数・容量。 |
| `PendingSlots`／`TerminalSlots` | CPU storageの状態。GPU Shader時間や共有Release数ではない。 |
| `StorageBytes` | arenaの管理byte容量、legacyでは現在snapshot payload。native staging allocationとmetadata自体の容量を含まない。 |
| `Appends`／`CopiedBytes` | 受理したCPU snapshotの累積。後に失敗したrecordも含む。 |
| `Reuses`／`Growths` | CPU storage再利用／拡張の累積。legacyではsnapshot配列生成もGrowth。 |
| `DirectWriteCalls`／`DirectWriteBytes` | slot外のWrite呼出し。GPU仕事の成功件数ではない。 |

native staging容量は既存 `RenderGpuInFlightObservation.UploadAllocationBytes` に現在Bufferと保持旧Bufferを含めて別に観測する。二つのStorageを同じ量として比較せず、台帳のpeakも重複合算しない。

正常退役の `RenderThreadRendererRetirement.GpuUploads` はslot／metadata／管理storageを0へClearし、累積counterを保持する。HostからLiveの `GpuUploadsAfterClose`へ同receiptを渡す。native／consumer／export／NT／ALCの回収は別receiptで確認し、管理storage0だけで全回収としない。

## focused検査と同製品比較

CPU入口はbuilt `Engine.Rendering.PipelineProbe render-frame-allocation-api-probe`。Shaderの型・owner・値・旧版・export境界、Color／Compute／MaterialのIR／数値／binding同等と、warm後の大Graph値更新割当を検査する。uploadは実CPU helperで2slot独立、順序、cursor、64MiB境界、Pending／Terminal保持、退役とwarm再利用を検査する。CPUモデルをVulkan barrier／実Fenceの成功証拠へ流用しない。

`eng/measure-render-frame-allocation.ps1`は固定built Live／Shaderを受け、legacyのShader値更新／upload両flag1→両flag0を逐次比較する。両条件GPU2、CPU Jobs0、owner直接通知、Mesh cache有効、同Tidal Cove source、fixed step1/60、true NoProfile、producer1920×1080／同期consumer1440×810・1 contextを固定する。Build／Restoreは含めない。

既定はwarmup120＋通常6000＋最後の診断1、6121 Publish。通常seq121〜6120／5999 reply interval、seq8と最後のCaptureおよび隣接intervalを通常比較から分け、最大16384 scalar／drop0を確認する。実Mode、4History／Motion、画像bytes一致、通常転送0、退役counterと正常回収を照合する。

値更新の現thread割当、uploadのCPU copy／storage、Live Loopのprocess総割当は別範囲である。process観測はwarmup・診断・drainと他threadを含む。両変更を一緒に比較するrunだけで各変更の寄与やGC停止の因果を断定しない。FPSはhost reply throughputで、GPU Shader時間・scanout・長期安定60・海画質／LLM制作評価ではない。異なる旧製品runから速度改善率を合成せず、NativeAOT／SDK全export／他Targetの認証は別工程とする。
