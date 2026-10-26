# 米の局所区間Solverの進捗

2026-10-10。[v5契約](../spec/physics-rice-local-solver-v5.md)／[v4の結果](physics-rice-persistent-progress.md)。ユーザーが指定した局所予測、Tick単位の準備、非競合Jobs、密集pileの位置解法を、明示 `LocalContacts` へ実装した。現時点のv5はv4より重く、64Hzの15.625ms/Tickには届いていない。Lab／Probeの既定cachedは維持し、v5を既定へ採用しない。

## 四項目の実装範囲

| 項目 | 現在の実装 | 残る境界 |
| --- | --- | --- |
| 局所予測・通過防止 | TickのCOM箱＋成分別shape extentからgroupを作り、相対運動と分離証明で局所幅を選ぶ | 一つの密集group内では同じ幅。連続0.25mm侵入・厚いrimのCCDは未認証 |
| Tick単位の接触準備 | pair／wallのslot、同接触集合のphase、完全一致する数値row Kを再利用 | 失効近傍はrefresh。Narrowphase厳密一回ではない |
| 非競合Jobs | 二点blockをBody競合のないphaseへ割り当て、range128でcaller所有のCore Jobsへ接続 | group間の並列実行は未実装。Jobsの普遍的な倍率は認証しない |
| 密集pileの位置解法 | COMと角poseの局所NGSを品質不足時だけ区間最大4sweep。終端COM repairを廃止 | 区間のhalve／retryとfresh品質確認の費用は残る |

物理Impulse後の近傍移動は約0.5mm以下。NGSの全補正経路のCOM min/maxと回転extentを記録し、候補箱／extentを単調に拡張する。同groupの新partnerは現在区間を再実行し、別groupの新partnerはTick開始からgroupを作り直す。Tick試行上限16を超えれば状態を公開せず拒否する。

区間開始と終端のfresh侵入上限は0.25mmを維持する。近傍では物理移動と累積NGSを、pairなら `2*Radius-InternalDepth-128raw`、床／球面内部なら `Radius-InternalDepth-128raw` 以下に制限する。これは中心線の完全通過を防ぐ余裕であり、区間内の侵入が常に0.25mm以下という証明ではない。開口の既存admissionと外側粒の扱いを保ち、rim近傍を内部球面の証明へ含めない。

v5のSoft Stepはω2048、2biased pass＋積分後hard relaxation。米間rowは接触から約0.05cm先まで準備し、持続witnessとgapを更新する。NGSはVelocity／world angular momentumを変えない。W05はcontact180bytesで、groupごとに異なる区間dtを各contactのPreviousStepへ保存する。旧v2／v3／v4と一般Rigid Worldは維持する。

## 限定確認

限定Windows x64 CoreCLR／Releaseの同じ旧W02 Tick128保存から、1,000粒16Tickのあおりを実行した。[worker4初回](../artifacts/physics-rice-local/toss-v1-1000-16/report.json)では再実行16Tick、Load suffix16Tick、negative／copy確認がpass。[worker1](../artifacts/physics-rice-local/toss-v2-worker1-1000-16/report.json)と後述の数値cache版も最終Saveが一致した。worker4の実Jobs dispatchはこの1,000粒runで観測しており、小fixtureのworker一致と分けて扱う。

共通の最終Save SHA256は `dc81a7613f5861ce945ad311e11188966b95f4d23cea957bfe9ba65d723d4293`、1,668,344bytes。最大侵入は内部統計の米間0.226898mm、鍋／床0.140533mm。標本oracleは米間0.133745mm、鍋／床0.0982285mmで、標本値を全Tick最大へ読み替えない。これらはrow近傍の最終変更より前の16Tick試行の記録であり、最終製品の6秒認証へ拡張しない。

[最終Sourceの11fixture](../artifacts/physics-rice-local/fixtures-accepted/local-fixtures.json)は `Passed=true`、worker1／4、各fixture最大4Tickを確認した。開口±1rawの二fixtureはTick1を受理し、Tick2を `RICE_LOCAL_REPAIR_MOVEMENT` で安全に拒否する境界guardの確認で、厚いrimを通過できる物理応答の認証ではない。この小suiteでJobs dispatchは観測しておらず、Tick予測restartを16回使い切る拒否分岐も未確認。

## 採用したcacheと不採用の反復増加

同じ旧保存・Tick128〜144・worker4・warmup0・profile有効の短い比較。Step時間にはSave／replay／独立oracleを含めない。

| 試行 | 平均ms/Tick | 最終Save | 判断 |
| --- | ---: | --- | --- |
| [旧準備](../artifacts/physics-rice-local/toss-v1-1000-16/report.json) | 360.505 | 共通SHAと一致 | cache前の対照 |
| [完全一致する数値row cache](../artifacts/physics-rice-local/toss-v3-cache-1000-16/report.json) | 321.950 | 共通SHAと一致 | v5内で保持 |
| [wide phaseのみ4biased pass](../artifacts/physics-rice-local/toss-v4-wide-four-1000-16/report.json) | 352.666 | 別SHA | 悪化で不採用、2passへ復元 |

row cacheはarm・法線・Axisの完全一致だけで準備結果を再利用し、2biased pass間の同じblock行列も再使用する。Saveと再実行／Load／negative確認が一致している。短いcold窓の約10.7%減を長期性能やJobs単独の利益へ拡張しない。数値cache版も全16Tickが15.625msを超えた。

wide phaseの反復追加は位置補正を減らしたが、拘束処理が増えて時間が悪化した。品質上限とSoft Stepの2passを保ち、追加反復を通常経路へ残さない。旧v4の別軌道・6秒結果とこれらの16Tick結果を純粋な改善倍率として比較しない。

## 6秒試行の失敗と修正

[初回1,000粒384Tick試行](../artifacts/physics-rice-local/final-1000-384/report.json)はTick132までを受理し、Tick133を `RICE_LOCAL_REPAIR_MOVEMENT` で拒否した。拒否直前の修正後侵入は米間1614raw・鍋1247rawでInternalDepth1630raw以内だったが、NGSの累積移動予算を超えた。受理済み状態と失敗原本を保持する。全384Tick・あおり二回の完走として扱わない。

NGSはfresh品質超過時だけ呼んでいたが、全てのPositionSlop超過rowに正のrhsを設定し、許容侵入内の接触にも余分な補正を要求していた。InternalDepthを超える違反rowだけ従来のPositionSlopへ戻す正のrhsを作り、許容内rowはrhs0とした。二点blockのK01が負なら許容内rowにも連成補正が生じるため、厳密に違反rowだけが動くとは扱わない。

さらにfar分岐のNGS予算が接触表面のmarginを使い、中心線までの安全な余裕を使い切れていなかった。床／鍋はmarginにRadius、pair証明は2Radius＋Radius/2、AABBはreachを戻し、中心線の分離下界から物理移動と128rawを差し引く方式へ修正した。物理移動guard、終端侵入cap、中心線の128raw余裕を維持する。[同じTick132保存からの16Tick回帰](../artifacts/physics-rice-local/repair-far-budget-132-16/report.json)はTick148まで受理し、平均282.558ms、serial再実行16／Load16／negative確認が一致した。

## 最終Sourceの再開確認

[Tick132→384の最終252Tick](../artifacts/physics-rice-local/final-132-384/report.json)は限定Windows x64 CoreCLR／Release、1,000粒、worker4、warmup0、profile有効。初回失敗runの受理済みTick132 W05を入力して再開し、二回目のtoss入力Tick256を含めてTick384まで受理した。旧実装の132Tick prefixと修正版の252Tick suffixの連続であり、最終版だけのcold384Tick確認ではない。受理済み132Tickと旧v4の成功済み6秒は繰り返していない。

| 最終Sourceの実行 | Tick数 | 平均ms | p95 ms | 最大ms | 15.625ms超過 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Tick132→384再開 | 252 | 368.921 | 558.886 | 759.034 | 252 |
| [cold Tick0→16](../artifacts/physics-rice-local/cold-accepted-16/report.json) | 16 | 224.553 | 311.169 | 325.215 | 16 |

252Tick全てのfresh品質を受理した。米間・鍋／床の侵入最大は内部統計で双方0.248718mm、標本oracleは米間0.248496mm、鍋／床0.247555mm。標本を全Tick最大へ読み替えない。serial再実行16Tick、Load suffix32Tick、negative／copy確認は全て一致。最終Saveは1,159,844bytes、SHA256 `f515d08a618d32d426d9560d4a14d52c68dfa7af53d1981915916d773f609aff`。

終端COM repairは0。局所NGSはTick合計最大53sweepで、区間あたり最大4との違いに注意する。group最大1、Body積分最大32,000、受理区間最大32、実Jobs batch最大10,512、候補の全Tick restart最大0。密集groupの内部で高速粒と他粒のclockをさらに分ける構成は未実装で、このrunでは局所group化による積分数の削減が十分に働かなかった。

同じ最終Sourceのcold16Tickは米間0.243530mm・鍋／床0.200348mm、serial再実行16／Load16／negative一致。最終Sourceからの初期落下と失敗保存からの回帰を限定して確認したもので、cold384の代用にはしない。

## Lab・製品・整理

Labの `product-20261010-230440-c4d179` へ検証済みCore／Physicsをbyte一致で再利用した。[local保存再開smoke](../artifacts/physics-rice-local/lab-local-load-smoke/summary.json)は1,000粒・worker4でTick384→388を受理。[既定cached smoke](../artifacts/physics-rice-local/lab-default-cached-smoke/summary.json)は256粒cold4Tickを受理した。いずれもCPU CLI、RenderedFrames0で、新しいGPU描画・録画は確認していない。

最終Source／Probe／Lab製品のmetadata、原本と再現保存、私有cache・重複生成物の整理結果は `artifacts/physics-rice-local/completion.json` に別記する。共有tools／packagesと旧成功証拠は保持し、不要な再実行で容量を増やさない。

[旧v4互換確認](../artifacts/physics-rice-local/v4-compatibility-32/report.json)は同じ旧W02 Tick128から32Tickを実行し、変更前のSave SHA `7b666e7dbbfcb165dc75a351d8d835953a2b3dbf6fcae38bd028ba1217979c85` と一致した。最終Buildは警告0／error0、更新したPowerShell二wrapperの構文確認もpass。対象189入力と最新製品32fileのhashは整理後も一致しており、全engine受入へ拡張しない。

[整理記録](../artifacts/physics-rice-local/cleanup.json)に153file・35,941,708bytesの削除を記録した。私有build、旧Lab、重複snapshotとConsole全文を回収し、失敗Tick132・warm Tick128・受理Tick384の三保存、小JSON原本、最新のLab／Probeを残した。過去の共有tools／packages／Rendering製品は維持する。

## 性能課題と次の判断

四項目は実験基盤として接続できたが、最終252Tickも全て64Hz予算を超え、v5は旧v4より重い。局所化しても密集した米は一つのgroupへ結合し、全1,000粒の反復が残る。次の対象は密集group内部の局所clock／処理量、候補拡張による区間再実行、接触準備、phase実行、区間品質確認の費用。品質上限を緩めたり、未達のv5へ既定を切り替えたりして64Hzを達成したとは扱わない。

一般ECS／SDK接続、NativeAOT、GPU描画・録画、GPU込みhost64Hz、別CPU／他Target、長時間と正式出荷受入は今回の確認に含めない。v4の結果をこれらの認証へ引き継がない。
