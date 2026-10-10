# G5初回numeric検証の進捗

## 2026-10-07 Stepの割当削減と時間評価の保留

性能改善依頼で、接触生成の受理済みTopology再利用と、Sphere/Box固定法線証明の共通係数計算を採用した。接触生成はID/count/map一致を確認し、受理済みPlaneの再検査・World再構築を省く。BodyのCanonicalize→Validate、接触とmeshの全再生成、sort／拒否順は維持し、不一致は元constructorへ戻る。Worldの編集・Load・owned forkは検査済みの私有Topologyを構築し、既存map／Planeをin-place更新しない。

固定法線の旧射影は `P = Σr n[r](relative[r]D + S Σj C[j,r]v[j])`。共通 `B = Σr n[r]relative[r]D`、`A[j] = Σr n[r]C[j,r]` を一度だけ作り、各頂点を `P = B + S Σj A[j]v[j]` で生成する。全てexact BigIntegerなので全係数同値。degree-threeのlength4をtrimせず、頂点0〜7と各Bernstein検査・拒否を維持する。norm／error／budget・丸め・反復上限・CID・保存形式を変えない。

固定J18 seed1／D16 seed `0x2468ACE1` の256Tick、各warm128 public Stepで次の平均割当を観測した。D16のbeforeは最終候補の直前に既存製品を再実行した値。queue／getter／oracle／Save／raw IOはStep測定に含まない。

|Runtime・ケース|before bytes/Step|after bytes/Step|削減|
|---|---:|---:|---:|
|CoreCLR J18|5,796,170|5,408,850|6.68%|
|NativeAOT J18|5,901,235|5,489,075|6.98%|
|CoreCLR D16|59,100,502|57,261,111|3.11%|
|NativeAOT D16|60,434,045|58,492,278|3.21%|

最終候補4ケースは数値確認passed。各Runtime内のinitial／final／states／events／snapshotsの20全bytes比較、7,491,560bytesが一致。原本 [perf7/compare3.json](../artifacts/perf7/compare3.json)、SHA256 `96e30b34d36d181f8955c3bb8d9577898e6299c891ec96821d0b22578600e3dd`。今回のSourceは改行だけを既存ファイルへ合わせ、測定copyとの内容一致を確認した。

最初のJoint momentum cache／Bernstein scratch案は割当0.04〜0.16%減に留まり、時間改善なしで撤回した。続くCOM積再利用を上記factorへ置換。既存beforeを使い、3候補で8 Build・18短い実行、各256Tickに限定した。最後のD16だけ時間変動を確認するため両Runtimeの未変更製品を再実行した。全matrix／clean SDK clone／全環境監査／新PID再開の追加は行っていない。

未変更CoreCLR D16も平均57.038→963.746ms、NativeAOTは105.458→214.300msへ変動した。候補との時間差を速度改善率として採用せず、原因も特定していない。今回確認できた成果は割当削減と限定ケースの完全同値。64Hz性能予算は未受入で、数十MB/StepのD16割当・大きいStep尾部が残る。次の性能工程は残るCCD証明の再試行費用を絞ることと、時間差を評価できる条件での短い比較。以前の正式G5／clean受入・一般G5／全Alpha・他Targetの認証と区別する。

確認後は29file／227,671bytesの簡易結果・初期入力2・最終保存4だけをperf7に残した。Build／製品／Source copy・逐次raw／timing・専用cacheと候補copyは削除済み。[順次進捗](physics-next-progress.md)と `../../perf7-final-cleanup.json` に整理結果を記録する。過去の比較は生成時の記録であり、削除済みrawが現在残るとは扱わない。

## 2026-10-07 v19-v6の限定G5 numeric受入

Sphere/Boxの回転接触を追加の全区間norm下限証明で修復し、World／Proof CIDとFingerprintを改訂した最終Sourceで、新原本 `artifacts/g5-sb6-v1/report.json` がpassed（SHA256 `8ca2eb10a6b6cde6d0740e77469aa8187f4a48983c78a3b26e6bb478f2426b21`）。固定fixture／oracle／許容値／反復予算を維持し、3 producer各6,518検査、99 report／96新別PID128Tick、2,128全bytes比較／1,461,524,404bytesを確認した。133入力・27 private製品とsource／lock／製品／rawの終端変更は0。Windows x64の限定数値安定性・matrix決定性がpassedであり、性能予算・環境適格性・一般G5／全Physics Alpha・ARM64は認証しない。旧 `g5-f1`／`g5-stb-v1` のfailed履歴を上書きしない。

同SourceのD16 `d6`、Yaw `y6`、Joint `j6` も各1回passed。4親とclean Source保存点 `44cc63ef01fc605e76e73ffddcf2167817a3c8be` に基づくローカル `cr6` もpassed。12 fresh Build／18新別PID128Tick／74全bytes比較75,829,862bytesと終端不変確認が成功した（原本SHA256 `1bd48e184ec96af79d62cff0835e5e1fed2a98fcc1ace8975383a297b552fbd8`）。CIは使用せず、長時間G5 matrixの再実行でもない。詳細と残作業は[現在の工程](physics-next-progress.md)を参照。以下の修復中・未採用・failedは各時点の履歴である。

## 2026-10-06 新G5の失敗と短い対象診断

v19適用後の旧4回帰は各1回passed。新G5 `artifacts/g5-stb-v1` はD16 seed `0x2468ACE1` のTick249→250で例外を観測したため、CoreCLR producerの残りを停止した。元のCoreCLR終端reportは未生成で、正式producer／consumer受入は0。失敗prefixは保持し、後続NativeAOT／repeat／96再開は実行していない。数値安定性・matrix・性能・G5認証はfalseのまま。

既存CoreCLR製品による1条件250 Tickの診断 `artifacts/stb19-d16-f250-v1/run/report.json`（SHA256 `3ca35d0980dca47d9e4616b828ce6e24079791d699bcc826cea5fc1412e5ea97`、PID55064）が同じ失敗を再現した。診断は250 Tick予定／249 Tick完了でfailed。`SHAPE_SWEEP_INITIAL_ROTATION_PROXIMITY`、pair1/2、normal速度raw=-1、depth raw=2852の回転接触が対象。失敗前後のauthority／pendingを全bytes保持するが、この保持を正常進行の成功とは扱わない。

修正候補は私有Sourceの1file差替だけで確認し、CoreCLRの同条件250／4,096 Tick、NativeAOTの250 Tickがpassed。250 Tickのcanonical 5file／1,667,625bytesは両Runtimeで一致した。候補は全区間のより強いnorm下限を証明できた場合だけ丸め誤差包絡を精密化し、固定許容値と元の運動を維持する。actual runtime Sourceへの反映・本実装のContract／Fingerprint更新・正式G5受入はまだ行っていない。

次は当該境界の原因と最小修正を確認する。まず対象lane／seedの短い検証を用い、固定fixture／oracle／許容値は緩めない。通過済みの全matrixや候補監査を確認目的だけで重ねない。以下の候補・受入・「次」は各時点の履歴である。

## 2026-10-06 v19適用、正式確認待ち

長時間接触の修復を[明示opt-inのv19](../spec/physics-stabilization-v19.md)として配置した。私有候補のCoreCLR／NativeAOT各4,165検査、跨Runtimeの4別PID再開各145検査、CoreCLR D16 seed1の4,096 Tickがpassed。新しいCID／Fingerprint／保存形式を使い、旧設定は維持する。旧4回帰と新G5の最終Source実行は未完了で、数値受入・G5認証・性能認証へ継承しない。

微小摩擦では提案のclippingに既存cone64 shellを用いる。受理時の法線・cone・Rest・Body／Joint・実Impulse work検査は維持し、厳密なCoulomb摩擦や最大散逸の保証とは扱わない。固定入力・oracle・予算と初回failed原本は保持する。

2026-10-06、最終SourceのJoint `jfin-v1`／D16 `dfin-v1`／Yaw `yfin-v1`／公開Physics `pfin-v1` を新規に通過した後、固定正式matrix `artifacts/g5-f1` はCoreCLR主producer1／consumer0でfailed。長時間fixtureで実欠陥を検出し、工程7は修復中。正式G5の数値／matrix／性能／環境／G5 flagはfalseを保持する。[最終4回帰の原本](physics-joint-controller-progress.md)と下記の短いA/Bを区別する。

正式matrixの固定範囲は4 lane×4 seed、CoreCLR・NativeAOT・Core repeatの3 producer、CoreCLR主producer48 checkpoint×両Runtime＝96新別PID128Tick consumer。g5-f1ではCoreCLR主producerの失敗で停止し、残る2 mainと全consumerは未実行。受入手順ではNativeAOT／repeatのcheckpoint・expected／local rawをCoreCLRと全bytes比較する予定だが、それらを実別PID再開の親とは呼ばない。レビュー済みProbe6 source＋metadata2の固定8入力、独立oracle、solver／time／allocation／search予算は変更していない。数値受入、実測budget、環境適格性は別fieldで、全Physics Alpha／full G5 certificateは未認証。

## 初回配置時の手順（履歴）

2026-10-06、順次工程7。[初回契約](../spec/physics-g5-numeric-v1.md)のレビュー済みProbe6 source・固定metadata・正式helper／smokeを実checkoutへ全bytes一致で配置した。工程6と同最終SourceのD16／旧public回帰の全受入後に開始する。

まずCoreCLRの4 lane×4 seed×32 Tickを新PIDで診断する。この短い実行はCompile／public API／独立oracle／raw indexの到達確認で、checkpoint再開・長期・性能・G5の合格にはしない。成功後、固定3producer＋96consumer matrixを新しいoutputで直列実行する。

scope manifest／ledgerは契約の固定SHAを維持。正式helper移設時SHA75f5ec41d2b8af92053442e704364beb17917799d67c3342eccd0ab3d9cbbf8d、smoke SHA36fdd0fc7447d83404043756504177b35555a457d19f2b475732393609ccae72。以下のproduction候補に伴うexecution CIDの更新は、固定Probe／oracle／入力ledgerの変更とは分ける。

## 短い診断と修復中の候補

`artifacts/g5-s1` と内訳診断を追加した `g5-s2` は、各16新PID／32Tick診断のR・D16・Y17計12ケースがpassed、J18全4seedがfailed。最後の成功Tick21から次のStepで、Joint-connected Sphereの床補正が累積position path上限S/4096を超えた。s2の失敗候補はprior180,339＋COM translation1,113,977＋rotation1,029,781＝2,324,097raw、上限1,048,576raw。Sphereのrotation課金だけを除いてもCOMだけで超える。

候補v4はJoint18＋JointありのCOM中心単体Sphereの回転幾何移動を0とし、direct Joint endpointのdynamic単体Sphereとexact UnitY Planeだけposition activationを1024rawへ強化した。16反復、COM累積path、Joint anchor／velocity／角速度、全経路CCDの予算は維持する。`artifacts/g5-s3` は同じR・D16・Y17計12ケースがpassed、J18全4seedは最後の成功Tick18から次のStepで法線残差によりfailed。例はpair2/300、target0、positive normal406,229,378raw、actual11,440,156raw、許容65,536raw。法線solve後の摩擦をJointだけへ投影すると、摩擦が法線速度を再変更する連成が原因として確認された。

各失敗runのsource／共有lock／私有製品／raw変更0と、拒否Stepの完全owner・nested authority保持を確認した。原本prefixを保持し、部分成功を正式matrixへ足していない。当時は法線・Jointの反力を含む摩擦候補を修復・独立レビューし、以下のv5受入へ進めた。工程6のv3受入は履歴として保持し、変更後candidateの受入とは分ける。固定3producer＋96consumer、長期安定性、性能、G5認証は未実行。

v5候補は独立レビュー後、`artifacts/g5-s4/report.json`（SHA256 `6dee81b7dd9747f1d66f58ef013a9a78c92e5d3d664c8006e8cbb08351e72764`）の16新CoreCLR PID×32Tick／helper876検査を通過。source／共有lock／私有製品／raw変更0。同じ私有製品・固定source/lock ledgerを用いるOUTER延長helperから、J18全4seed各256Tickを`artifacts/g5-e2/report.json`（SHA256 `55e74209bf4f595d5b7185d8fae5837407a5dd2604983b5d68412524d7f32d27`）で通過した。延長はRuntime／repeat matrix・checkpoint・性能／G5認証flagを全falseに維持する。初回`g5-e1`はextensionがmachine既定.NET8 apphostを選んだ起動失敗で、solverへ到達していない。project指定.tools/dotnetから同じProbe DLLを実行する修正を延長helperへ行い、fresh e2で全seedを再実行した。

v5の正式Joint numeric／Session matrixは `artifacts/jnt-v2/report.json` でpassed（[工程6の原本](physics-joint-controller-progress.md)）。固定G5 fixtureとoracleの変更はない。延長のwarm Tick129〜256×4新CoreCLR PID、512 public Stepの診断は平均27.656ms／p99 35.317ms／最大45.046ms、平均22,383,502.8bytes／最大24,812,800bytes。全512 Stepが15.625ms／最大128KiB予算を超え、性能予算passedとは扱わない。Step内Gen2は各0、warm区間全体は各1で、後者はProbe処理を含む。Save／Loadによる私有候補生成を減らす2 source候補を、完全raw同値・両Runtimeとrepeat・同じ512 warm sampleのA/Bで比較する。短い診断から長期性能や環境適格性を認証しない。

元の12scenario／4時間producer／200GiB案は[別spec](../spec/physics-g5-bounded-proposal.md)として保存し、今回4lane／7,200秒producer／20GiBを元案全体の実行として集計しない。数値安定性／決定性とpublic Step性能／環境適格性を別に報告し、一般energy・kernel・Session・ARM64・全G5認証の不足を保持する。

## 私有forkのA/Bと処理別診断

`jof-v1` の短い同値診断はCoreCLR・NativeAOT・Core repeat各4 seed×256 Tickを通過した。warm Tick129〜256の512 sampleについて、最初のCore群の平均18.256ms／平均14,559,733.6bytes、repeat群は平均18.313ms、Native群は平均36.157ms／平均15,019,590.9bytes。歴史的before Coreの平均27.656ms／22,383,502.8bytesに対する限定改善を観測したが、Native beforeは未測定。時間・allocation予算の超過、Gen2、環境適格性の不足を維持する。正式G5・性能認証ではない。

続く `artifacts/jpp-v3/report.json`（SHA256 `ee28ad3db28834a791ca700dbe37c817327c66e2a7f7962de0d45666f71b5541`）は、私有Source copyだけへ56条件付きhookを加えたCore計測OFF／ONの8新PID、各4 seed×256 Tickを通過した。helper8,969＋child48検査、60全bytes比較26,583,609bytes、source／lock／私有製品／parent／overlay／私有copy／rawの変更0。固定Probe6 source・oracle・metadata・予算は不変。計測hookを外した8ファイルの元bytes回復、source＋lock一意集合115入力→8差替＋3追加118 copyの閉包も確認した。

ONのwarm512 sampleは隣接区間を一つのactive phaseへ割り当てるexclusive計数で、親子spanを加算しない。接触生成は平均3.938ms／5,060,408bytes／379呼出、うち位置補正originは324呼出。NormalMetricは平均1.999ms／1,511,040bytesで、費用の大半はCCD側。AcceptedSnapshotは平均1.830ms／1,514,072bytes。このfixtureのwarmでは摩擦alpha候補試行0であり、alpha binary searchを主因とはしない。ONにhook費用を含み、OFF平均18.048msとON平均18.701msを正式性能比較へ使わない。Nativeの処理別内訳も未測定。

初回 `jpp-v1` はOrderedDictionaryをproperty名でsortしたcopyの欠落でRestoreに失敗。修正後 `jpp-v2` は全Projectのcopyに成功したが、SDK lockの追加1件を除くsource-only件数とunion copyを比較しBuild前に停止した。両失敗原本を保持し、計数をsource＋lockの一意集合へ直し、固定source collector SHAから期待値を導出する修正を独立レビュー後、fresh v3で全実行した。実Sourceへのhook追加は行っていない。

次はJoint18＋Joint有＋Sleep activityの位置補正前だけ、同じcontacts／island graphを共有する候補を検証する。Joint補正・pose drift以後のcontacts再生成は保持する。必要なら凍結poseのdirected normal metricをlazyに再利用する。長期3 producer＋96 consumerの正式matrixと性能予算は未受入。

## 同じ補正前姿勢での接触・Island共有

`artifacts/jps-v1/report.json`（SHA256 `1a60ebdb9dea993f5068cbb33be21a0f0b0b8b3422748b055d9babb9c0e4b863`）は、Joint18＋Joint有＋Sleep activityの位置補正前だけ同一contacts／island graphを共有した2 source変更の限定同値検査。CoreCLR／NativeAOT／Core repeat計12新PID×4 seed×256 Tick、helper13,611検査、100全bytes比較44,306,015bytes、source／lock／製品／親／候補／検証入力／rawの変更0がpassed。Joint補正やpose drift後の再生成を維持し、旧profileはopt-inしない。

warm512 sampleの平均割当量はCore初回14,559,733.6→12,748,693.6bytes、repeat14,559,685.6→12,748,789.6bytes、Native15,019,590.9→13,091,910.9bytes。平均時間はCore初回18.256→18.129ms、repeat18.313→16.230ms、Native36.157→32.734ms。Core初回p99は21.702→31.649ms、Nativeも43.319→50.589msで、一様なtail改善・性能予算達成とはしない。環境適格性・性能／G5認証falseを保持する。正式Joint／旧profileの最終Source回帰と長期G5は次工程。次は単一CCD TOIの12 velocity pass内で、姿勢・Projection・ordered contactsに依存するdirected NormalMetricを再利用する候補を検証する。
NormalMetric候補の先行Core単独検証は私有115 baseline入力＋候補2差替＋Focused3追加のcopyだけをCompileした `artifacts/nmf-v1/r/report.json`（SHA256 `ba509df48e4890e64c7f5cb61b9c7cf41f338b5711292d3ccc4bd1e2be09768c`）。387 named check／13 case／5 exact拒否・失敗0でpassed、12passの全Body／JointState／normal一致、key失効／alias隔離／例外非保存／n0・n33を確認した。既存output再呼出はexit1で原本shape／SHA変更0。actual source＋lock117一意入力のhashは前後不変。これはearly semantic smokeであり、本番helperの新しいfocused実行・両Runtime／repeat A/Bや正式回帰を代替しない。Root smoke初回は候補ledgerの`.files`を誤って`.inputs`で読んだpreflight拒否で、output作成・source copy・Buildに到達していない。schema指定を直し同不存在prefixで初めて実行した。
本番 `jnm-v1` は実Sourceへの適用前、Focused契約bindingでfailed。新Core childの387項目はpassed／exit0だったが、helperがJoint Controller単独のExecutionContractIdをG5全Profileの複合IDと同一視していた。さらに、成功検証前の未pin空集合を正常生成されたFocus製品／rawと比較し、変更診断を重ねた。actual copy=false／copiedPaths0、実source／lock／候補とFocus専用overlay／製品は変更0。失敗原本を保持し、Source由来の専用CIDを別に拘束し、生成途中と検証済み固定入力を区別するhelper修正後、fresh出力で全再実行する。候補2Source、Focusedコード、固定G5 fixture／oracle／予算／CIDを変更していない。

## 同一CCD TOI内NormalMetric再利用のA/B完了

`artifacts/jnm-v2/report.json`（SHA256 `dda3af704ddc40c77ff998142393c0df1779b6dcc71f6189577fff63907d6107`）はpassed／stage final-guards。Sourceへの2変更・追加0の前に、新しい私有CoreCLR Focusedを実行し387 named check／13 case／5 exact拒否を通過、別PIDの既存output再呼出exit1／全原本変更0を確認した。その後CoreCLR／NativeAOT／Core repeat各4 seed×256Tickの12新PID、helper14,113検査、100全bytes比較44,306,015bytesを通過した。7 A/B終端guardと3 Focus専用overlay／製品／raw guardの変更0。初回jnm-v1の契約bindingと未pin集合の変更分類の失敗原本は保持し、変更後v2へ部分成功を継承していない。

同一CCD TOIの12 pass内に限定し、pose・Projection・ordered contactsのkeyが一致するdirected NormalMetricをlazy再利用する。変更後の公開Save／Load、normal／Joint全応答、拒否・所有隔離を検査した。CID／codec／固定Probe6 source／8入力ledger／fixture／oracle／予算は不変。

beforeは受入jps-v1、afterはjnm-v2の各Runtime群。公開Stepのwarm Tick129〜256×4seed＝各群512 sampleを、getter／Save／oracle／IOを除く同じ入口区間で集計した。

|群|平均ms before→after|p99 ms before→after|最大ms before→after|平均allocation bytes before→after|
|---|---:|---:|---:|---:|
|CoreCLR初回|18.129→15.076|31.649→20.066|40.007→29.903|12,748,693.6→11,381,205.6|
|NativeAOT|32.734→28.345|50.589→34.017|87.137→44.372|13,091,910.9→11,715,846.9|
|CoreCLR repeat|16.230→15.045|21.403→19.278|25.248→37.450|12,748,789.6→11,381,461.6|

CoreCLR repeatの最大時間は悪化した。Core平均が15.625ms未満でもp99／最大・allocation予算は未達で、安定64Hz・一様なtail改善・性能認証とは扱わない。全群の平均allocationは固定65,536bytes／最大131,072bytesの予算を大きく超える。performanceEnvironmentQualified／numericPerformancePassed／performanceCertified／G5 flagはこの短いA/Bでfalseを維持する。alpha searchの一般到達や長期品質もこの比較から認証しない。

この後、コメント／改行／v18仕様／再現toolingを確定したSourceで4正式回帰がpassedしたが、g5-f1は下記の失敗で終了した。再現helper・workflow・specは配置済み・未実行。修復後の成功G5原本とclean Source commitを取得してから、D16／Yaw／Joint／成功G5の4親manifestによるWindows再現へ進む。


## 固定正式G5の初回失敗と修復候補

`artifacts/g5-f1/report.json`（SHA256 `f76a9b4bd663257c74a8cf0600c0a8049854866482a6c7fcf74defdcb6ce707f`）はstatus failed／stage three-serial-main-producers。CoreCLR child `CoreCLR/report.json`（SHA256 `b6fc2a08ffba6d3caef2d2c107c9e323163cdbaeb8c890347c0d5ba74174827c`）、PID55844がexit1。検査5,430行と12failureを保存し、3producerのうち主producer1のみを実行した。NativeAOT／repeatのmain・96別PIDconsumer・跨Runtime全bytes比較は未実行（helper比較0）。両Runtimeの私有Build成功だけを数値受入と呼ばない。

|失敗lane|4seedの実結果|未達／拒否|
|---|---|---|
|R|各8192Tickまで進んだ|実contact warm／quiet／sleepの複合条件。quiet Box sleep0、contact warm0|
|D16|各238Tick成功後、239番目の公開Stepが開始Tick238で拒否|`MESH_CCD_FULL_NORMAL_RESIDUAL`、Sphere1／Box2、feature144115188075855873|
|J18|各4096Tickまで進んだ|実初回contact／warm／quiet／sleep／triggerの複合条件。quiet Box sleep0、contact warm0|

D16のfailed-before／after envelopeとauthority、partial-finalは全bytes一致し、拒否時の権威状態を保持した。これは数値進行の成功ではない。Sphere／Box接触とBox床面の複数法線において、独立basisから省略した床cornerの不等式がnormal解後に違反し、摩擦後にも法線残差が残ることを私有診断で観測した。通常の旧suite通過だけではこの長時間経路を覆っていなかった。

source116／共有lock7の実行前後変更0を確認した。aggregateのproductChanges／rawChangesはnull、environmentClosureはnullで、最後のimmutable raw pin／製品guard／環境closureが完了したとは記載しない。CPU／process metadata照会不能などの環境理由は別fieldに保持し、数値の12failureと混ぜない。scopedNumericStabilityPassed／matrixDeterminismPassed／numericBudgetPassed／performanceEnvironmentQualified／numericPerformancePassed／g5Certificateは全てfalse。failed原本を再現helperの成功親に採用しない。

固定Probe6 source＋metadata2の8入力ledger、fixture／独立oracle／閾値／solver反復／search予算を変更せず、Rootの私有source copyだけで候補を調査している。actual Sourceにはまだ採用していない。

|私有v2 CoreCLR seed1診断|PID／Tick／検査／失敗|観測|
|---|---|---|
|`g5-cand-v2/r-Rfull` — report SHA256 `2b2cb3bd9af4437d92295c9f8f42efdae6f03d7a5b623c22253d9f0d2bc465c6`|34652／8192／543／0|contact warm15、quiet Box sleep8177|
|`g5-cand-v2/r-Jfull` — report SHA256 `0e48999bc9954b4c0d31242c30cbc997b6bbfff8b201cdfd4ed71673dfe41a97`|46952／4096／276／0|contact warm15、quiet Box sleep4081、anchor最大3raw|

上記は同じ固定Probeを用いた1seed・CoreCLRの私有診断だけで、旧CID／codecの正式互換、全4seed／NativeAOT／repeat／別PID再開、G5・性能・全Alphaを認証しない。v2のD16は同じ239番目のStepで `SHAPE_SWEEP_INITIAL_ROTATION_PROXIMITY` に拒否された。次の私有v3は[Sphere／Box全区間支持平面の数学候補](../../g5-sphere-box-band-draft/README.md)を追加してその拒否を通過したが、同Stepの後続Box／Plane CCDで省略床cornerのnormal residual −15,282,072rawを検出しfailed（`g5-cand-v3/r-D239/report.json`、SHA256 `e27c300e4dc4c50610e936a1acaa1e15118442ca16a0647bdfaaeb5ea359534b`）。私有候補の追加修復は継続中で、正式成功・新policy／v19の受入を先取りしない。旧D16の全rawと拒否契約を維持する境界、明示opt-in／保存識別、全法線・摩擦cone・全経路証明を確定して再受入する必要がある。

工程8のWindows clean再現helper／workflow／specは配置済み・未実行。clean Source commit、成功した正式G5を含む4親manifest、実clean run／hosted CI／ARM64／他Targetは未完了。修復前のfailed親や私有1seed診断から再現合格を作らない。
