# 専用レンダースレッド v1

2026-10-08。main統合 `095e02a` を基礎とする初回実装の契約。専用の常駐threadがGPUを所有し、将来のJob SystemがCPUの描画準備を分担する。`codex/render-thread` で公開APIとLive接続を実装し、Windows CoreCLRの代表経路を確認した。[確認条件・性能・後続](../plans/render-thread-progress.md)。

## 責務

| 実行場所 | 初回の責務 |
|---|---|
| ゲーム／Live host | 入力・Simulation・Scene authoring、現在値の確定、所有した描画packetの作成、Present通信 |
| 専用レンダースレッド | Rendererの生成・変更・Draw・GPU完了の観測・資源回収・破棄 |
| 既存背景lane | 既存契約で許可された候補準備。公開先のownerとlease・revisionの条件を維持 |
| Job System | 後続のCPU準備・カリング・描画リスト生成。GPU所有threadへ完成した入力を渡す |

毎frameのGPU仕事を任意のThreadPool workerへ渡さない。Rendererのowner thread検査を維持し、生成から破棄まで同じ常駐threadで実行する。ゲーム側の公開Shader／Pass／Resource／Historyの組み立て方は変更しない。Render threadは実行と所有の境界であり、海や特定Sampleの専用Pass列を追加する入口ではない。

## 描画packetと所有

Sceneとparameter値は、受理後に呼出側から変更できない所有packetとして渡す。Sceneの可変配列・辞書や作者の現在値をDraw時に読むclosureを共有しない。共有する既存Asset／Packageは、immutableかつ寿命を保つ契約が必要である。Frameの識別、Camera、Motion、現在値、State／Build／Asset／epochの対応を保持し、GPU結果をSimulationへ戻さない。

呼出側の元Scene／値を変更しても受理済みpacketは変わらない。packetを作っただけでGPU出力成功やHistory受理を証明したことにはしない。既存の型・所有・finite・資源依存・budget検査は実行側にも残す。毎frameの全ゲームSnapshot保存や画像readbackを、thread間受渡しのために追加しない。

## 有界キューと順序

- Frameは**既定とLiveでは実行中＋待機中で最大2件**。GPU上の同時実行数ではなく、受理済みCPU仕事の上限である。
- 制御命令の既定上限は32、Closeの受理には別枠1を用意する。Frame・制御・Closeは共通FIFOへ入り、Frameの前後関係をまたいで制御命令を追い越させない。
- `TrySubmit` のfalseは未受理を意味する。受理済みFrameを暗黙に捨てたり、最新Frameで上書きしたりしない。呼出側が空きを待つか次の入力を作るかを選び、未受理のFrameへ成功receipt／History更新を出さない。
- Closeを受理した後は新規の通常仕事を止め、それ以前の受理済み仕事を処理してownerを閉じる。キュー満杯でも終了命令を失わない。owner threadから自分の完了を待つ操作は拒否し、循環待ちを作らない。
- 制御命令にも完了と失敗を返す。GPU ownerや可変内部配列を完了値として外へ返さず、公開契約に従う値または所有コピーを返す。

`RenderThreadHost` の設定範囲はFrame 1～3、Control 1～256。Controlも実行中＋待機中を数える。`DrawCompositionAsync`／`CaptureCompositionAsync` は診断用Controlとして数え、Frame枠には含めない。Closeは停止tokenであり、通常Controlの容量を消費せず、受理済みFIFOを処理した後に閉じる。`RENDER_THREAD_CONTROL_CAPACITY`、`RENDER_THREAD_REENTRANT`、`RENDER_THREAD_CLOSED`、`RENDER_THREAD_TERMINAL` を区別する。Frame満杯・閉鎖・終端・handle退役は `TrySubmit=false` とticket無しになる。完了通知の前に受理枠を解放する。

## 公開C#の入口

|型／操作|契約|
|---|---|
|`RenderThreadHost`|常駐所有者。CreateRendererAsync、BarrierAsync、CloseAsync、Inspect、Dispose|
|`RenderThreadRendererDescriptor`|Shader paths、Pipeline Settings、Plan、cache設定を所有して生成を依頼|
|`RenderThreadRenderer`|opaque ID。GPU objectを返さず、描画・共有・検査・保存・退役を型付き操作で実行|
|`RenderFramePacket`|所有済みRenderSceneFrame、SceneId、正のSequence、最大128件の数値更新。更新列挙を呼出時に完了し配列を隔離|
|`RenderFrameCompletion`|RendererId、共有Frame、Readback観測、受理／実行開始／Fence完了のtimestamp|
|`RenderShaderParameterUpdate`|PassIdと既存の所有済みRenderShaderDefinition。複数Pass更新の全体transactionは保証しない|

公開パラメータ列は取得時にもコピーする。Sceneは既存の私有immutable snapshotを参照し、thread間受渡しのために全Sceneをコピーし直さない。Cook済み製品のfile pathsは呼出側が生成完了後に固定する。読み込む前に外部fileを書き換えれば同じShader製品を保証しない。

```csharp
using var host = new RenderThreadHost();
var renderer = await host.CreateRendererAsync(new(paths, settings, effects, gpuPresentation: true));
var connection = await renderer.ConfigureGpuSharingAsync(consumerPid);
// caller: connectionをconsumerへ送り、handles-adoptedを受信する。
await renderer.ConnectionImportedAsync(connection.Id);
var packet = new RenderFramePacket(scene, sceneId, sequence, parameterUpdates);
if (!renderer.TrySubmit(packet, out var ticket)) { /* 未受理。空きを待って再送する。 */ }
else
{
    var completed = await ticket!;
    // caller: completed.Frameをconsumerへ送り、同connection/slot/sequenceのreleaseを取得する。
    await renderer.AcknowledgeSharedGpuReleaseAsync(release);
}
// caller: 全ticket/Releaseをdrainし、consumer importsの破棄と退役を確認する。
await renderer.DisposeAsync(connection.Id);
await host.CloseAsync();
```

作者側のScene Builder／Simulationの所有thread契約は維持する。GPU命令の非同期化は、作者の変更APIを任意のThread Poolから呼ぶ許可にはならない。LiveはCPU制作を同じcaller threadへ保ち、受渡し境界だけ非同期にする。

完全な接続例は `src/Engine.GraphicsShowcase.Live/Program.cs` と `LiveRenderOwner.cs`。GPUなしの契約確認はPipelineProbeの `render-thread-api-probe`、主要確認helperは `eng/verify-render-thread.ps1` を使う。

## FenceとPresentの完了

初回は既存DrawのSubmit／Fence待ちを維持する。専用threadがGPU待ちを担当し、hostが他のCPU仕事を進められるようにする。複数GPU frameの同時進行、Frame別Uniform／Descriptor／Command Poolの分離は後続である。

Drawの完了receiptはproducer側のFence完了を示す。共有Game ViewのPresent成功、物理scanout、consumerによるslot解放とは別である。共有slotはexact connection／slot／sequence／consumer PIDのReleaseを受けてから再利用し、Release処理もownerの順序管理へ戻す。revisionはhostがpending frameと元のownerへ対応付ける情報で、Releaseのfieldではない。Liveは受信済みexact ReleaseをFIFO Controlとして受理し、最大2件のAck ticketを保持する。通常はメインでAck完了を待たず、次のDrawはそのAckより後へ並ぶ。Reload／CloseではAck完了もdrainする。native側の共有slotは3個を維持する。Fence完了だけで共有slotや旧資源を再利用しない。

Timingはpacket準備、受理待ち、queue滞在、owner処理、GPU待ち、hostのPresent返信待ちを区別する。thread追加だけでGPU時間や60FPSが改善したとは説明しない。通常表示のCPU画像転送0を維持し、明示Captureの費用を通常FPS測定へ混ぜない。

## Reload・ALC・終了

Reload／候補交換／ALC解放の前に、それまでの受理済み描画と関連制御をdrainする。owner queueのdrainはGPU仕事の完了境界で、共有slotの外部Releaseを代替しない。旧Renderer／候補／exportを破棄する前に、該当するPresent／Releaseと接続の退役を既存契約で完了させる。

作者のALCや候補への参照を持つpacket／callback／未完了仕事が残ったままUnloadしない。候補が契約検査で拒否された場合は旧版を保持し、正常なownerで後続命令を実行できる。Native資源の生成・交換・回収は正しいowner thread上で行い、終了時の台帳を確認する。

## 拒否と終端

既存の通常契約拒否は該当する命令の失敗として返し、GPU ownerが正常であればFIFO処理を継続する。成功していないFrameのHistory・metadata・共有frameを成功扱いしない。

GPU poisonはworkerの終端となる。後続の描画を継続せず、未完了仕事へ終端理由を返し、owner契約に沿って回収・終了を観測する。未知のNative失敗を通常の候補拒否へ書き換えない。成功したFence serial、未確認のGPU仕事、正常回収できた資源を区別する。

共有consumerの退役証明が不足する場合はGPU資源を保持し、`ResourcesPreserved` とlive資源の観測を返す。Hostのthreadは終端するため、closed Hostから退役を再試行して回収することはできず、現行ではprocess終了まで未回収になる。Liveは候補とALCの解放を独立処理し、正常回収と未回収を別に記録する。consumerが異常終了しexact Releaseを受信できなかったslotの強制回収は初回に含めない。process死亡を明示確認する専用回収契約を後続で追加する。退役を拒否した結果を成功や通常Presentの解放Ackへ置き換えない。

## 初回の接続と確認

最初の接続先はCoreCLR Live showcase。`ENGINE_SHOWCASE_RENDER_THREAD=1` の明示opt-inで使用し、通常経路を比較のため残す。Console全経路・SDK・NativeAOT・他Targetへの接続は、この初回だけで完成扱いしない。

主要確認は有界FIFO・未受理時の保持・packet隔離・制御とCloseの順序、通常拒否後の継続とpoison後の終端、代表Vulkan Draw／共有表示／Reload／Closeと資源回収。統合前後の画面・時間を同じSource／Product／入力条件で比べる。長期安定60FPS、全旧回帰、全Targetの認証は別工程とする。
