# WebGPU History reset seed と同期

2026-10-11。Motionを使うOwnerのimmutable reset seedを常駐させず、実際のreset対象だけframe transaction内で確保する。作者History／Clock／Motion／accepted sourceの契約、旧Windows CoreCLR／Vulkan、上限と通常readback方針は維持する。

正常／cold frameは既に初期化されたHistory frontを読むためseedを追加しない。reset frameは宣言された初期値を持つ私有seedを読み、accepted front／backをseed書込みで壊さない。Shared／View resetの対象をそのまま使い、成功後だけgeneration／valid／framesを進める。失敗後はpending resetを残し、同じproposalを再試行できる。

seed確保前にstaged Mesh、Scene、Ownerを含むhost tracked logical bytesと全対象seedの合計を検査する。Owner固有の上限も維持する。allocation／uploadの部分失敗は私有resourceを回収し、ownerBytesを正確に戻す。frameの最後にはseed参照を外し、Owner／hostの所有集合とbyte計上から一度だけ退役する。失敗によりsubmitted seed workが未完了の場合はqueueをdrainしてから回収し、drainが失敗してもfinallyで解放する。元のframeの失敗理由をcleanup failureで置き換えない。

preflightは全Historyが同時resetする最大値を予約したままにする。実海では正常時に67,923,232 byte（64.78 MiB）の常駐seedを省くが、最大reset時の予算は下げない。`historyResetSeedBytes`は現在の私有seed、`historyResetSeedPeakBytes`はframe内seedの最大値、通常の`peakLogicalGpuBytes`はその他の所有資源を含む論理peakである。実VRAMではない。

通常drawのfinal receipt直後にあった重複`queue.onSubmittedWorkDone()`を一つ削除する。順序の根拠は、producer output→finite guardのatomic receipt→encoder末尾のreceipt copy→READ map成功という依存鎖である。`mapAsync`が他のPromiseの完了を保証するとは扱わず、両方の`popErrorScope`を個別にawaitしてからcommitを開始する。[WebGPU mapping](https://www.w3.org/TR/webgpu/#dom-gpubuffer-mapasync)／[error scopes](https://www.w3.org/TR/webgpu/#dom-gpudevice-poperrorscope)を参照。

History copy／Presentを含むcommit完了のqueue待機、失敗時のseed drain、Owner／Sceneのdispose待機は維持する。通常drawはsubmit3回と16 byte receipt読取り2回を保持し、最終commitだけのqueue完了awaitになる。NonMotionの二面Historyとreset挙動は変更しない。

成功済source bufferをHistoryへborrowする案と中間出力の広いaliasは今回は実装しない。`readBuffer(id)`はaccepted中間値を公開し、reuse／多History／reset／borrowed resource所有の追加契約が必要なため、独立工程として残す。

限定確認：

```powershell
node eng/verify-webgpu-history-seeds.mjs <authoring.manifest.json> <scene.json>
```

実production JSをfake queueで動かし、cold／normal、View-only、allocation／upload／receipt／post-scope／commit-scope／drain失敗、元のaccepted HistoryとMotion、pending reset／retry、合計予算拒否、回収を照合する。GPU計算の数値認証ではない。実Browserでfinite GPU拒否→reset保持→同proposal retry、normal pixel readback0、全dispose0を再確認し、同じadapter／解像度／Sceneの性能を比較する。
