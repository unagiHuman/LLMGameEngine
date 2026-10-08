# 通常描画の処理量と同期の削減

2026-10-06。描画の公開C#制作契約・品質・保存容量を維持して、通常Frameの処理量を減らす。
変更・比較は独立作業コピーで行い、主要検証後に描画関連の差分を通常Sourceへ反映した。
実測・既定値・Console統合の範囲は[進捗](../plans/render-throughput-performance-progress.md)を参照する。

## 実行と診断

- GPU共有表示は実行・完了・History/View/Motionのcommit・readback観測を行う。使用しない公開Capture DTO、Graph snapshot、診断配列は生成しない。
- GraphはTarget/資源構成が一定の間privateに保持する。公開APIには全配列の独立snapshotを返す。Shadow現在値hashが変わった場合は出所を再構築する。
- private scratchは同期完了まで保持する。公開値の可変配列を内部cacheへ取り込まない。
- Preview identityは不変DevPreviewStateの参照単位でcanonical、binding canonical、hashを再利用する。新しいStateには新しいidentityを作り、受信hashは検査する。cacheは弱参照寿命とする。

## 同じ品質のShader

旧AO/SSR helperのsignatureとIRは維持する。明示bool overloadと公開
ScreenSpaceEffectsOptions.ConditionalEffectFetchesで、無効な投影/探索終了後の不要fetchを条件化する。
sample数・探索/refinement数・加算順・品質設定は変更しない。
条件fetchは既定false。GPU時間だけで採用せず、CPU／表示区間と容量も同条件で判断する。
無効fetchでもUV/LOD/fallbackの契約検査は維持する。fetchを実行しないセルの内容は読まない。
生成資源自体のfinite検査は独立して維持する。

## 一時Bufferの有限値

同じ物理slotへ後続値が上書きされる出力は、producer直後に全要素をscanしsticky flagへ記録する。
slotの最後のoccupantはFrame終端で値を保持するため、inline scanを省く。
候補のCPU/GPU全検査はsticky flagと最後の値の両方を確認する。
公開ReadTensorはFrameTransientに対する拒否を維持する。

## Deferred

準備、command記録、完了後commitを分離し、Geometry→Shadow/Lighting→Guideを共通Submissionへ記録する。
全upload/host書換えはrecord開始前に終え、全stageは同じ元順序のInstanceデータを読む。
Postの並べ替えはsourceのFence完了後に行い、Postは別Submissionにする。
GPU時刻はQueryPoolを跨ぐ連続Bottom完了差でsourceを分割し、独立spanを足して重複計上しない。

identity vertex限定のGBuffer producerは全頂点の保守的clip-plane判定を使う。
境界には余白を置く。画面外のShadow casterは除去しない。
可視で連続する同じMesh/Materialだけを、元Instance indexを保持してまとめる。
ObjectId順への並べ替えは行わず、同一Depthの元描画順を保つ。

## Present

同期Present APIの完了/資源再利用契約を維持し、明示pipelined APIだけを追加する。
draw Fenceの完了まで待って共有slot releaseを返す。Present用Semaphore/Fenceは2〜3contextで保持し、
再利用/Resize/再接続/Disposeではpendingをpollまたはdrainしてから回収する。

PresentCountは成功したQueuePresent要求のmaintenance1 Fence観測数とする。
これは資源を回収できるreceiptで、画面の物理scanout時刻やPresent操作そのものの完了証明ではない。
公式仕様: [VkSwapchainPresentFenceInfoKHR](https://docs.vulkan.org/refpages/latest/refpages/source/VkSwapchainPresentFenceInfoKHR.html)。
計測はwarmup終端と測定終端のdrainを含め、queued要求数とFence観測数を分ける。

## 比較と主要受入

同一Build/owned製品/入力でlegacy比較optionを使う。optionは比較専用で毎Frame環境変数を読まない。
Color/Depth/ID、全保持Tensor/History、Shadow更新/移動、上書き前と最後のNaN拒否、
失敗時旧warm保持、要求時Capture、通常画像転送0、GPU/NT資源の回収を対象とする。
性能はallocation、CPU区間、全GPU区間、Fence receipt throughputと分布を記録する。
短時間結果を長期安定60FPSや全Target完成の受入にしない。

## 制作・起動の入口

条件fetchは公開recipeで作者が明示する。旧helper signatureと既定recipeは維持する。

```csharp
var options = new ScreenSpaceEffectsOptions(256L * 1024 * 1024)
{
    ConditionalEffectFetches = true
};
var screen = ScreenSpaceEffectsAuthoring.Build(composer, source, "screen", options);
```

ConsoleのPresent contextは公開CLIで選ぶ。未指定は同期APIを使い、2／3だけ受理する。
GPU共有表示がない設定、Physics専用Consoleでは具体的に拒否する。

```powershell
./eng/engine.ps1 project open --path <game.csproj> --gpu-game-view --gpu-present-contexts 3
```

idle時も完了をpollし、Pause／停止／診断／Resize／Reload／Runner再起動／終了で必要なdrainを行う。
通常表示のtiming収集は無効。明示計測時だけ各Fence receiptの観測時刻を回収する。
GPU途中失敗後はPresenterをfatalとして再利用を拒否し、Disposeで回収する。
