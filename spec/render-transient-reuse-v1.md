# 公開FrameTransient Bufferの実メモリ共有 v1

追加の[少チャネル数値Buffer契約](render-packed-buffers-and-guide-v1.md)では、作者がformatを選ぶ。物理slotの同容量判定・全finite・上書き前検査は宣言した実byte数へ従う。以下はRGBA32の初回条件を記録したものであり、全Bufferをfloat4へ拡張する条件ではない。

2026-10-05。[公開Image・資源寿命](render-image-resources-v1.md)の後続契約。型付きShader／公開Pass／Resourceの宣言から、Windowsの単一graphics queue上で数値Bufferの物理共有を計画する。この文書は実行結果を記録せず、GPU受入・速度改善・他Targetの確認を証明しない。

## 制作側の宣言と共有対象

制作側は、frame後に保持する必要のない数値float4出力へ`RenderResourceLifetime.FrameTransient`を明示する。

```csharp
var scratch = composer.Resources.StorageBuffer("scratch",
    RenderBufferExtent.Render,
    lifetime: RenderResourceLifetime.FrameTransient);
composer.Compute("scratch-write", scratch, definition);
// 後続の公開Compute、Color、Copy、Image producerから同frame内で読む。
```

`Retained`は既定のまま保持し、共有対象へ自動変更しない。色出力、Historyの両buffer、Uniform、private Image packing buffer、Image自身もこの共有の対象外である。HistoryのsourceへFrameTransientを接続すると`COLOR_HISTORY_RETAINED_SOURCE_REQUIRED`で拒否する。公開`ReadPipelineTensor`はFrameTransientを`PIPELINE_RESOURCE_TRANSIENT: <resource>`で拒否し、共有後の別出力を元の値として返さない。Imageを生成した場合はImageが独立して保持され、要求時の`ReadPipelineImage`を維持する。

作者のStorageBudgetは従来どおり全宣言Bufferの論理byte数で判定する。物理共有に成功したからといって作者予算、Standard／Extendedの上限、DPV512KiB／wire4MiBを緩めない。共有を期待して必須容量の不足を救済する契約ではない。

## 寿命・割当・同期

最初の契約は**同じbyte数の数値Buffer、非重複の使用区間、単一queue・同期frame**に限定する。DeviceMemoryの異なるoffsetへ任意形式を詰める汎用allocatorや、async compute間のaliasは含めない。同じslotは同一のVkBuffer／DeviceMemoryを使う。

計画時に通常Capture、完全診断、GPU-onlyの3 Graphを生成する。各Graphの最初／最後のアクセスとwriterを検査し、slot内の先行資源の`LastPass < 後続資源のFirstPass`が**3 Graphすべて**で成立する場合だけ再利用する。同じPassで読まれるsourceと書かれるdestination、使用区間が重なる資源、byte数が異なる資源は共有しない。未使用／writer不明の対象は`PIPELINE_TRANSIENT_LIFETIME`で拒否する。

logical Bufferの宣言時にはbyte数だけを計画し、native確保は共有slotごとに行う。全logical Bufferをいったん物理確保してから解放する方式を取らず、初期の一時Buffer確保にもslot数を適用する。Renderer全体のpeakには保持資源、初期化upload、descriptor、validator等も含まれるため、共有対象だけの減少量を総peakの減少量と同一視しない。

descriptorを作成する前に、すべてのlogical Resource IDから対応slotへの接続を確定する。native確保はRendererの所有リストで一度だけ管理し、logical IDごとに二重解放しない。Graphの論理依存には異なるIDによる同一VkBufferの使用が見えないため、各対象producerの上書き前に追加のmemory barrierを発行する。先行consumer、有限性scan、前完了frameのアクセスを含む`AllCommands`／memory read・writeのscopeで、次のcompute／transfer書込と同期する。この追加barrierは`ExecutedBarriers`の`vkCmdPipelineBarrier-transient-reuse`として観測できる。

## 上書き前の全有限性検査

元の候補検査は全作者出力のfloatを確認する。物理共有によって古い出力が上書きされても、この検査を省略しない。

共有対象のproducerが完了した直後、次の上書きより前にGPUのfinite validatorをdispatchし、出力の**全float**のIEEE-754 bitsを確認する。NaN／Infinityがあれば共通の16byte結果へ失敗とResource indexを蓄積する。途中値が非有限でも後続の作者式が有限色へ置き換えられるケースを見逃さない。validatorのscanと次の上書きの間にも同期を置き、次frame開始時には結果bufferを同期して初期化する。

通常のDraw／共有画像表示ではscanをGPU上で行い、結果flagのreadback、画像readback、CPU画像転送を追加しない。候補適用、完全開発Capture、明示`ValidatePipelineFiniteOutputs()`／`ValidatePipelineFiniteOutputs(path)`の境界で、前完了frameに蓄積した16byte結果を必要時に取得する。この診断copyは描画やHistoryをadvanceしない。結果は次の描画まで保持し、同じframeの再確認に使用できる。

保持出力は既存の全float検査を続ける。transient出力の不正結果は`PIPELINE_NONFINITE_RESULT: resource=<id>`で拒否し、候補適用ではその実Resourceからproducer Passとconnection pathを逆引きする。最初に検査したPassを実失敗producerとして推測しない。候補失敗時は独立したcandidate Rendererを回収し、受理済みRenderer／Revision／warm Historyを保持する。通常DrawのGPU scanを、全frameで同期的にCPUへ成功を返す仕組みとしては扱わない。

producer区間のGPU timestampにはこのinline scanも含まれる。論理Graphのauthor Pass数と、追加のvalidator dispatch／flag資源を区別する。公開Graphの論理寿命だけからvalidator時間や物理共有を計測済みと判断しない。

## 固定製品の所有と従来保存物

共有する新しいowned closureは、固定`finite-validation.comp.spv`を所有する。新規制作時は`RenderPipelineShaderPaths.TransientValidationCompute`、またはeffects directoryの同名固定製品から取得する。受理された制作Sessionと現在値の保存もこの製品を閉じた保存へ含め、別PIDの復元に元Cook directoryを要求しない。SPIR-Vの構造とfinite validatorのentry／descriptor／local size／push metadataを検査する。

従来のPlan11／owned製品にはvalidatorが無いものがある。その製品は読込を拒否せず、FrameTransientを各native Bufferで物理保持し、従来の候補有限性検査を行う。公開の取得拒否は寿命宣言どおり維持する。従来製品の再保存や対応Targetへのoffline再Compileは、validator無しの閉じた所有状態を保持し、外部固定製品の探索や暗黙の共有への移行を行わない。共有を行うための新規製品作成と、古い所有製品の復元を区別する。

## 要求時の探索と実Inspect

`ColorPipelinePlan.InspectBuffers()`はlogical Resourceのextent／usage／lifetimeを返す。owned CLIの`render pipeline inspect`／`inspect-deferred`は実行基盤の対応policyと宣言を表示する。offline表示の`transientAliasingImplemented`は能力の記述であり、その保存物の実行時に共有が成立した証明ではない。

`ForwardRenderer.InspectTransientBufferReuse()`は実Rendererから次を返す。公開配列はRendererの内部リストと分離する。

| 値 | 意味 |
| --- | --- |
| `Policy` | `equal-size-nonoverlapping-single-queue`、または`retained-or-legacy-product` |
| `LogicalBuffers`／`PhysicalBuffers` | 共有計画へ接続したlogical Buffer数とnative slot数 |
| `SavedAllocationBytes` | 独立確保と比べて省いた対象Bufferのnative allocation bytes。validator等を含むRenderer総差ではない |
| `FiniteValidationShaderHash` | 共有時に使う所有validatorの製品hash |
| `Buffers` | 各Resourceの`Slot`、基準Graphの`FirstPass`／`LastPass`、`Bytes`、`BufferHandle` |

使用区間の数値は通常Capture Graphの位置であり、完全診断／GPU-onlyで同じ数値になることを意味しない。共有判定は別途3 Graphを照合する。メモリ診断がlogical IDごとに出る場合、同じnative handleが複数行に現れる。物理量はhandleで重複を除くか、Rendererの`Resources()`にある実割当量から確認し、logical行のAllocationを単純合計しない。

## 確認対象と次工程

限定受入では、非重複の実handle共有、同Pass／重複／異なるbyte数の分離、全保持Tensor／Image／History／Colorの同値、複数frame・Reset・再Capture、上書きで消えるNaN候補の拒否と旧版保持、validator所有保存／別PID cold復元、validator無し従来製品の保持／再保存、通常画像転送0、正常native回収を確認する。extentの形状が異なってもbyte数と他の共有条件が一致すれば対象になり、各Passの独立したextent契約を保持する。実施結果・容量・GPU時間・失敗runは進捗資料へ分ける。

影付きFogは次工程に残す。Fogのsample位置から一般Computeのtyped Shadow readerを接続する公開資源拡張として進め、固定Fog PassにSample分岐を加えない。少channel演算ABI、Guide copy削減、Shadow Capture、一般allocator、別queue／async compute、長期60FPS、他Targetもこの限定共有の完成条件へ読み替えない。
