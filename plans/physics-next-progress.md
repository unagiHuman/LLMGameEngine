# 物理側の順次作業 2026-10-07

最新の制作保存は[Controller直近履歴v21](physics-controller-history-progress.md)へ進んだ。既定1秒以上のcheckpoint＋lossless入力保持で旧4096Tick上限を外し、Game／Lab／SDKの対象CPU確認とNativeAOT短い再開を終えた。下記のv20以前の全履歴・時間上限は各時点の履歴として読む。

## 2026-10-07 新Controller・安定化の制作接続

[制作接続進捗](physics-controller-production-progress.md)と[公開v20契約](../spec/physics-controller-production-v20.md)を追加。Game／Lab／SDK9・ConsoleへDynamic16／Joint18／Yaw17を接続し、Dynamic／Jointの明示Stabilization19、作者Scene・pending・完全保存／再生・Reloadを維持する。旧v15／SDK8／Session codec・物理数学は不変。

短い5profile Game188確認、Native別PID8Tick、SDK9、Lab2形態・別PID16Tickと実GPU、Console3経路・公開CLIを確認した。12成功receipt、完全bytes比較3件／7,942bytes、正常GPU11 ownerで1,143／1,143・live0／allocation0。[原本](../artifacts/cp20-summary/acceptance.json)。準備失敗と重複確認は成功数へ含めず、全旧G5やclean cloneを反復しない。生成物5,236file／1,163,556,565bytesを整理し、必須記録45file／273,796bytesと小さい集約receiptだけを保持した。

今回の制作接続は完了。live可変ECSのv19 Session／CRUD、Yawと歩行の合成、64Hz性能・一般品質、他Target、SDK9 Native独立受入・全Alphaは別。以下は各保存点の履歴として読む。

## 2026-10-07 Stepの重複準備・CCD係数計算の削減

受理済みWorldのID順・index map・Planeを接触生成へ直接渡し、接触を再生成するたびのWorld構築・sort・配列コピーを減らした。BodyのCanonicalize→Validateと、現在poseからの全contacts生成・順序・count拒否は維持する。Topology不一致は元constructorへ戻り、Body／Plane／Mesh編集・Loadは従来の新World検査を通る。新しい永続cacheは作らない。

Sphere/Boxの固定法線証明では、8頂点に共通するCOMと回転列の法線射影を一度だけ計算する。exact BigIntegerの分配法則による全係数同値で、degree-three配列長・頂点順・全区間証明・誤差包絡・拒否・反復予算・CID・保存形式は維持した。

既存G5 Probeと固定manifest／oracleを変更せず、J18 seed1とD16 seed `0x2468ACE1` を各256Tickだけ比較した。最終候補はCoreCLR／NativeAOT各2ケースを通過し、initial／final／state／event／snapshotの20全bytes比較、7,491,560bytesが一致。warm Tick129〜256のpublic Step平均割当はJointで6.68%／6.98%、D16で3.11%／3.21%減った。原本は [perf7/compare3.json](../artifacts/perf7/compare3.json)、詳細と残務は [G5進捗](physics-g5-numeric-progress.md)。既存正式G5・clean再現は以前の保存点の受入で、今回の限定比較へ検査数を加算しない。

未変更CoreCLR D16の再実行も平均57.038→963.746msへ大きく変動したため、速度改善率を採用しない。64Hz性能予算・一般G5／全Alpha・他Targetは引き続き未受入。小さい係数配列再利用の最初の案は効果が弱く撤回し、測定で割当が減った上記3ファイルだけを採用した。全matrix・clean SDK複製・全環境監査は追加していない。

比較後、再生成可能なSource copy／Build／製品／逐次raw・ログ／専用cacheと候補copyを計1,871file／719,364,403bytes削除した。perf7は初期入力2・最終保存4と簡易原本を含む29file／227,671bytesだけ保持。共有SDK／NuGetと正式受入の親は保持する。削除したstate／event／snapshotの逐次rawを現在再照合できるとは扱わず、比較原本に結果を残す。簡易記録は `../../cleanup-summary-20261007.md` と `../../perf7-final-cleanup.json`。

## 2026-10-07 v6限定G5受入とローカルclean再現完了

工程7の新G5 `g5-sb6-v1` はpassed。CoreCLR／NativeAOT／repeat各6,518検査、99 report／96新別PID128Tick、2,128全bytes比較／1,461,524,404bytesを確認した。同じ最終Sourceの工程8用親はD16 `d6`（12 report／6再開／715比較）、Yaw `y6`（7／4／444）、Joint `j6`（14／8／1,226）がすべてpassed。4親のsource／lock／製品／raw終端変更0を確認した。clean helperが各親のactual code形状・length／SHA一致を要求し、変更前のv5親を流用できないため、3旧profileの確認はこの保存点に対する1回限りの正式回帰として行った。原本と5採用fileのbefore／after pinは `../../v6-final-parents.json` に記録する。

ユーザーの「CI使わず、こちらで実行できますか？」に従い、このPCで `cr6` を実行しpassed／completeを確認した。保存点は `44cc63ef01fc605e76e73ffddcf2167817a3c8be`、tree `7df17c0ea05bd8d1722babb1aa4e60f2221adb56`。1,415 tracked fileのGit blob／作業Source／fresh cloneの全bytes照合、独立SDKと明示offline依存、CoreCLR／NativeAOTの12 fresh Build、18新別PIDの各128Tick再開がpassed。74全bytes比較／75,829,862bytesが一致し、Source・入力・tool・製品・解決graph・consumer rawの終端不変確認もpassed。原本は [cr6/report.json](../artifacts/cr6/report.json)、SHA256 `1bd48e184ec96af79d62cff0835e5e1fed2a98fcc1ace8975383a297b552fbd8`。外側の実行記録は `../../v6-local-repro-receipt.json`、CI実行・remote操作は0。

これは選択した受入保存点のWindows x64再ビルド・再開であり、長時間matrixを追加反復した結果ではない。工程7の限定数値安定性・決定性と、工程8のローカルclean再現を完了した。64Hz性能、一般G5／全Physics Alpha、ARM64／他Target、新ControllerのGame／Lab／SDK接続は別作業として残る。CIは今回の対象外。通常の修正確認は対象を絞り、具体的な変更や失敗なしに全matrixを反復しない。以下の未実行・修復中の記述は各時点の履歴として読む。

検証準備では、Git safe.directoryのパス正規化、空環境値によるSDK解決失敗、Windowsの終了済み過去PID再利用、JSON日時のUTC型、D16 Session固有のscalar検査数／results配列をhelper側で修正した。実OS起動／終了時刻、今回18件内のPID重複禁止、全resultsのbool成功、完全raw比較を維持する。物理Source・固定入力・oracle・許容値は変更していない。5準備失敗はfailedのままで、成功集計へ継承しない。

容量整理はユーザーの最小保持指示に従い、4親の不要生成物9,158file／3,381,993,702bytesと、cr6の私有SDK・NuGet・fresh clone・Build・詳細ログ17,146file／3,829,307,420bytesを削除した。4親は155file／68,258,056bytes、cr6は原本・台帳・18最終保存の43file／19,764,280bytesを保持する。5準備失敗とfocused補助データも48file／20,781,969bytesを削減し、SHA／原因を `../../v6-preparation-failures-history.json` に保存した。削除後に失敗runの詳細rawを再照合できるとは扱わない。共有SDK／NuGet、Source／Git、正式親入力と成功原本は保持。簡易記録は `../../cleanup-summary-20261007.md`、各削除receiptは `../../v6-parent-cleanup.json`／`../../v6-cr6-cleanup.json`／`../../v6-preparation-failures-cleanup.json`。削除byte数には実行中に作成したコピーも含み、ディスク空き容量の純増や性能改善へ換算しない。

## 2026-10-06 回転Sphere/Box CCDのv6取り込み

候補のtight norm certificateを本実装へ取り込み、World／Proof CIDをv19-v6に改訂した。Solver・binary family19・旧default保存は維持。元の全区間証明・許容値・反復予算を保ち、追加norm下限を証明できた場合だけ誤差包絡を精密化する。未受入の旧v5 mode保存はFingerprintで拒否する。

実装後のsb6確認はCoreCLR／NativeAOTの失敗再現D16 seed3各250Tickがpassed、canonical 5file／1,667,625bytes一致。codec 133検査（旧proof revisionのhash正常保存拒否を含む）と旧default angular 9検査もpassed。CoreCLRの同seed4,096Tick・終端品質条件も275検査がpassed（Core-long/report.json）。修正後の正式G5を新規実行する。正式G5、clean再現、実CIは未確認。詳細は[Stabilization契約](../spec/physics-stabilization-v19.md)とsb6/report.json。私有候補の過去passを正式受入に加算しない。

## 2026-10-06 容量逼迫に合わせた最小保持

ユーザーの追加指示に従い、前回保持した過去データも削減。追加で約7.0 GB、前回と合わせて約18.9 GBの不要な生成物を削除した。過去runの重複raw・詳細ログ・作業コピー・再生成可能な実行製品を廃棄し、旧削除台帳も簡易版へ置換。[簡易ログ](../../cleanup-summary-20261006.md)に対象別の要点を残す。

工程8で直接参照する3親の固定台帳・選択再開データ・依存assets、現在のG5失敗を再現する小さな保存とreport、最新修正候補のSource・入力・短い確認report等を保持。共有SDK／NuGetと実装Sourceは保持。以前の「全raw／全Build JSONを保持」は前回整理時点の履歴で、現在の保持方針は本節による。削除した旧rawを現在再照合できるとは扱わず、正式G5受入と候補反映は未実施のまま。

今後の通常確認では、後続に必要な最小データと簡易結果を残し、不要な詳細ログや重複製品を継続して片付ける。

## 2026-10-06 検証後のログ・キャッシュ整理

ユーザー依頼により、この物理checkoutの不要な生成物29,521file／11,921,066,082bytes（約11.9 GB）と空directory1,974を削除した。再生成可能な過去のBuild／NativeAOT中間出力、重複製品、成功したBuild等のログ132fileが対象。削除台帳は[cleanup-result-20261006.json](../../cleanup-result-20261006.json)、整理計画と対象一覧もcheckout外の同じ場所に保持する。

検証report、失敗再現データ、canonical raw、Source／製品台帳、現在の私有修正候補と必要な実行製品を保持した。後続のsource再現に使う依存JSONは3,545file（project.assets.json 811fileを含む）を元のpathに残し、共有SDK／NuGetは保持。過去の製品不変確認は各検証時点の証拠であり、今回削除したBuild出力の現在の存続を意味しない。

今回の整理で実装Sourceと工程7／8の受入状態は変更していない。対象を絞った確認は終了し、私有修正候補の本実装への反映と正式G5受入は引き続き未実施。

## 2026-10-06 検証を対象へ絞る

v19を配置した同一Sourceで、Joint `jstb-v1`（14 report／8再開）、D16 `dstb-v1`（12／6）、Yaw `ystb-v1`（7／4）、公開Physics `pstb-v1`（33／30）の回帰を各1回実行しpassed。対応する旧producerのcanonical bin／tsvも一致した。過去の受入や私有候補の検査数を今回へ加算しない。これらは旧設定の互換確認であり、新v19の長時間受入とは別である。

新G5 `g5-stb-v1` はCoreCLRのD16 seed `0x2468ACE1`、Tick249→250で失敗を観測した。残りのproducer実行を停止し、原本を保存した。終端CoreCLR reportは生成されず、正式producer／consumer受入は0。既存製品で同じ1条件を250 Tickだけ実行した `artifacts/stb19-d16-f250-v1/run/report.json`（SHA256 `3ca35d0980dca47d9e4616b828ce6e24079791d699bcc826cea5fc1412e5ea97`）で、`SHAPE_SWEEP_INITIAL_ROTATION_PROXIMITY` を再現。失敗前後のauthorityとpending入力は保持されている。次はこの回転接触の境界条件へ修正と検証を絞る。新G5成功・性能・clean再現・実CI／ARM64は未成立。

修正候補は私有Sourceの1file差替だけで確認し、CoreCLRの同条件250／4,096 Tick、NativeAOTの250 Tickがpassed。250 Tickのcanonical 5file／1,667,625bytesは両Runtimeで一致した。候補は全区間のより強いnorm下限を証明できた場合だけ丸め誤差包絡を精密化し、固定許容値と元の運動を維持する。actual runtime Sourceへの反映・本実装のContract／Fingerprint更新・正式G5受入はまだ行っていない。

通常の変更はfocused検証と直接影響する回帰で確認する。保存処理の変更には別プロセス再開を加える。長時間・全Runtime・全seed・全再開のmatrixは、数値policy／保存形式の変更や正式受入などの節目に限定する。まず短い対象検証で失敗を直し、具体的な変更や失敗がないまま通過済みの全matrixを反復しない。以下の過去の「次」「未実行」は各時点の履歴として読む。

ユーザーの「整理した作業項目に順番に手をつけて作業してください」に従う作業記録。各工程の実装・検証・未確認を区別し、全工程や原W29〜48の完成とは扱わない。

## 作業順と現在地

2026-10-06追記：工程7の修復を明示opt-inの[Stabilization v19](../spec/physics-stabilization-v19.md)として専用branchへ適用した。私有候補はCoreCLR／NativeAOT各4,165検査、跨Runtimeの4別PID再開各145検査、CoreCLR seed1のD16 4,096 Tickを通過。これは実装ゲートで、正式受入ではない。旧4matrixと新G5を同じ最終Sourceで各1回実行する。候補ごとの追加監査を重ねず、性能・ARM64・実CIは独立工程として保持する。旧g5-f1のfailed原本と固定入力・oracle・予算は変更しない。

|順|作業|状態・次の受入|
|---|---|---|
|1|mainへの統合と保存点|local main `cdba8f3b09aec8a28ee9fc997b071376f875726c`。統合担当のlocked Restore／全Solution CoreCLR Build／公開Walk SDK生成／448 CPU検査がpassed。最新Physics Alpha／全旧suite／CIの正式認証とは別|
|2|統合SourceのController回帰・応答測定|同Source matrixと公開SDK8起動／正常closeの追加21検査がpassed。通常操作と固定Loadの前後比較は工程3|
|3|Loadと通常操作の追加最適化|[限定受入](physics-controller-proof-performance-progress.md)。2 Capsule source変更、18 report／runtime2,192＋orchestration356検査、77全bytes比較178,119,534bytes・4新別PID128Tick一致。実Console Sample Core45.707→38.861秒／Native53.177→47.358秒／SDK Core45.416→38.790秒。CPU Host時間の一様改善・長期性能は認証しない|
|4|Controllerからdynamic Bodyを押す|[v16数値／Session限定受入](physics-dynamic-controller-progress.md)。runtime1,923＋helper917検査、715全bytes比較74,173,698bytes・6新別PID128Tickがpassed。旧Physics defaultも両Runtime／repeat各55,811検査・30新別PID128Tickと固定SHAを維持|
|5|回転床carry|[v17幾何carry限定受入](physics-yaw-carry-progress.md)。各Runtime／repeat16,608検査、4新別PID128Tick、444全bytes比較17,184,514bytes。有限fixedCOM yaw Box／全orbit proof／allstatic Query view。一般Rigid応答・歩行等の同時運用は別工程|
|6|ControllerとJointの混在Session|[最終Sourceのv5限定受入](physics-joint-controller-progress.md)。jfin-v1は14 report／runtime20,256、8新PID128Tick／1,226比較操作515,719,080bytesがpassed。JNMの2 source同値比較と最終D16／Yaw／旧public回帰も完了。3専用予算境界fixtureは未達でNumeric coverage=falseを保持|
|7|限定Physics Alpha G5|[v19-v6の限定数値安定性・決定性](physics-g5-numeric-progress.md)がpassed。3 producer各6,518検査・96新別PID128Tick・2,128全bytes比較。性能・一般G5／全Alphaは別受入|
|8|ARM64／他Target／CI／clean再現|Windows x64のローカルcr6がpassed。保存点44cc63e、12 fresh Build／18新PID128Tick／74全bytes比較。CIは今回対象外、ARM64／他Targetは未実行の別作業|

## 2026-10-06 最終Sourceの回帰と残る工程

私有owned fork、補正前contacts／Island共有、同一CCD TOI内NormalMetric再利用を同値比較し、コメント／改行／v18仕様と再現toolingの確定後に4正式matrixを新規実行した。過去の短いA/Bや旧Sourceの成功を、この最終回帰へ継承していない。

|最終原本|report／新別PID128Tick|runtime／helper検査|全bytes比較|
|---|---:|---:|---:|
|Joint `jfin-v1`|14／8|20,256／108,869|1,226操作／515,719,080bytes|
|D16 `dfin-v1`|12／6|1,923／917|715／74,173,698bytes|
|Yaw `yfin-v1`|7／4|55,492／7,786|444／17,184,514bytes|
|公開Physics `pfin-v1`|33／30|167,463／596|62成功／56,981,982bytes＋2破損拒否control|

4原本はpassed。Joint／D16／Yawのsource・共有lock・製品・raw終端変更0。公開Physicsはsource162（lock16を含む）の変更0とcurrent31製品の独立hash確認であり、専用製品／raw終端変更台帳はない。Jointの1,226は28再検査を含む比較操作数で、固有file数ではない。原本SHAと旧raw全一致の範囲は[工程6進捗](physics-joint-controller-progress.md)を参照する。

工程7 `g5-f1` はstatus failed／stage three-serial-main-producers。CoreCLR主producer PID55844がexit1、12failureを保存し、NativeAOT／repeatのmainと96consumerは実行していない。source116／共有lock7の変更0は確認したが、製品／rawの最終不変pin・環境closureは未成立。数値／matrix／予算／環境／性能／G5 flagはfalse。実欠陥の修復と再受入が必要で、上記4正式回帰の限定成功をG5全体へ広げない。工程8の `eng/verify-physics-source-repro.ps1`、`.github/workflows/physics-source-repro.yml`、[再現契約](../spec/physics-source-repro-v1.md)は配置済み・未実行。cleanなSource commitとD16／Yaw／Joint／成功した正式G5の4親manifestは後続（g5-f1のfailed原本は親に採用しない）で、実CI・ARM64・Game／Lab／SDKへの新Controller接続・全Physics Alphaは未認証。

## checkoutと先行受入

以後の作業は `codex/physics-controller-next`、checkoutは `artifacts/physics-next/worktree`。mainで進行する別のLLM制作実験とsource・Build製品を分離する。これはworkspace内に作成したGit worktreeで、Codex管理worktreeの登録は未対応だった。mainの未保存変更や別laneを取り込むことはしない。

統合担当の原本は `artifacts/main-integration/run-20261005-144551-947c16fc/integration.json`。CoreCLRの0 warning／0 error、旧Walk raw 17,500,013bytesの一致を確認した。過去の機能別AOT／GPU証拠と今回の統合Buildは分ける。

## 工程2の同Source受入

原本はこのcheckoutの `artifacts/integrated-controller-v2/report.json`、SHA256 `e2bc49ce15afd766fedcfa334670d19d8586f41b1910b469454ec62273d804ea`。

- Windows x64 Sample／生成SDK8、CoreCLR／NativeAOT、Lab CPU／実GPU、実Console／Reloadの22 report、10,248検査がpassed。
- mixed／段差途中／Labの10別PID128Tickが、全State／raw event／final Saveを保持。85全bytes比較、446,851,466bytesが一致。
- 宣言264 source・共有依存185 source・54 lock・私有製品等513行は検証開始／終了で変更0。Console各caseのBuild中もsource凍結を検査した。
- Labは両Runtime各611Frame。正常16 GPU ownerのCreated4,336／Destroyed4,336、live／allocation0。重複したcapture観測をこの資源数へ加算しない。
- Console Sample／SDK × 両Runtimeは各26検査。CoreCLRは実Method更新、NativeAOTは実publish／new PID候補、Build失敗とretry、破損Load、旧state／画像保持と正常closeを確認。

初回 `integrated-controller-v1` はSDK8テンプレートのGame.ForkがSampleと不一致のためpreflightで停止した。Sampleの受理済み `session.Fork()` と同一になるよう `MutableControllerGame.cs.template` の1行だけを修正し、新しいv2を全実行した。failed v1のsource／lock変更0の原本を保持し、部分成功をv2へ継承していない。

旧受入rawとの追加照合はworkspace側 `artifacts/physics-next/cpu-baseline-v2/report.json`。Sample CoreCLRのmixed／stageとLabの17原本、72,174,766bytesが一致した。旧cconの受入SHAとraw bindingを `controller-cpu-baseline-v1.json` に保持し、旧failed Consoleを先行受入へ含めない。

再確認入口は `eng/verify-physics-controller-development.ps1 -OutputDirectory <new> -Gpu`。実ConsoleとBuildは排他で行い、実行中に関連src／eng／assets／tests／spec／lockを変更しない。公開SDK8の追加起動は `eng/verify-physics-controller-project-open.ps1 -InputDirectory <passed matrix> -OutputDirectory <new>`。

公開SDK8の追加原本は `artifacts/integrated-controller-open-v1/report.json`、SHA256 `81f30b7790508eaa5e88ea793b23659eabd6f1a708844d55e6b7068668404375`。両Runtime計21検査、実visible HWNDと所有PID、完全保存の起動／最終一致、通常WM_CLOSE／exit0、各Runner GPU105／105・live／allocation0がpassed。matrixの全検査数に二重加算しない。

## 工程3の限定受入

独立artifactの2 Capsule sourceは、同じ完全World bytesでforceReprobeが無いTopology copyと、既に受理されたcurrent StateのStep開始時検査だけを再利用する。private copyの入力は受理済みCapsule instanceのみ。設定／State／Inputは値、numeric Worldは独立Save／Loadで所有し、公的なskip flagを追加しない。外部／変更Topology／forceReprobe、実Cast／ContinueStep、Step後の全State検査は維持する。single-threadの契約で、並行安全性は追加しない。

原本は`artifacts/controller-proof-v1/report.json`、SHA256 `a63ee5a37de968c290a422100b633e06104cf803e2c81e696993141f791071bb`。同じfocused testを両phaseへ適用し、各Runtimeの変更前142／変更後146検査、固定109,820bytesの実Console Load、ground／stage各64Tick・4通常操作、4新別PID128Tickを比較した。18 reportの検査数合計2,192、別にorchestration356、77全bytes比較178,119,534bytesがpassed。6 GPU owner計630／630・live／allocation0、完全保存／event／RGBA一致を確認した。

実Consoleはbefore1回対after3回中央値でSample Core45.707→38.861秒、Native53.177→47.358秒、SDK Core45.416→38.790秒。JIT／warmと少数sampleを含む限定比較で、strict CPU Host Loadの一様改善はない。通常64Tickのp50／p95／最大、GC・process累積managed allocationを区別し、安定64Hzや一般tail latencyを認証しない。最終宣言503 source行・265継承製品行・14共通verification入力は測定窓の閉包であり、後の資料・tooling移設と区別する。

保存した`eng/verify-physics-controller-proof.ps1`は外側draftとbyte-identicalで、**受入済みbefore source checkoutと製品**が必要。全before成功後に候補2 Capsule sourceを意図的に適用するため、現在のafter checkoutへblind rerunしない。通常操作Probeはtestsへ移設したが、Program同一／csproj既定root変更だけの事後整理で、移設後Build・実行は未確認。[専用進捗](physics-controller-proof-performance-progress.md)／[v2契約](../spec/physics-controller-proof-performance-v2.md)を権威とする。

## 未認証の範囲

dynamic押し返し／回転床／一般Controller・Joint混在、長期・大規模性能、安定64Hz実時間、ARM64／他Target、全旧回帰／G5／fresh clone／CI／正式Alpha保存点は工程2の結果に含めない。原104週計画の全機能を、この順次作業だけで完成すると約束しない。
