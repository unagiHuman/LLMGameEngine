# Controllerの追加proof削減とLoad・通常操作計測

2026-10-06、[順次作業](physics-next-progress.md)の工程3をWindows x64限定で受入した。[v2契約](../spec/physics-controller-proof-performance-v2.md)を参照する。原本はこのcheckoutの`artifacts/controller-proof-v1/report.json`、SHA256 `a63ee5a37de968c290a422100b633e06104cf803e2c81e696993141f791071bb`、status=passed／stage=complete。

## Sourceと結果

工程2の[同Source matrix](physics-next-progress.md#工程2の同source受入)と公開SDK8起動の受入後に、Capsuleの同bytes・非force Topology copyとStep開始の重複current State検査だけを変更した。外部Load／Resume／Restore、force再probe、実移動経路、終端全State／canonical保存、Game／Hostの全履歴replayは維持する。

|production source|変更前SHA256|変更後SHA256|
|---|---|---|
|CapsuleControllerTopology.cs|`5c8a4c48d022ae7266c00bbf4e99826ff9b8b1dee8480c52a8dc780475a49065`|`e53a22bc8ff10d497be50c55578cb0d740d711374b2a2a8016e6f2f1021f25b8`|
|CapsuleControllerWorld.cs|`6c1978578a9c2cf2a304fa5239a4be82a1f163808efd9dde5bdfe0cd0e97d5de`|`b877764cbceb8640400378a5106cbf409649cc917be6be3ca7e4e4056dd313f0`|

focused testはproduction変更前に両phase共通で適用した`ControllerOwnershipChecks.cs`、SHA256 `0fe136b40c8912958734c40edb524abad6c1a459897f0e5adeeff91363304078`。各Runtimeの変更前142／変更後146検査を確認した。runtime reportの検査数合計2,192とorchestrationの356検査は別集計である。18 report、77全bytes比較・178,119,534bytesがpassed。これを工程2の全matrix再実行とは扱わない。

4つの新consumer PID（CoreCLR mixed61872／stage61564、NativeAOT mixed44148／stage34056）が各128Tickの全State／raw event／最終保存を固定受入producerと一致させた。6つの実GPU ownerは各105／105、合計Created630／Destroyed630、live／allocation0、poisoned=false。実Consoleの正常close／exitと完全保存・RGBA一致を含む。重複captureをowner数へ加算しない。

検証窓の最終宣言Sourceは503行、継承した選択製品265行、共通verification入力14行。指定したfocused testと2 production sourceの変更以外は、検証窓内のsource／lock・製品・原本の照合を保持した。後から追加した資料・移設toolingと、測定中の宣言閉包を混同しない。

## 実Console Load

固定109,820bytesの保存（Tick228／1 branch／457 commands、SHA256 `50d9f8b1c82817b4ad9e85134ab76281ce3c2d436d749138743782106d25c9d3`）と、同じConsole frontend／shaderを使った。時計はLoad actionからRefresh等を含む応答完了までで、起動／Buildを除く。

|経路・秒|変更前1回|変更後3回のraw|変更後中央値|
|---|---:|---|---:|
|Sample CoreCLR|45.707|40.767／38.861／38.790|38.861|
|Sample NativeAOT|53.177|47.358／47.243／47.406|47.358|
|生成SDK8 CoreCLR|45.416|40.654／38.790／38.599|38.790|

この少数sampleでは3経路とも短縮を観測した。before1回対after3回、JIT／process warm等の違いを含む限定比較であり、一般p95や長期応答保証にしない。数十秒の全履歴Loadコストは残る。

strict CPU Host LoadはCoreCLRでbefore43.347秒、after38.536／49.565／45.936秒、中央値45.936秒であり、時間を一律改善とは言えない。NativeAOTは53.444秒→48.480／47.535／47.405秒。CPU区間はGUI／wire／GPUを含まず、実Console区間とは別である。GCとprocess内累積managed allocationも原本へ保持する。

## 通常操作

ground→stage、各64Tickの1 serial passを前後・両Runtimeで測定した。各Tickでprepare-input、prepare-step、owned-game-observe、owner-saveの4区間を分けた。setup、hash／event／disk IO、GPU／wire／UIは区間外。時間付き`operation-samples.tsv`は比較rawから除き、commands・64個の完全Save・全event・最終Saveを前後／Runtime間で照合した。

代表としてprepare-stepの64 sampleを記す。括弧内はp50／p95 ms。

|経路／case|変更前p50／p95|変更後p50／p95|64 sample累積managed allocation・bytes（前→後）|
|---|---:|---:|---:|
|CoreCLR ground|88.1042／196.9524|76.6209／177.5572|6,608,701,160→6,063,099,808|
|CoreCLR stage|172.2834／259.9829|160.0053／214.6949|9,930,360,232→9,169,948,344|
|NativeAOT ground|105.1939／186.2015|91.0006／171.9595|6,618,090,216→6,074,179,440|
|NativeAOT stage|200.3218／333.8738|185.4305／253.6966|9,942,987,696→9,183,297,056|

allocationは64区間のprocess内累積確保であり、live heapや常駐memoryではない。全GC世代差と各sampleを保持する。CoreCLR groundの最大値はbefore1050.895／after844.443msであり、短いp50／p95の低下から安定64Hzを認証しない。4操作すべての一様な速度向上を主張せず、詳細のmean／最大／GCは各`before/after-operations-<Runtime>/report.json`とsamplesを参照する。

## 再確認と事後移設

`eng/verify-physics-controller-proof.ps1`へ保存したhelperは測定時の外側draftと全bytes同一、SHA256 `ebd0b21e8cadc8dd2e964f92c2845c67d7b8d4bf29478448dba795b67d1f6950`。**受入済みBEFORE checkoutと工程2の受入製品が必要**で、全before成功後に候補2 Capsule sourceを意図的に適用する。current AFTER checkoutでblind rerunする日常確認ではない。引数例と停止条件は[v2契約](../spec/physics-controller-proof-performance-v2.md#保存した確認入口)を読む。原本を再分類／上書きせず、新outputを用いる。

`tests/Engine.Physics.ControllerOperations.Probe`へcsproj／Program／READMEを移設した。Programは原計測とbyte-identical、SHA256 `8521ec6a8cdf323bd52ed03e5059ab93869cf7d76b12f03baf72cf988b1e2efe`。csproj差は既定EngineSourceRootの`../worktree`→`../..`だけ。この配置からのBuild／実行は未実施で、移設成功を計測原本から推定しない。helperも移設位置から再実行していない。

次は工程4の限定dynamic押し返しを数値→一般ECS／UUID Sessionの順に受入する。回転床／Joint混在、長期・大規模性能、ARM64／他Target、全旧suite／G5／clean clone／CI／正式Alpha保存点は後続。今回のdocs／tooling整理でCommit／branch変更・新Buildを行っていない。
