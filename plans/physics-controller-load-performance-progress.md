# ControllerのLoad応答改善

2026-10-05、ユーザーの「約90秒かかるLoad応答の改善」に対応した。[制作接続](physics-mutable-controller-development-progress.md)の後続で、原104週W43〜47の現在状態証明・完全再開を対象にする。[実装契約と計測手順](../spec/physics-controller-load-performance-v1.md)を参照。Windows x64の限定最終検証はpassed。以下の変更前、失敗候補、最終候補、補足監査を個別に区別する。

## 実装

受理済みSessionのForkではControllerの現在幾何証明を再利用し、nested RIGSES14は従来codecで独立copyする。完全MUTCTL15のprivate受理済みbytesを保存し、公開Saveはcopyを返す。Game.ForkもSession.Forkへ接続する。状態・入力・FIFO・RNG・配列の参照共有は追加しない。

private Editは現在Physicsの完全bytes（未来terrain targetsだけ除外）と、全bindingのUUID／slot／generation／ColliderIdを完全比較する。同じ受理済みownerからSettings／Stateを固定copyし、依存が一致するときだけ幾何Resumeを再利用する。不一致ならfull Resumeへ戻る。全owner／Controller command／input／支持／targetの検査と、完全Encode後のCommitは維持する。

外部Session Load／Resume／Restoreと実Stepの全幾何検査、Game／Hostの全履歴replayとcanonical照合は維持する。保存version、fingerprint、writer順序、完全保存bytesを変更しない。失敗候補は前ownerとprivate cacheを交換しない。Capsule Step内部の検査・当Tickのcast／slide／carry／着地処理は今回変更していない。

## 固定入力と区間

旧Console失敗時の原本 `artifacts/controller-snapshot-v2/artifacts/cdev-v1/Console-Sample-CoreCLR/user.devhost` を使う。109,820bytes、Tick228、1 branch／457 commands、default logic、SHA256 `50d9f8b1c82817b4ad9e85134ab76281ce3c2d436d749138743782106d25c9d3`。後の `ccon-v1/user.devhost` は別の更新済み保存なので比較入力に使わない。

CPUの時計はstrict Game.FromSave／Host.Loadと保存までで、全履歴検査を含み、GUI／wire／GPU／Buildを含まない。実Consoleの時計はWin32 Load buttonからaction完了とRefresh／Pumpまでで、wire／Vulkan Capture／checkpointを含み、起動とBuildを除く。破損Loadと修正retryは計測区間の外で検査する。

変更前は初回の長履歴Loadを1回、変更後は3回のraw値と中央値を記録する。短い初期fixtureのwarmupは共通だが、長履歴処理のJIT／分岐warm状態を完全に統一した比較ではない。一般的なp95、長時間・全sceneの応答保証へ広げない。

## 検証原本

同じ固定保存の実Console応答は次のとおり。変更後の中央値で両Runtimeとも約48%短縮した。全履歴検査を維持するため、応答には現在も数十秒かかる。

|実Win32 Console Load（秒）|変更前1回|変更後のraw 3回|変更後中央値|
|---|---:|---|---:|
|CoreCLR|93.961|49.539／48.542／48.154|48.542|
|NativeAOT|102.559|52.993／64.201／52.490|52.993|

CPU内strict Host LoadのCoreCLR中央値は44.954秒（変更前86.853秒）、NativeAOTは52.834秒（変更前CPUはCoreCLRだけ）。CoreCLRの累計managed割り当ては約77.05GBから40.99GBへ約46.8%減った。これは全processの累計一時割り当てで、最大常駐メモリやGPU資源量ではない。owned Game Forkは変更前10回96.577〜100.062ms、最終候補10回5.630〜9.097ms、Session Saveは8,268bytesのcopyになる。極小Save区間のtimer値を高精度の速度比として扱わない。

生成SDK8 CoreCLRの同じ実Console操作は63.890／60.330／59.772秒、中央値60.330秒。SDKの変更前を今回計測していないため、Sampleの旧値からSDK改善率を算出しない。完全109,820bytesと256×256 RGBAはSample／旧結果と一致した。NativeAOTの64.201秒を含め、rawのばらつきを隠して安定したtail latencyや即時応答を認証しない。

最終統合は `artifacts/controller-load-snapshot-v1/artifacts/load-v2/report.json`、SHA256 `e6aca048d9bf1621767e4404fd6d1dd02a3a8cdfa9ebd7ca7f4a39ab22086dfb`。12 runtime reportの1,909検査とscript54検査がpassed。新CPUは両Runtime各132検査、Game／Session Forkの両方向隔離、nested公開配列／Save copy、無効input・pinned削除拒否、再署名したGround／速度／handle／支持／着地点の拒否、logic／System後段失敗時の全保持と正しいretryを確認した。CoreCLR／NativeAOT × mixed／stageの4別PIDは各128Tickで全状態／raw events／最終保存が旧原本と一致した。

統合の12全bytes比較1,462,966bytesに加え、補足受入監査で4再開のstates／events／finalを12全bytes比較117,220,922bytesとして再照合した。補足はruntime検査数へ加算しない。正常Console5 owner（旧Sample2／新Sample2／新SDK1）は各Renderer105／105、合計525／525・live0／allocation0。CoreCLR3 ownerは実ALC unloadとregistrationsAfter／retainedOwners 0、NativeAOTは正常process終了を確認した。Captureの同一owner観測を別資源として再加算しない。

補足受入原本は `artifacts/physics-controller-load/acceptance-v1/report.json`、46検査、SHA256 `05cabf1c0b7dc62b9c4cb4cd50d2b9829d26ec1d5bde87a88f3593157694fec1`。4 authority＋計測frontend／Probe／helperのtask11fileは元workspaceと測定snapshotが全hash一致した。source manifest SHA256は `888f949a17034bc554c52c3913c88c665d084b577b7a1bb324147f2f1a8fcc84`。初期コピー1,033files／8,858,207bytes、候補source guard485files／4,458,548bytesを記録し、コピー時の表示sum nullとmanifestの実lengthを区別した。候補の全sourceと、継承したraw結果・計測製品は実行前後変更0。

変更前のCPUと実Console両Runtimeは `artifacts/controller-load-snapshot-v1/artifacts/load-v1` に保持した。CPU CoreCLRのstrict Host Loadは86.853秒、実ConsoleはCoreCLR93.961秒／NativeAOT102.559秒。先行のwire-only再計測 `before-wire-CoreCLR-v2` は90.076秒で、GUI計測へ混ぜない。

`load-v1` 全体はownership testのbinary offset誤りでfailedのまま保持する。SettingsのBodyIdを8bytesとして数えたため、正しいstage flag266ではなく270を読んでいた。正しいfield値を実fixtureに照合し、writer順のcursor parserへ修正した。再署名したTargetY＋1 rawの着地幾何拒否と、owner／inputの拒否・cache保持を追加した。物理のgolden bytesを変更して検査を通したものではない。

最初の候補は3 production sourceの受理済みFork／Saveだけで、strict Host LoadのCoreCLR3回48.208〜50.409秒を観測したが、上記test failureを含むため受入しない。最終候補はprivate Editの依存全bytes照合と純粋input validatorを含む4 production sourceである。成功した変更前CPU／Consoleだけをhash付きで継承し、元report／raw timings／保存／RGBA／資源回収／ALC unloadを再照合する。新候補の実行前後には継承rawと製品も固定確認する。

依存は前工程の23 project source閉包を独立copyした固定snapshotを使い、元workspaceの並行描画変更を戻したり再認証したりしない。sourceは段階ごとの全hashを保持し、候補交換の4 production source、計測frontend、検証器だけの修正を区別する。`.tools`／NuGet資材のjunctionと、fresh Git clone／CI／正式保存点も区別する。

旧Sample製品・依存DLL／EXE、shader、固定保存、4再開原本の補足監査は `artifacts/physics-controller-load/reference-audit-v1`。137files／213,258,915bytesのうち124filesを過去の固定report／ledger SHAへ照合し、残る13filesは今回初回pinとした。baseline開始後の事後照合であり、baseline開始前の新監査を実施したという証拠ではない。補足helperの初回変数衝突failedと、次receiptのbytes集計nullも原本保持し、正しいRecheck receiptと分ける。

測定後Recheckは1,080検査passed、`after-verification-report.json` SHA256 `db14b1f4d36a4e8815cc4abdead8e653a1181235a055976245537ecd506ff932`。最初のwire-only runはCoreCLRのdebug環境指定不足でMETHOD_UPDATE_DISABLEDとなりfailedを保持した。修正後のwire-only v2、成功したbaseline、最終matrixを別原本として扱い、全run成功へ書き換えない。

## 再現と残務

`eng/verify-physics-controller-load.ps1` は独立した変更前sourceコピーで実行する。旧製品・shader・再開原本を `-BaselineDirectory`、候補4 sourceを `-CandidateSourceRoot`、新規出力を `-OutputDirectory` で指定する。失敗親からの変更前証拠の継承は `-ReuseBaselineResultsDirectory` で、指定したtest offset failureとsource／raw／製品の固定が一致する場合に限定する。

全履歴の再実行、nested codecの独立copy、実移動の幾何処理は残る。Capsule自体のprivate証明再利用、一般COW、履歴短縮・別codec、dynamic押し返し／回転床、長期性能／ARM64／他Target、G5／全旧suite／Clone／CI／正式保存点は本工程で受入しない。

本工程の新規実装・検証・資料確定は完了した。統合担当へこの限定受入を引き渡す。元workspaceの別描画laneと、検証完了後に統合担当が行う標準lock修正／統合Build／Commit／main反映は、このsnapshotの受入と別工程である。本工程ではCommit／ブランチ変更を行っていない。
