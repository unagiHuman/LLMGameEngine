# 専用レンダースレッドの進捗

2026-10-08の追加工程は[Console接続・Frame別GPU所有](render-thread-inflight-progress.md)へ記録した。実Console50確認、限定stateless Deferredのnative容量2、最終CPU24／3mode親47／Temporal拒否6確認がpassed。以下は専用thread初回の結果と、その時点の次工程である。最新の残務はHistory／Motion等のpending成功契約、海へのGPU2、Consoleの非同期IPCを参照する。

2026-10-08のユーザー依頼「このセッションの描画をmainへマージし、そこからレンダースレッド用branchを作成して実装を開始」に対応する。[公開契約と初回範囲](../spec/render-thread-v1.md)。専用GPU所有thread・公開packet・有界FIFO・Live接続を実装し、Windows CoreCLRのCPU／代表GPU／Reloadを確認した。初回範囲の完了であり、複数frameのGPU同時進行や安定60FPSは後続である。

## 開始点

描画10.59と[海の参照品質計画](ocean-reference-quality-roadmap.md)をmainのBuild／SDK更新と統合し、merge `095e02a` を `origin/main` へ反映した。CoreCLRのPipelineProbe／GraphicsShowcase.Live／Console開発構成の3Buildは警告0／error0、`water-api-probe` のCPU92確認passed。これは統合時の結果で、レンダースレッド機能の認証ではない。[統合範囲・固定点・確認原本](rendering-main-integration-progress.md)。

開発branchは `codex/render-thread`、作業checkoutは `artifacts/worktrees/render-thread/`。元の `codex/learning-walk-experiment` checkoutと、別チャットで進行中の海Q0／Q1実装を変更しない。10.59のSceneは比較用Beach Camera調整が含まれるため、完全同hashの旧画面として扱わない。

## 初回に実装したこと

1. **専用GPU所有threadと公開境界**。Rendererを同じthreadで生成・操作・破棄し、所有したScene／parameter packetを渡す。既存の描画宣言・検査・Fence待ちを維持する。
2. **有界の共通FIFO**。Frameはactive＋queuedで2、制御は32、Closeは特別枠1。未受理の`TrySubmit` false、命令別完了、通常拒否の継続、GPU poisonの終端を明示する。
3. **Liveのopt-in接続**。`ENGINE_SHOWCASE_RENDER_THREAD=1` で開始し、Draw FenceとPresentのexact Releaseを分ける。Reload／ALC解放前のdrainと、関連共有資源の退役・回収を接続する。
4. **変更に直結する短い確認**。packet隔離とFIFOのCPU確認、代表GPU Draw・共有Present・Reload／Close・回収を確認し、同条件の通常経路と画面・host時間を比べた。今回の測定はGPU query無効で、GPUだけの時間は測っていない。

`RenderThreadHost`／`RenderThreadRenderer`／`RenderFramePacket`／`RenderFrameCompletion` と型付きの描画・共有・Inspect・Export・退役操作を公開した。APIの名前・最小C#例・診断入口は上記仕様にある。ゲーム側が構成した同じShader／Pass／Resource／Historyを実行し、作者のmoduleやdelegateをGPU queueへ残さない。従来のScene Builder／Simulationの所有threadは維持する。

共有画像のReleaseは元のownerへのFIFO Controlで処理する。初回の同期Ackではメインが待ち、CPU準備を並行できなかったため、最大2件の完了ticketに変更した。Ackは次のDrawより先に受理し、nativeの3slotとLiveのFrame2上限を維持する。Reload／CloseではDraw・Present・Ackを完全drainする。

## 完了判断と後続

初回完了は、正しいthreadでのGPU所有、有界の受理、Scene／値の隔離、制御順序、FenceとPresent Releaseの保持、失敗時の旧版保持またはpoison終端、正常Closeと必要資源の回収が代表経路で確認できた時点とする。結果未取得をpassedへ置き換えず、統合時CPU92をthread確認の件数へ合算しない。

海の品質ロードマップ全体は維持し、最新の実行順は今回の明示依頼に従う。次の工程は以下の順を提案する。

1. Console／Reloadの通常Game Viewへ同じ所有境界を接続し、代表ゲームでも入力・Simulationが描画待ちで止まらないことを確認する。
2. Frame別Uniform／Descriptor／Command Pool・Fence・History／共有slotの所有を定義し、GPUの複数frame同時進行を実装する。現行はownerがDrawごとにFenceを待つ。
3. 既存Job Systemがmainへ統合された後、CPUのカリング・描画リスト生成・packingをJobへ接続する。現在のmainにはそのJob Schedulerは無いため、本branchで二重実装しない。
4. consumer異常終了時に、process死亡とGPU利用終了を明示確認して未Ack slotを回収する契約を追加する。現行は退役証明不足ならGPU資源を保持して報告する。

SDK／NativeAOT／他Target、GPUだけの時間、長期安定60FPS、一般動画品質、物理scanoutは後続である。長期性能測定は機能の寿命・所有が増える工程に合わせ、成功済み全suiteを毎回再実行しない。

## 確認結果

最終Productは `artifacts/main-integration-build/` に保存した。PipelineProbeとGraphicsShowcase.LiveのRelease／win-x64／CoreCLR Buildは両方警告0／error0。同ProductのEngine.Rendering／Vulkan DLLは一致する。統合時のConsole BuildとCPU92はthread機能の検査件数に合算しない。

| 確認 | 結果と原本 |
|---|---|
| CPUの所有・FIFO・隔離・拒否・終端 | `render-thread-api-probe` 23確認passed。実際のlaneとgated fake資源を使用し、意図的なblocked Drawでcaller進行を確認。`artifacts/render-thread-verification-v2/cpu.json` |
| GPU共有表示・画面照合 | 同Source／Productでinline→threaded各96frame、親30確認passed。producer 1920×1080／Swapchain 1440×810縮小Present、Camera95変更、各4 Historyのgeneration1／Frames97。seq8／96 PNGは完全byte一致。`artifacts/render-thread-verification-v2/summary.json` |
| 通常表示・正常回収 | 通常画像転送0。thread owner ID4／caller ID2、終了時queue0・closed。producer621／621、discovery76／76、consumer23／23、export／NT9／9、process handle1／1、outstanding slot0・ALC0。件数はowner別観測で、独立した寿命の総数に合算しない。`threaded/memory-observations.json` |
| Reload | 私有コピーのC# compile拒否→revision1のPlay／画像保持→同Source成功Reload→revision2再接続→Closeを5確認passed。保持画像seq37は同seqの中断無しControlと995,474bytes一致。旧／現producer・共有・consumer・ALCを回収。`artifacts/render-thread-reload-v4/report.json` と各`live.json` |

threaded／inlineのproducer native peakは各872,692,896bytes（832.265MiB）で同じ。driverの実VRAM／全processの同時peakではなく、renderer台帳のowner別値である。数値を既存の論理budgetと混同しない。

## 短期の性能比較と限界

`eng/verify-render-thread.ps1` をbuilt Productと固定Shaderへ実行した。Timeは固定animationStep 1/60、GPU queryは実際に無効、warm sequence16以降・明示Capture frameを除く79返信間隔を使用する。通常CPU画像転送0は明示Capture2枚の転送と区別する。

| 指標 | inline | 専用thread＋非同期Ack |
|---|---:|---:|
| host Present返信のthroughput | 62.327FPS | 70.229FPS |
| 返信間隔 p50／p95 | 14.539／28.282ms | 13.928／22.156ms |
| 16.667ms超の返信間隔 | 17／79 | 5／79 |
| owner実行 p50／p95（CPU検査・upload・Fence待ち込み） | 12.925／23.997ms | 13.416／17.388ms |
| 次の入力完成が前Frame Fenceより早かった件数 | 0／79 | 79／79 |

専用threadのowner queue中央値10.468ms、入力完成→Fence中央値24.358ms。並行実行によってthroughputは上がるが、queueで待つFrameのlatencyは増える。helperのcallerLoopToInputReadyはbackpressure・Present待ち・pollを含み、Scene準備だけの時間ではない。owner実Ack timestampとhostの返信取得timestampを別に記録する。

これは一方向・96frameの短期比較で、cache warming／OS scheduling／run順の影響がある。約12.7%のthroughput差を一般性能保証やGPU高速化として扱わない。p95 22.156ms・最大27.006msのため安定60FPSは未達。GPUだけの時間、physical scanout、長期動画、Console、NativeAOT、SDK、他Target、全旧GPU回帰、実Device loss／consumer強制終了は今回未認証。

## 原本・失敗・再現

最終Source4fileのhashは `artifacts/render-thread-async-ack-source.json`、最終Probe／Live Productのhashと条件は上記v2 summaryへ保存した。統合固定点と私有overlayは[統合記録](rendering-main-integration-progress.md)にある。生成物はcheckoutのignored artifactsに保持し、source commitへ大量ログやPNGを含めない。

初回同期Ackのv1は23CPU／親30確認passed・画像一致・回収成功だが、短期throughput65.867→50.068FPSへ低下しCPU重なり0だった。`artifacts/render-thread-verification-v1/` を保持し、最終非同期Ackのv2と改善率を合算しない。

CPU初回fixtureのShader名拒否、Build helperの失敗、Reload v1のShader compiler redirect拒否、v2のgeometry guard Shader不足、v3の異なるTemporal sequence画像を比較した試験失敗も原本を保持する。tools／Shader製品の私有コピーを正規経路へ置き、v4は同sequence Control比較へ訂正した。固定TimeでもHistoryは進むため、seq8と後の画像差を候補破壊の証拠にしない。

再現入口（ビルドや全回帰を自動で起動しない）：

```powershell
pwsh -NoProfile -File eng/verify-render-thread.ps1 `
  -BuiltProbeProductDirectory artifacts/main-integration-build/bin/Engine.Rendering.PipelineProbe/release_win-x64 `
  -BuiltLiveProductDirectory artifacts/main-integration-build/bin/Engine.GraphicsShowcase.Live/release_win-x64 `
  -ShaderDirectory artifacts/render-thread-shaders/a `
  -OutputDirectory artifacts/render-thread-verification-new -Frames 96 -Gpu
```
