# 50Hz再試行の接触構造保持・局所速度解決

2026-10-15 JST、親`e291f63`。ユーザー指定の2案を[契約](../../spec/physics-rice-retry50-v1.md)に従って比較した。**いずれも通常採用を見送り、現行Refined gain100を維持する。** [集計](results.json)には通常wallと別CPU診断を分ける。既定はCompatibleのまま。通常の物理・API source236入力は変更していない。

## 比較の境界

1,000粒、SphereAdaptive／Sphere／固定50Hz／TickAligned50。元W12二入力のbody／warmをそのまま使う。25Tick warm→入力再Load→25Tick測定、相対0Toss、共通compiled consumer／元Core、Physics DLLだけ変更、計時scope OFF、独立process ABBA、各入力50標本。事前選択peakはfirst[0,9,12,13]／second[3,9,10,12,13]。異cohortの率や時計を合算しない。

品質production0.25mm／独立oracle0.2501mm、escape0、repair32、丸め・checked・固定dtを維持する。各reportの全Tickを独立499,500球間＋鍋／床oracleで検査し、自己Replay25／Load13を全Save・統計・公開workで照合する。

第1案は全Save bytes、29統計、40Adaptive／17Coverage／7Geometry値を対照と一致させる。実際の仕事を示すSupportTopologyBuildRows／SupportTopologyReuseRowsだけは差を許すが、合計は一致させる。反復・自己再開ではこの2項も一致が必要。第2案は別軌道の私有実験であり、新旧間のSave一致を要求しない。通常採用する場合は公開済みW12の数値契約を上書きせず、新profile／codecを追加する。

## 接触構造保持

`topology.py`は元のcold／cache／receipt条件を維持する。次のBeginTopologyで、以前のslot A/B・membership世代・active集合が一致するときだけ隣接heads／nextの保存を復活させる。dt依存Target／cutoff／warm倍率、dirty／unsafe、速度追跡とdense初回passは従来通り。追加配列はint[32768]＋long[32768]＝384KiB。Begin／Load／whole trial／Step finally／支持例外／endpoint変更／世代wrapで失効する。

v1はfresh200とfocused16条件（復元5／cold6／失効3／overflow1）、既存Refined API／codec／自己再開を合格。一次ABBAの全Save／公開workも完全一致した。しかし復元成立とretained rowsは0、実TopologyBuildRowsも5,978.44／5,868.92件/Tickで対照と同じだった。meanは18.505232→18.904512ms／17.814392→18.944558ms（+2.16%／+6.34%）、指定peak−3.11%／−2.18%。実仕事削減がなく全体平均が悪化したため見送り。

`topology_pruned.py`はv1の上へ適用する独立v2。接触の減少も差分更新するため、保存辺のA/B／membershipを先に検証し、body chainを一度ずつ走査してinactiveだけsplice、保存slot listをcompactする。endpoint／世代不整合はcold fallback。追加配列なし、O(Count+E)の管理費を含める。v1原本を置き換えない。

v2はfresh200とfocused29条件（復元11／cold6／失効3／overflow1）、既存Refined API／codec／自己再開を合格。各25Tickで6回復元し、TopologyBuildRowsは5,978.44→4,931.96／5,868.92→4,861.16件/Tick（17.50%／17.17%減）。保持1,046.48／1,007.76行、削除77.80／75.96行、chain visit2,046.88／1,969.52件/Tick。実仕事を減らせたが、一次mean31.060798→31.379784ms／27.158133→32.384348ms（+1.03%／+19.24%）、指定peak+26.09%／−38.88%で、通常時間の利益が揃わず見送り。

## 同dtでの局所追加solve

`recovery.py`はpost-impulse guardが最初に拒否した準備済みpairだけをwitnessとして消費する。Toss中のRefined私有候補のみ。現在のdt／gap／Direction／TargetRaw／Impulseを使い、既存UnsafeAtSpeedとhard支持solveを追加する。共有Bodyのincidentへcanonical順に伝播し、最大2pass、1回512 row-check、Step全体1024 row-check／2episodeまで。無変化や予算切れは元rollbackへ戻す。

速度が変わった場合はCoverage→Future閉包（既存上限8）→元の全pair／床／鍋guardを1回再検査し、通った場合だけ進む。同widthで再帰しない。既存速度追跡・body generation・gate状態を整合させる。新しい目標速度や摩擦係数、安全余裕の緩和は導入しない。

Refinedだけに2つの512word bitsetとBody bitsetを追加し、payloadは1,000粒で8,320bytes。`auditLoadRetry*`の私有counterを元のcompiled consumerがStep時計外で読み、episode／追加checks・solves／影響Body／graph管理／再検証／救済成功／予算切れを記録する。counter更新費は候補のStep時間へ含め、時計付きobserverの時間から速度改善を主張しない。

focusedは独立した粒2個の運動量と速度、未接続行不変、連鎖と2pass上限、予算途中枯渇、witnessなし、Compatible配列なし、実元入力の到達を検査する。late拒否は有効な元W12をLoad後、私有axisを不正化して最終RICE_AXIS_NORMを起こすfault injectionで、新経路のepisode到達後にも公開Save・work・timingsを保持することを確認する。通常APIで不正axisを受理できるという主張ではない。

fresh200／focused17条件／旧Refined API等と、測定の自己Replay／Loadは合格。一次mean24.526910→25.568030ms／19.554839→23.049777ms（+4.24%／+17.87%）、指定peak+14.21%／+22.84%。firstの25Tickでは9episode／2,498追加checks／499追加solves、救済2、予算拒否1。retry13→11／substeps40→38へ減った。secondは1episode／512checks／100solves／予算拒否1、救済0でretry7／substeps33は不変。

救済2件は相対23／24Tickで、指定ピーク0／9／12／13の救済は0。firstのSave差も23／24だけ、secondは全Saveが対照と一致する。重いTickの再試行を解消できず、追加処理を含む全Step時間が悪化したので見送り。単に上限を減らせば成功した2件も失い得る（成功例は251／194追加checks）。

## 別CPU診断と最終採否

recovery一次完了後・v2一次結果を見る前に、各案1回だけ既存CPU consumer＋実測数値DLLのABBAを追加すると契約を固定した。Thread CPUは別cohortで、上の一次wall標本へ混ぜない。warm CPUは未採取なので0を集計しない。

|案|Thread CPU mean first|second|指定peak CPU first／second|
|---|---:|---:|---:|
|topology v2|37.819184→28.838556ms（−23.75%）|31.260049→29.992705ms（−4.05%）|−27.37%／−26.60%|
|recovery|23.404235→22.733190ms（−2.87%）|23.527836→18.845467ms（−19.90%）|+15.19%／−26.85%|

CPU meanは両窓で改善したが一次wallでは両案とも逆の結果で、recoveryのCPU指定first peakも悪化した。実再利用と2trialの救済は成立したものの、今回のcohortでは全体／ピークの安定利益を確認できていない。CPU差や一次悪化の全量を特定の命令・管理費へ因果帰属せず、現行sourceを維持する。

一次24＋別CPU16＋Compatible4＝44report／2,200行／88gzip、50比較。全保存行の長さ・SHA／品質、記録比較の全bytesと宣言した公開work、反復の私有counterを確認。全report自己Replay25／Load13、fresh3×200Tick、測定GC0・cgroup throttle増分0。6Buildは警告0／error0、PhysicsのAOT解析は有効のまま。候補sourceと製品はmanifestで固定し、focusedも実測Physics／Coreへpinした。new profile／codecは公開せず、通常採用0。

## 再現

私有snapshot／製品は`/workspace/.cache/llmge-rice-retry50-20261015/`、原本はignored `artifacts/physics-rice-retry50-cloud-20261015/`。元Refined工程の正確なsource／製品／W12入力をmanifestで照合してbaseへcopyする。SDK／cache／DLL／rawはpushしない。別再現は新しいRICE_RETRY50_ROOT／RICE_RETRY50_RAWを使い、古い証拠を上書きしない。Build／engineは直列。

```bash
python3 prototypes/physics-rice-retry50/manage.py init base
python3 prototypes/physics-rice-retry50/manage.py prepare topology base topology
python3 prototypes/physics-rice-retry50/manage.py build topology runtime
python3 prototypes/physics-rice-retry50/run.py fresh topology
python3 prototypes/physics-rice-retry50/manage.py build topology focused
python3 prototypes/physics-rice-retry50/run.py focused topology
python3 prototypes/physics-rice-retry50/run.py measure topology base topology

python3 prototypes/physics-rice-retry50/manage.py prepare topology-pruned topology topology_pruned
python3 prototypes/physics-rice-retry50/manage.py build topology-pruned runtime
python3 prototypes/physics-rice-retry50/run.py fresh topology-pruned
python3 prototypes/physics-rice-retry50/manage.py build topology-pruned focused
python3 prototypes/physics-rice-retry50/run.py focused topology-pruned
python3 prototypes/physics-rice-retry50/run.py measure topology-pruned base topology

python3 prototypes/physics-rice-retry50/manage.py prepare recovery base recovery
python3 prototypes/physics-rice-retry50/manage.py build recovery runtime
python3 prototypes/physics-rice-retry50/run.py fresh recovery
python3 prototypes/physics-rice-retry50/manage.py build recovery focused
python3 prototypes/physics-rice-retry50/run.py focused recovery
python3 prototypes/physics-rice-retry50/run.py measure recovery base algorithm
python3 prototypes/physics-rice-retry50/run.py compatible recovery

python3 prototypes/physics-rice-retry50/manage.py cpu cpu-base
python3 prototypes/physics-rice-retry50/manage.py cpu cpu-topology-pruned
python3 prototypes/physics-rice-retry50/manage.py cpu cpu-recovery
python3 prototypes/physics-rice-retry50/run.py cpu topology-pruned base topology
python3 prototypes/physics-rice-retry50/run.py cpu recovery base algorithm
python3 prototypes/physics-rice-retry50/report.py
python3 prototypes/physics-rice-retry50/audit.py
```

`report.py`は全保存行のbytes長／SHAと品質を再確認し、通常時間・指定peak・warm・GC・割当・cgroup・仕事量・製品／source hashを集計する。full byte比較は各run後の`cross`と読取専用`audit.py`が行い、元Refined参照・同版反復・第1案の対照を照合する。私有counterも反復間で一致を要求する。[全復元patch](patches)と変換器を保存する。Linux managed CPU限定で、Windows可視／GPU／他ISA／長期安定性は未確認。

監査初稿はpin前の歴史的as-built hashをpin後の現製品pathへ照合して誤拒否した。初稿source／失敗記録をrawへ保持し、現在実行する製品manifestだけを照合するよう修正して同じ50比較と全manifest監査を再実施した。pin前hashは来歴として保存し、現directoryの内容と称しない。物理sourceや成功した測定原本は変更していない。
