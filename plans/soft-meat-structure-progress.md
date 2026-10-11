# 肉Sampleの処理構造候補と負荷を分離した再測定

2026-10-11、`codex/venison-butchery`。処理構造の二候補を実装し、品質検証を完了した。基準は `fc030521ffc5ba1953fbee28b3820972a9858b29` の受理済みv7。ユーザーから他の開発が継続中との回答があり、**最終の速度比較と採否は、他開発終了後まで待機する。** 通常Sourceはv7へbyte復元し、候補を独立patchと実buildで保存した。安定60FPSの終了条件は未達のまま。

[候補と個別patch](../prototypes/soft-meat-structure-candidates/README.md)／[前工程の実装と測定原本](soft-meat-deadline-progress.md)／[再利用の契約](../spec/soft-meat-deadline-v1.md)／[Jobs契約](../spec/soft-meat-jobs-v1.md)。係数4500／1200、体積係数、120Hz・6反復・4barrier、有限切断とguard、主肉AABB proxy、30frameの静止確認、材質と解像度を維持する。

## 独立した二つの候補

両patchは基準 `SoftMeatJobs.cs` のSHA256 `a5bb8f5cbefe7b2ee4a156a9f97022b1c516b2c70d83d05c13838286464ee921` へ個別に適用する。順番に重ねた製品を今回の比較対象としない。

- **one-way**：分離したSliceに限り、主肉が6strain＋4barrier各passのdouble AABBを10個の不変slotへ保存して公開する。薄片は対応するpassのboundsを読んで旧一方向接触を行う。主肉は薄片を待たず、両callbackをdrainして10／10完走を確認してから状態を公開する。所有検査、grabの同group確認とfallbackを保持する。Source SHA256は `e3259c61137812483e79d69df10ea12e58685edea9d15d121f85f628f0ca612b`。
- **bundle-only**：各tetの4頂点IDと4double質量を48byteの不変値として一度読み、7制約へ渡す。各制約の現在位置とLambdaの再読取り、除算、加算の括りと順序を維持する。one-wayと逆質量乗算は含まない。Source SHA256は `c408ccdaa4a9b85d87102245c2061a09ed2b9d615cddc4ac3dbdd84e6d45b756`。

候補は `prototypes/soft-meat-structure-candidates` に保存し、実buildと凍結入力は `artifacts/soft-meat-deadlines` に保持する。one-wayを先に検証し、次にbundle-onlyを独立実装した。初期の4runは比較条件の切り分けが弱く、これだけで一般的な性能差を確定しない。併用版は保存Sourceのみで、build／品質／速度の認証対象ではない。

JobTimingは主測定でOFF。one-wayの診断ONは10pass、旧経路は6passのsnapshotを返す。one-wayの `LeaderContactWallMs` は主肉側grab／floor／AABB生成、barrier時間も主肉側4passで、薄片側接触まで含む旧値と同じ計時範囲ではない。これらの値を旧版との速度比較へ使わない。

## 品質の確認

両候補のGolden replayは、10／15／20mmと自由切断2モードの各600frameを受理済みv7の記録へ厳密照合した。**10,314行＝6,809状態checkpoint＋500cut結果＋3,000surface／Forward入力＋5reset行** が一致した。数値の許容差を設けていない。

Goldenはcurrent modelだけを実行する。旧Sceneを描画oracleとしてcurrent modelへ接続し、Frame、ray／planeと同じSceneでのresetを別途比較する。公開surfaceの次frame保持も確認する。Goldenに個別保存されていないInspect／Topology値、grabの戻り値／hit、resetの旧Forward hashを直接照合したとは主張しない。

両候補の既存39機能確認はpassed。bundle-onlyは旧JobSafety **290項目／9case**、one-wayは追加 **432項目／10case** と旧fallback **290項目／9case** を通過した。これらは別の検証範囲であり、件数を単一の成功数へ合算しない。参加者未入場、内部例外、正常早期return、中断、drain後の再利用、pool／dt／topology変更とtiming snapshotの隔離を確認した。one-wayの5秒はsnapshot待機の故障検出用で、frame予算や任意の停止callbackの強制終了ではない。

旧v7の実PNG300枚の一致と描画側68確認は前工程の証拠として保持する。今回の構造候補のsurface／Forward入力一致と、新候補を実GPUで撮影した画素比較を区別する。新候補のPNG一致はこの時点の認証に含めない。

## 比較製品と測定条件

one-wayの新buildではEngine3DLL／PDBも変わったが、保存したEngine入力353fileはv7と一致した。生成AssemblyInfoとSourceLinkのcommitは `c758ed7` から `fc03052` へ変わり、3DLLのmethod定義とIL読取比較に差はなかった。GPU比較用の隔離製品は受理済みv7のEngine3DLL／PDBを再利用し、新build原本と区別して凍結する。

測定直前・直後のprocess一覧と200ms間隔のobserverで、対象外のdotnet／csc／slangcを記録した。自分の子process treeを除外し、比較する各runに同じobserverを用いる。短命processやOS／browser全体の負荷、scanoutは認証しない。他セッションの開発自体の終了と、観測窓で対象processを検出しなかったことを区別する。通常のGC、CPU配置、優先度を維持し、NoGCやaffinity／QoS変更を加えない。

CPU主比較は同じassembly内の凍結v7とcurrent、1worker相当のnull scheduler、JobTiming OFF、`TieredCompilation=false`。各armを600frameずつwarmup後、fresh modelで600frameのABBAを3block実施する。計時は2回の120Hz Step呼出しだけを囲み、切断、診断、hash照合と結果I/Oは範囲外。owner thread cyclesは観測呼出しの費用も含むraw値で、経過時間へ換算しない。

15mmの実トラッカーで切断開始60、分離106、30frame静止確認178を照合し、終点を含む119frameを集計する。実Sweepは61〜120の60回、受理12回で、受理時に刃の押しを適用する。StepPairのCPU時間をHostのPhysics全範囲やFPSと同一視しない。

## CPU ABBA4の参考結果

`cpu-bundle-v1-abba4`は **PASS、3block／14cycle、27,230 checkpoint記録**。観測範囲で外部開発processは検出しなかった。初回warmup Aを基準として保存し、後続runの全command、StepPair後の状態、Inspect／Sliceを厳密照合した。個々Stepとsurface／Forwardは別のGolden検証へ接続する。測定対象は各armで6cycle、active **714frame／arm**。

| Arm | active | StepPair中央値ms | p95ms | 平均ms | owner cycles中央値 |
|---|---:|---:|---:|---:|---:|
| A：v7 | 714 | 2.7427 | 4.2778 | 2.900311 | 7,913,908 |
| B：bundle-only | 714 | 2.7420 | 4.2823 | 2.858978 | 7,917,700 |

中央値は上側order statistic、p95はnearest-rank。中央値はほぼ同じで、p95とowner cycles中央値に利益を確認できず、blockごとのwall平均も反転する。**CPU改善は未確定。**

| Block | A wall平均ms | B wall平均ms |
|---|---:|---:|
| 0 | 3.157986 | 2.988618 |
| 1 | 2.763515 | 2.834974 |
| 2 | 2.779433 | 2.753343 |

## GPUの同条件比較

同PCの通常条件、15mm、1920×1080 producer／1440×810 consumer、60Hz pacing、2×120Hz物理、600frame warmup＋1800frameを比較する。切断から静止確認まで3周期の357frameについてWork、各stage、期限超過と回収を保存する。PNG、latency、allocation、JobTimingは主測定で停止する。

次は全て357frameのWork。観測PASSも他開発終了後の最終比較へ格上げせず、参考原本として残す。FAILは測定途中または終了時に外部dotnet／cscを検出し、比較から除外する。全runで最終状態は `f1b23d81…1767a33`、714step適用／拒否0、通常画像readback0、producer／consumer回収成功。

| Run | 観測 | 中央値ms | p95ms | 最大ms | 16.67ms超過 |
|---|---|---:|---:|---:|---:|
| `isolated-baseline-v7-1` | PASS・参考 | 8.0196 | 12.3930 | 18.9734 | 6 |
| `isolated-bundle-v1-1` | FAIL・除外 | 8.6540 | 13.5579 | 25.0019 | 7 |
| `isolated-bundle-v1-2` | FAIL・除外 | 7.9273 | 12.9926 | 20.0455 | 8 |
| `isolated-baseline-v7-2` | FAIL・除外 | 9.4648 | 16.1107 | 42.3508 | 15 |
| `isolated-oneway-v1-1` | FAIL・除外 | 8.6536 | 16.4001 | 29.8874 | 16 |
| `isolated-oneway-v1-2` | PASS・参考 | 8.4376 | 12.7319 | 19.2335 | 1 |
| `isolated-bundle-v1-3` | PASS・参考 | 8.1203 | 15.4692 | 27.8149 | 15 |
| `isolated-baseline-v7-3` | PASS・参考 | 9.6889 | 16.8981 | 30.8194 | 19 |
| `isolated-oneway-v1-3` | FAIL・除外 | 7.8505 | 15.2667 | 30.9180 | 14 |

one-wayの1超過という参考結果は再現性ある改善の認証ではない。bundleのCPU中央値はほぼ同じで、GPU参考値も一貫した利益を示していない。各 `*-isolation.json` に時刻と外部processの観測を保存した。実行途中のprocess検出から、個々の遅いframeの原因を断定しない。

## 失敗原本と除外

- one-way初期4runは弱い参考証拠として保持する。うち1runのpostflightでは外部buildを検出した。終了時の検出だけから実行中の影響時刻や原因を断定しない。
- CPU ABBA3は途中の外部処理を検出し、性能比較から除外した。rawと除外理由を保持し、観測PASSのABBA4と混ぜない。
- 上表の観測FAILは原本を保存し、採否比較に使わない。ユーザーの「まだ開発が続いています」という回答後、新しいFPS測定を開始していない。既に実行中だったone-wayの最終回も参考原本へ残した。
- CPU最初の試行は事前の外部player検出で未起動。次の試行はWindowsの起動イベント監視が権限不足で使用できず、測定前に失敗した。自動承認レビューの拒否ではない。管理者権限を必要としないnative snapshot observerへ切り替えた。
- OneWaySafety v1はprobeが内部D配列をJSON化してNormalizedの再帰cycleで失敗した。旧290確認はpassedで、候補本体の変更による品質失敗とは区別する。v2はXYZのdoubleビットを24byte／slotで比較し、結果JSONはXYZだけのrecordへ修正した。v1のreportとSourceも保持する。

## 通常Sourceの保存と再開

通常の `SoftMeatJobs.cs` は基準SHA256 `a5bb8f5c…ee921` へ復元した。focused CoreCLR buildは5.11秒・警告0／error0、凍結した `final-retained-v8` の既存機能39確認もpassed。Sourceの復元と新buildは区別し、新Sample DLL SHA256は `6332e4e06a254b8300f7b85dff90a434ea61646b50784857a9101767f04b618d`。新buildをv7の旧DLLと同一とは主張しない。今回の通常Sourceに候補の未確定な速度変更は採用していない。

他開発終了後、保存済みの `optimized-v7` と各 `*-engine-v7` を通常2workerで交互に再測定する。最終採否を決め、採用する場合はその版の実GPU PNG300枚を旧柔らかい版へ画素照合し、通常buildも同じSourceへ接続する。CPU中央値だけの微差や単一runを再現性ある改善とせず、初回操作／cold first-cut、長期安定60FPSの新規合格も主張しない。

集約は `artifacts/soft-meat-deadlines/structure-completion.json`。観測合格と最終採否に使える測定を分離し、後者はpending。前工程のcompletionと全raw原本を上書きしない。

SDK／NativeAOT／他Target、全root build、一般self/contact、皮・骨・調理の完成は今回の範囲外。矩形試作と主肉AABB proxyの限定仕様を維持する。
