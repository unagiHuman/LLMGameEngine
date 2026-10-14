# 物理エンジンのCodex Cloud引継ぎ

2026-10-15の[残留負荷の再計測](physics-rice-load-audit-progress.md)／[計測契約](../spec/physics-rice-load-audit-v1.md)：通常平均23.35／22.57ms、83/128Tickが予算超。終端static gridのbatch／SIMD、Coverage重複葉、鍋guardを次の対象へ。prepared最大成分999〜1000で単純island分割は難しい。計測用patchのみ、通常214C#／7設定は89bc556と同一。以下は履歴。

2026-10-13のCloud米の[二接触支持block検証](physics-rice-contact-block-progress.md)／[契約](../spec/physics-rice-contact-block-v1.md)：双方unsafeのv1とsafe partnerへの先取りv2を同一DLL OFF／ONで比較。全18reportの品質・自己Replay／Loadと、blockを実行した拒否Stepの公開状態保持が合格。v2の支持チェックは約5.4〜5.5%減だが、全Step初回+4.8%／二回目−5.8%、両窓p95悪化で通常採用見送り。[再構成patch](../prototypes/physics-rice-contact-block-candidates/README.md)と失敗を含む全原本を保持。通常214C#／7設定は23e5f46（数値b528705）と同一、64Hz未達。次は局所時間分割・静止判定。以下は各時点の履歴。

2026-10-13のCloud米の追加検証：[NativeAOT・固定予測基準・保存幅hintの結果](physics-rice-frame-aot-progress.md)／[契約](../spec/physics-rice-frame-aot-v1.md)。4方式・全32runの品質と自己Replay／Loadは合格。NativeAOTは速度利益未確認、固定予測基準はbox走査約16〜21%省略だが対象時間の改善不安定、保存幅二案は失敗削減と成功substeps増加が相殺するため通常採用見送り。[再構成patch](../prototypes/physics-rice-frame-aot-candidates/README.md)と全原本を保持。通常214C#／7設定は32567b2（数値b528705）と同一、64Hz未達。次は木query削減と局所時間分割・静止判定・接触block。以下は各時点の履歴。

2026-10-13のCloud米の[局所更新・探索並列の検証](physics-rice-local-parallel-progress.md)／[契約](../spec/physics-rice-local-parallel-v1.md)：二案を実装し保存・再開・品質と全公開work一致を確認したが通常採用見送り。局所案はcommon変更で全域fallbackが約94〜100%、box省略46.44／0Body/Tick。探索並列2／4workerは結果cell48→16bytesのv2も含む全8窓でCurrentDiscoveryが約7.6〜28.1%悪化。初期化費・同期・割当・ばらつきを保持、sourceを復元できる[patch](../prototypes/physics-rice-local-parallel-candidates/README.md)を保存。通常214C#／7設定はb528705と同一、64Hz未達。次はcommonに依存する全域予測と密集接触の逐次依存を再検討する。以下は各時点の履歴。

2026-10-12のCloud米kernel：[最新進捗](physics-rice-kernel-progress.md)／[契約](../spec/physics-rice-kernel-v1.md)。closest-point投影を範囲限定Int64へ絞り、端点では除算を省略。Step／接触列・候補列等の6methodを最初から最適化tierでコンパイルする。最終214source／7設定、projection149case、Default二W09＋旧CCD／TierOff二W09の全Save29・全公開work42／17／7と自己Replay／Load、fresh160再開／拒否保持が一致。Default平均24.510→21.410ms／34.871→31.143ms（12.65%／10.69%減）だが、二回目median・最大・超過は悪化し新45/64Tickが予算超過、64Hz未達・全Step利益未確定。TierOffはprocess全体の別診断で新16.688／20.001ms、二回目は微増・28/64超過。R2Rと接線zero算術は見送り、全原本とpatch保持。global PGO／GC／affinityは変更せず、cold費・指定methodのdynamic PGO制限とchild JITを明記。次は現在探索・速度解決・Coverageと保守的な時間分割の恒常処理量。Linux managed CPU限定、製品hashと条件は専用進捗へ。以下は各時点の履歴。

2026-10-12のCloud米の変更範囲最適化：[最新進捗](physics-rice-range-progress.md)／[契約](../spec/physics-rice-range-v1.md)。支持の局所速度比較を31,000→255／26,000→218Bodyへ絞り、Order→Supportで15,688／14,640行の再走査を共有。球CCD族の接線を144→112bytesへ縮め、追加bitmapを含む固定payloadを約1.996MiB削減した。最終213source／7設定、全Save／29統計・既存workと新支持6項の自己Replay32／Load16、focused・旧CCD・fresh160再開／拒否保持は一致。最終平均37.901→36.299ms／24.989→26.150msで二回目は悪化、新側52/64Tickが予算超過で64Hz未達・速度利益未確定。現在位置cache・木SIMD二案は対象phaseの利益未確認で通常採用せずpatchと全原本を保持した。同DLL traceのJIT14/64窓・測定GC0は尾の診断で、通常速度へ混ぜない。次はwarmup／ReadyToRun／NativeAOT等でJITの尾と恒常物理負荷を分ける。Linux managed CPU限定、製品hashと詳細は専用進捗へ。以下は各時点の履歴。

2026-10-11のCloud米予測共有：[最新進捗](physics-rice-current-prediction-progress.md)／[契約](../spec/physics-rice-current-prediction-v1.md)。成功Coverageの予測を同じ試行の直後のCurrentDiscoveryへ共有し、初回54,000／二回目64,000Body分の再計算を省略。追加配列なしで丸め・checked順・候補／反復・warm／保存を維持し、全Save／29統計・既存work、各自Replay32／Load16の新Current2項、focused26＋Future16、旧CCD・fresh160再開／拒否保持が一致した。平均18.978→18.876ms／21.382→20.737msだが両窓p95・最大が悪化し、33/64Tickが15.625ms超過で64Hz未達。旧同一DLL対照約15.8%差も保持し全体速度利益は未確定。次は支持の全Body速度比較・copyを変更Bodyへ絞る案。Linux managed CPUの限定結果で、製品hash・原本は専用進捗へ。以下は前工程の履歴。

2026-10-11の最新は[現在接触・行準備の再利用](physics-rice-preparation-progress.md)／[契約](../spec/physics-rice-preparation-v1.md)。endpoint allowanceと成功済み距離平方、normal逆質量、摩擦2軸の速度差、支持topologyの新slot追加、call共通dt divisorの6変更を実装。allowance加算91.01%／91.11%、支持edge準備9.89%／11.03%を省略した。全Save／29統計・既存work、各自Replay32／Load16の新7公開work一致、focused・旧CCD・fresh1,000粒→160の再開／拒否保持を確認し、初回normal準備量はprivate診断で別観測する。平均18.933→18.186ms／21.001→20.504ms、二回目p95と旧CCD平均の悪化も保持し、31/64Tickが15.625ms超過で64Hz未達。旧同一DLL対照約15.8%差があり速度利益は未確定。丸め・checked順・候補／warm／反復と既存準備の失効寿命を維持。原本・製品hashと結果は専用進捗へ。以下の私有Build手順を継続使用し、過去の最新・次は各工程の履歴として読む。

2026-10-11の最新工程は[米の知見から共通物理への反映](physics-engine-feedback-progress.md)／[契約](../spec/physics-engine-feedback-v1.md)。PhysicsMathのUInt64平方根へMath.Sqrt hint＋隣接整数平方のexact確定を共有し、GrainRootも同helperへ接続した。RigidFrictionのKxx／Kyy初回準備で成功済みCrossを再利用し、一接触あたり4回を削減。公開API・丸め・checked例外順・保存・反復を維持する限定実装で、Linux focusedの平方根67,777／対角2,311caseと4World各32Tick・Load/Fork16、米Save／29統計・workの一致を確認。UInt64局所中央値約9%・同process摩擦32pair約14%短縮、初回摩擦悪化を保持し全World利益は未確定。focused CLIはEngine.Physics.WorldProbeの`--case feedback-verify`（独立数式・旧kernel／一般World保存再開・拒否）と`--case feedback-cost`（有界kernel／代表World計測）、`--case feedback-paired-cost`（同process対角32pair）、`--runtime CoreCLR --variant baseline|candidate --output <new-absolute-directory>`を使う。製品path・結果は専用進捗を参照し、RiceProbeの私有出力へ混ぜない。米の候補／trial cacheと0.25mm品質を一般Worldへ流用せず、Linux managed CPUの対象だけを確認する。GPU／Native／SDK・全World高速化・長期64Hzは未確認。以下の最新・次は前工程の履歴。

2026-10-11の最新は[初期候補共有・Future集合走査](physics-rice-roster-progress.md)／[契約](../spec/physics-rice-roster-v1.md)。Adaptiveの終端静的gridを次Tickへ共有（初回27/32／二回目21/32hit）し、dense Futureで準備済みrankを省略。FuturePairVisitsは平均29,335.5→17,782.21875／31,271.15625→18,992.8125、39.38%／39.26%減。基準af2b018との同じW09入力二窓各warm32→再Load→測定32でSave全byte／29整数統計・品質・既存guard／proof／support等のworkが一致し、自己Replay32／Load16suffixは新workも一致。平均21.932→20.535ms／24.177→23.486ms、p95は53.253→51.598ms／42.101→51.070ms、二回目maxも51.260→53.552msへ悪化。新側42/64Tickが15.625ms超過で64Hz未達、過去の同一DLL対照約15.8%差があり速度利益は未確定。新規1,000粒→160のReplay16／Load32／negative-copy、旧CCDのwarm32＋測定32厳密一致・自己Replay／Load、adaptive27＋grid12／Future54を確認。次は現在接触discovery約4.00／4.16msとnormal／friction／supportのVelocity約4.42／5.27msの更新範囲・二重準備削減。Linux CPUの限定確認でGPU／Native／SDKは未認証。最終製品・原本は専用進捗へ。下記私有Build手順は継続使用し、以下の最新・次は前工程の履歴。

2026-10-11の最新は[同位置retryの幾何再利用](physics-rice-geometry-progress.md)／[契約](../spec/physics-rice-geometry-v1.md)。SphereAdaptiveのpair gapと鍋discovery sample／lazy normalを再利用し、pair gap評価を20.69%／26.23%削減。最終stage3の非trace平均21.711→21.117ms／24.296→23.287ms、全Save／29整数統計・既存派生work・品質を維持し、各自Replay32／Load16suffixはGeometryWorkも一致。新側43/64Tickが15.625ms超過で64Hz未達、前工程の同一DLL対照約15.8%差を踏まえ全Step速度利益は未確定。次は初期grid／Future候補rosterの訪問量削減、refitは約0.04msで優先度が低い。最終製品・計測範囲・原本は専用進捗へ。下記私有Build手順は継続使用し、以下の最新・次は前工程の履歴。

2026-10-11の最新は[予測共有・整数AABB SIMDの進捗](physics-rice-simd-progress.md)／[契約](../spec/physics-rice-simd-v1.md)。Coverage→Futureのpending共有で追加配列・追加全Bodyループを除去、Adaptiveの整列AABBへAVX2を限定導入。計測付きcollector局所中央値は約半減、全Save／29統計・品質・再開・拒否保持・旧CCD一致。全Stepは初回短縮／二回目悪化、同一DLL対照も約15.8%差で全体速度利益は未確定、64Hz未達。次はtree query／refitと現在候補の幾何準備、大きなCPU尾の原因確認。基準23dbc2b・W09 warm保持・192source／製品／原本は専用進捗へ。下記私有Build手順を継続使用し、以下の最新・次は前工程の履歴。

2026-10-11の最新は[候補証明・摩擦走査の進捗](physics-rice-adaptive-frontier-progress.md)／[契約](../spec/physics-rice-adaptive-frontier-v1.md)。dense Futureから直後guardへ必要集合を渡し、摩擦必要行と球pairの対称丸め積を再利用した。3184fc1との同条件平均21.667→20.262ms／23.977→23.043ms、全Save／29統計・品質・再開・拒否保持・旧CCD一致、64Hz未達。次は初回domain／refitと現在接触の幾何・witness準備。baselineは前工程の凍結製品、W09入力はwarm保持、最終製品・比較条件を専用進捗へ記録。以下の「候補証明／行準備を次」とする記述は前工程の履歴。

2026-10-11の続きは[候補探索・支持行走査の進捗](physics-rice-adaptive-scan-progress.md)／[走査契約](../spec/physics-rice-adaptive-scan-v1.md)。SphereAdaptiveの空間索引と支持gateの依存伝播で、leaf83〜85%／gate33〜36%を削減し、同じW09 warm入力の全Save／29統計を維持した。全Tickの速度利益は未確定で64Hz未達。次は候補証明・接触行準備の更新範囲。比較入力はwarm保持のW09で、以下の旧CCD対v9変換窓と性能値を混ぜない。再開時は専用進捗の最終製品・測定条件を参照し、下記私有Build手順を継続使用する。

2026-10-11の再設計は[SphereAdaptive進捗](physics-rice-adaptive-progress.md)／[v9契約](../spec/physics-rice-sphere-adaptive-v9.md)。明示adaptive／Sphere／W09で全体細分化と全行再準備を減らし、同hostのあおり平均35.049→23.842ms／35.934→26.495ms。64Hzは未達。品質・自己Replay／Load・拒否保持、旧CCD全Save／整数統計一致、新規1,000粒の二回目あおりまで確認した。次はdomain query・候補証明と支持scanの更新範囲を絞る。以下の相対COMを次とする記述は前工程の履歴。私有CPU Build手順は継続使用する。

2026-10-11 Cloud実行後の現在地は[相対COM差・摩擦行準備の進捗](physics-rice-relative-com-progress.md)／[契約](../spec/physics-rice-relative-com-v1.md)。LinuxのCPU入口を固定SDKで確認し、本書の相対COM共有とSphere摩擦応答の再利用を実装した。保存・整数統計・品質を維持し、全Tick短窓平均35.475→34.870ms／38.009→37.837ms、64Hz未達。次はCandidateCoverage／Velocityの処理量削減。以下の開始手順とWindows値は引継ぎ時点の記録、私有Build手順は引き続き使用できる。

2026-10-11。このローカルセッションをCodex Cloudへ引き継ぐための開始点。GitHubは `unagiHuman/LLMGameEngine`、開始branchは `main`。全ローカル開発の統合基点は `a2ebd6515f31437a3bd4c4ce4543ef06a3bdd689`、物理の最終実装commitは `f5bd2ec`。本書追加後のmainを使う。統合範囲・確認は [全セッション統合記録](local-main-integration-20261011.md) にある。

## ユーザーの目的と現在地

決定論的なC#物理エンジンをゲームのテスト・試遊で使う。現在の主対象は中華鍋をあおるチャーハンシミュレーターで、**球形当たり判定の米1,000粒を64Hz、15.625ms/Tickで動かす**。出荷認証を目的とした全Target・全機能の反復検証は求められていない。

一般Worldは回転形状、Material、Joint、Controller、Query、CCD、Sleep／Island、ECS／Jobs、共有Worldのラグドール、Game／Lab／Consoleと手動Step・fixed timestepを実装済み。ただし米用 `Engine.Physics.Grains` の限定Solverと一般Worldの性能・対応範囲を混同しない。一般Worldの後続は [処理量の再構成](physics-work-reduction-plan.md)／[規模と性能の記録](physics-large-world-progress.md) を参照する。

米は球形化、持続接触とwarm start、相対予測／CCD、Tick準備、compact rows、grid cell／candidate prefix、既知接触slot再利用まで進んだ。明示 `--solver ccd --shape sphere` が最新経路。公開既定のcached／Capsuleは維持している。

- 最新受理内容：[接触slot再利用](physics-rice-contact-slots-progress.md)／[契約](../spec/physics-rice-contact-slots-v1.md)。壁のStore更新単体は約10.4%短縮したが、全Tick交互32は **22.591→22.487ms**、30/32が予算超過。中央値／p95は微増し、64Hzは未達。
- 同比較の全Save・整数統計・goldenは一致。CCD12、二回目あおり32／Replay16／Load32が成功。米間最大0.248413mm、鍋床0.190277mm、逃出0。
- 上記はWindows x64／CoreCLR10.0.12／SDK10.0.401／Release／worker1の限定記録。クラウドの別CPUやLinuxで同じ性能を認証したものではない。
- main統合後は球形米1,000粒のTick288→292と旧Capsule256粒の4Tickを確認し、各21項目が直前受理版と一致。過去の成功suiteは反復していない。

## 次に着手する順序

1. クラウドで下記CPU入口をBuildし、4Tickだけ実行して再開環境を確認する。
2. `RiceGrainPersistentContacts.cs` の接触探索で求める**相対COM差をdrift／分離証明／Sphere witnessで共有**し、重複読取・減算を削減する。既存Q16丸め・計算順とcounterを保てる限定変更から試す。
3. 同じクラウドhost・入力でbaseline／candidateを短く比較する。全体利益が小さい場合は、[Tick準備の残課題](physics-rice-tick-preparation-progress.md) に従いgap／warm準備・速度拘束・候補／CCD guardの重複計算を測って次の対象を選ぶ。

相対COM差の共有だけで64Hzに届く根拠はない。候補数・反復数・誤差上限を緩めて速度を達成しない。固定小数点の演算／丸め、候補順、warm継承、W08保存、拒否時の受理状態保持と再試行を維持する。品質0.25mm、最大32repairを維持する。別の数値解法へ変更する場合はexact再利用と分けて扱う。

SphereCcdのProbeはworker1限定。複数workerのCLIは旧local Solverの経路なので、SphereCcdのJobs対応・worker決定性を既に確認済みと扱わない。

## Codex Cloudの環境準備

[公式の開始手順](https://learn.chatgpt.com/docs/cloud) に従い、Cloudの環境作成／選択でGitHubの `unagiHuman/LLMGameEngine` を指定する。新環境の場合はセットアップ結果を確認してPublishする。[環境設定](https://learn.chatgpt.com/docs/environments/cloud-environments) の準備会話には次を渡す。

> mainの plans/physics-codex-cloud-handoff.md を読んで、CPU物理開発用の環境を準備してください。global.jsonどおり.NET SDK 10.0.401を用意し、Engine.Physics.RiceProbeだけをCoreCLRでrestore/buildしてください。下記の私有出力・lock保護を使い、4Tickのsmokeを一度だけ確認してください。準備に必要なSDK配布先とNuGetへのアクセスを設定してください。Linux対応は今回の結果で判断し、Windows用SDK一式・Vulkan可視Lab・全root Buildをセットアップの必須条件にしないでください。

RiceProbeは `Engine.Physics` → `Engine.Core` のmanaged 3projectだけを参照し、この経路にWindows API／P/Invoke依存は見つからない。SDK10.0.401が完全固定、net10.0／C#14、警告はerror扱い。AOT互換解析用のNuGet依存は必要。**以下のLinuxコマンドはソースから確認した案で、このローカル引継ぎ作業ではLinux実行していない。** x64以外ならRIDを環境に合わせる。

```bash
set -euo pipefail
test "$(dotnet --version)" = "10.0.401"
task_tmp="$(mktemp -d /tmp/llmge-rice.XXXXXX)"
project="src/Engine.Physics.RiceProbe/Engine.Physics.RiceProbe.csproj"
private_args=(
  -m:1 -nr:false -p:UseSharedCompilation=false -p:PublishAot=false
  -p:NuGetAudit=false -p:RestorePackagesWithLockFile=false
  -p:RestoreLockedMode=false "-p:NuGetLockFilePath=$task_tmp/unused.lock.json"
)
dotnet restore "$project" -r linux-x64 \
  --artifacts-path "$task_tmp/build" "${private_args[@]}"
dotnet build "$project" -c Release -r linux-x64 --no-restore \
  --artifacts-path "$task_tmp/build" -o "$task_tmp/product" "${private_args[@]}"
dotnet "$task_tmp/product/Engine.Physics.RiceProbe.dll" \
  --grains 1000 --solver ccd --shape sphere --ticks 4 \
  --output "$task_tmp/smoke"
git diff --exit-code
```

私有restore契約は既存 `eng/verify-physics-rice.ps1` と同じ。tracked package lockとglobal.jsonを環境都合で書き換えない。既存PowerShell wrapperは `.tools/dotnet/dotnet.exe`、win-x64、ローカルNuGet cacheを前提とするためLinuxへそのまま流さない。Build成功とLinuxでの物理一致確認は別に記録する。

セットアップのshell変数が新しい開発タスクに残るとは限らない。開始時に実製品pathを確認し、利用できれば再使用する。見つからなければ上記Build blockで私有製品を確保し、後続コマンドの `task_tmp` をそのpathに合わせる。

## 変更に応じた必要な確認

接触／CCDを変更した時はソース内生成の12fixtureへ絞る。

```bash
dotnet "$task_tmp/product/Engine.Physics.RiceProbe.dll" \
  --solver ccd --shape sphere --ccd-fixtures --ticks 1 \
  --output "$task_tmp/ccd-fixtures"
```

あおりの同一入力が必要になった時だけ、現行baselineから一度生成する。

```bash
dotnet "$task_tmp/product/Engine.Physics.RiceProbe.dll" \
  --grains 1000 --solver ccd --shape sphere --warmup 128 --ticks 32 \
  --identity --profile --output "$task_tmp/first-toss"
```

`before-toss.rice.bin` はTick128。以後は `--load <同じ保存>` で再利用し、cold128を毎比較繰り返さない。候補を編集する前にbaselineの保存と製品を確保する。比較はSave全byteと整数統計、拒否・通過防止、短い時間内訳を使う。`--identity` は最大Replay16／Load32と計時外oracleを追加する。出力directoryは未存在が必須。`--profile` あり／なしの時間を混ぜず、Windows旧値とクラウド新値で改善率を算出しない。

## ローカルに残るもの・記録と容量

GitHubへ渡るのはsource／spec／進捗・素材。ignoredの `artifacts/`、`.tools/`、`.cache/`、受理済みWindows DLL、W08の原保存、private比較harness・生ログは自動転送されない。旧証拠へのリンクがクラウドに無いことを新たな失敗と扱わず、必要な入力はProbeから生成する。旧原本が必要な監査はローカルで行う。

`RiceLab` はignored Rendering／Vulkan／Silk製品を参照する。可視試遊・録画、Windows host全体の64Hz確認、NativeAOT／SDK／一般World・ECSへの横展開はCPU変更を固めてから個別に行う。

ユーザーは容量を重視する。必要な短いreport、再現入力一つ、失敗原本、source HEAD・製品hash・測定条件だけを残す。不要な自分の私有Build出力・重複保存・ログを整理し、他作業と共有cacheは削除しない。mainへ結果を返す時は変更点・確認範囲・未達を短く記録する。

## 開発タスクへ貼る開始指示

> unagiHuman/LLMGameEngine の最新mainから、この物理開発セッションを引き継いでください。AGENTS.mdと plans/physics-codex-cloud-handoff.md、plans/physics-rice-contact-slots-progress.mdを読んで、専用codex/ブランチで進めてください。目標は球形米1,000粒の64Hz（15.625ms/Tick）、現状はWindowsの短い同条件比較で約22.5ms/Tickです。CPU RiceProbeの最小確認後、相対COM差をdrift／分離証明／Sphere witnessへ共有する限定改善から着手してください。Q16丸め・候補順・warm保存・拒否保持、品質0.25mm／最大32repairを維持し、変更に必要な短い比較だけ行ってください。クラウドで同じ入力のbaselineと比較し、Windows性能認証とは区別してください。容量を使う全suite反復や可視Labの初期Buildを避け、必要な短い記録と再現入力を残して私有cacheを整理し、レビュー可能なコミット／PRへまとめてください。
