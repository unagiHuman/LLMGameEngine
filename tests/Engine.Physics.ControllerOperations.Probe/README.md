# Controller通常操作のCPU計測

元の独立 `artifacts/physics-next/operations-draft` projectは、2026-10-06の `artifacts/controller-proof-v1/report.json` で変更前／変更後・Windows CoreCLR／NativeAOTの計測を受入した。原本SHA256は `a63ee5a37de968c290a422100b633e06104cf803e2c81e696993141f791071bb`。このtests配置への移設後はBuild・実行していない。`Program.cs`は計測済みdraftと全bytes同一で、SHA256は `8521ec6a8cdf323bd52ed03e5059ab93869cf7d76b12f03baf72cf988b1e2efe`。csprojの変更は既定`EngineSourceRoot`を`../worktree`から`../..`へ変えた1か所だけであり、移設projectのBuild成功を原本から推定しない。

このprojectの既定参照先はcheckout rootの `../..`。同じprojectを別Sourceと比較するときはrestoreとbuild/publishの両方へ `-p:EngineSourceRoot=<absolute source root>` を渡す。SDK8とは独立した計測用exeであり、Sampleの公開production APIを参照する。Build/GPU排他を確保してから、新しい私有 `--artifacts-path` と製品directoryを使う。production source、固定baseline、goldenはこのProbeから変更しない。

共有lockを書き換えない私有offline restoreでは `-p:RestorePackagesWithLockFile=false -p:RestoreLockedMode=false -p:NuGetLockFilePath=<private>/unused.lock.json -p:EnableGameDevelopment=true -p:NuGetAudit=false` を明示する。Runtimeごとに `-r win-x64 -p:PublishAot=false/true`。NativeAOTのWindows SDK参照は既存Probeと同じ固定26100.9169。

起動引数は `--save <固定109820bytesのuser.devhost> --output <new> [--case both|ground|stage]`。固定保存は `artifacts/controller-snapshot-v2/artifacts/cdev-v1/Console-Sample-CoreCLR/user.devhost`、SHA256 `50d9f8b1c82817b4ad9e85134ab76281ce3c2d436d749138743782106d25c9d3`。

既定はground→stageの順に各64Tick、同じraw X=S/256のinputとstepを交互に128command。groundは初期支持fixture、stageは上記保存を `DevelopmentOwner.Load` で1回だけstrict復元する。setupはoperation時間に含めない。通常操作として `DevelopmentOwner.Prepare` のowned Game Copy/Fork、Execute、canonical Saveを測る。`owner.Game` のowned Fork＋`Game.Observe`、`DevelopmentOwner.Save`は別区間。GPU、wire、UI、hash計算、event保存、disk IOはoperation区間に含まない。

`report.json` と `operation-samples.tsv` はRuntime/PID・時間・whole-process累積allocation/GC差を含む。これらのhashをCoreCLR/NativeAOT一致条件にしない。各caseの `initial.devhost`、`commands.tsv`、`states.tsv`（64個の完全Saveとhash）、`events.bin`（全contact/Trigger/topology/Controller hit）、`final.devhost` は時間とprocess識別子を含まず、同fixture/commandsによるbefore/after・Runtime間の全bytes照合に使える。

p50/p95は64個の実測値をnearest-rank `ceil(p*N)-1` で計算する。除外したsampleや非報告warmupはない。初期JIT/GCを含み得る単一passで、stageはground実行後のprocess warmupを共有する。比較では同じcase、順序、入力、commandsを使う。Console応答時間や一般的なtail latencyの保証には広げない。

全前後確認入口は `eng/verify-physics-controller-proof.ps1`。保存したhelperは外側 `verify-controller-proof-draft.ps1` とbyte-identical、SHA256 `ebd0b21e8cadc8dd2e964f92c2845c67d7b8d4bf29478448dba795b67d1f6950`。このhelperは受入済み変更前source checkoutと前工程の製品／reportが必要で、全beforeが成功した後に候補の2 Capsule sourceを意図的に適用する。現在の変更後checkoutへ無条件再実行する日常helperではない。引数・時計・原本の扱いは [v2契約](../../spec/physics-controller-proof-performance-v2.md) と [進捗](../../plans/physics-controller-proof-performance-progress.md) を参照する。移設helper自体はこの位置から再実行していない。
