# 位置Body計算・摩擦除算・反復配分の順次試行

2026-10-09。ユーザーの「順次よろしく」により、工程16判断後の `bb54067f6f7b455779a33483e0de2aaff2c54066` を初期baselineとし、次の三段階を順に試す。各段階を採用または見送りとして記録・整理・コミットし、そのcommitを次のbaselineにする。[結果](../plans/physics-large-world-progress.md#工程17位置body計算摩擦除算反復配分)へ悪化・失敗も残す。

17.1／17.2／17.3は試行・記録・整理まで完了し、全て通常採用見送り。以下は保存した試作の契約で、productionへ採用していない。17.3の品質はCoreの限定96Tickで通過したが、密集時のwhole-Tickと割当が悪化したためNativeを実行せず元に戻した。採否と容量整理は進捗を参照する。

## 1：位置補正のBody別数値再利用

Geometry BoxとPlane／静的Boxのcontact-only、通常coordinator位置補正だけに限定する。同じBodyのoriginal／current Quaternionの行列を別槽へ置き、Geometry参照・Body定義・質量・Quaternionの完全一致だけで再利用する。慣性tensorも同じ不変入力で一致させる。成功した数値だけを記憶し、検証の成功証明として扱わない。

checked Conjugate→点と位置の差、行列→BodyInverseInertia、transpose→inverse→rotationの三つの丸め付きTransform、接触group／拘束順序を維持する。Originalsの全コピーとfullSame、witness、全validationは残す。Joint／Mesh／CCD／Sleep／kinematic／特殊Controller／Legacy／projection／private position layout／実position waveは旧経路。同Tickのworkspace容量だけを再利用し、各scopeの開始・終了で全key・参照・readyを破棄する。World／保存／Forkへキャッシュを持ち越さない。

## 2：摩擦の定数除数を準備

摩擦metricの同じ正のdeterminantを使う二除算について、準備済みの整数除算をまずpure kernelで試す。unsigned絶対値、正確な共通2^32因子の除去、商・余り・nearest-even、符号とchecked Int64境界を旧式と完全一致させる。Int128.MinValueと最大値、tie、pow2、無効denominatorを確認する。hot loopでBigIntegerを使わない。checked numeratorとdx→dyの例外順は維持する。

初回入力はdense64-movingと固定回転・異質量Boxの初期接触から、canonical順で各最初12distinct tuple（最大24）を選ぶ。zero分子を自然に含む場合も除かない。初期poseの代表値であり、各phaseの分布を採取したものではない。Costはwarm32／測定32sample、各sampleで1024repetition、2／12反復、tupleごとに毎repetition一度準備してからdx→dyの二除算を行う。input・class・result digestと件数を時間外で照合する。

準備費用込みの短いkernel比較で利点がなければWorldへ接続せず見送る。有望な場合だけ既存PreparedMetricへ接続し、同じfull authorityとwhole-Tick比較へ進む。丸め誤差を受け入れる近似除算はこの段階へ含めない。

## 3：明示した反復配分の別Solver

旧defaultの四substep・各velocity12反復・position16を維持し、別のTick0選択として四substepのvelocity上限を固定 `[4,2,2,2]` にする試作を比較する。各substepの時間幅とposition16は変えず、wall timeに依存する適応や閾値探索を行わない。Geometry Box＋Planeのcontact-onlyに限定し、Joint／CCD／Sleep／Mesh／kinematic／Controller、既存の別position modeとの併用は拒否する。mode識別・保存／再開・Fork／Restore・topology候補を照合し、default保存互換性と失敗時旧状態保持を維持する。mode内の完全決定性と、旧Solverへの誤差を区別する。

初回実行前の品質条件を次に固定する。結果を見て緩めない。

fixtureはdense64／dense64-moving／anisotropic6の既存合法Box＋Plane構成とし、旧defaultを各32Tick保存する。新modeの品質はserialで先に判定し、最初の違反で有効な失敗JSONを閉じて以降のmode確認・Native・Costを止める。通過した場合だけworker1／2／4・再開・拒否・Session一fixtureへ進む。成功した既存工程15の確認全体は呼び出さない。

試作入口は`WithFrontLoadedBoxVelocity()`／`FrontLoadedBoxVelocityEnabled`。保存は識別`PHYBFV01`・version1・固定配分fingerprintを持つ80byte outer envelopeとし、既存default保存byteを変えない。`LastFrontLoadedBoxVelocityIterationBudget`は成功したmode Tickの配分上限10を示す派生観測で、実際のrow計算回数ではない。保存せず、fresh Loadと成功Restoreは0、Forkは保持、失敗Tick／Restoreは前値を維持する。

- 32Tickの各Tickでfreshな全接触と支持床の沈みが旧残差 `Scale/2048` 以下。
- 各Dynamic Bodyの旧結果との差がCOM `Scale/512` 以下、Quaternion符号を除いた回転角0.5度以下。
- 運動エネルギーが旧値＋`max(旧値の1%, Dynamic Body数×10µJ)` 以下。potential差は別に記録する。
- workers1／2／4、CoreCLR／NativeAOT、途中Load／Forkのmode内完全Save／event一致。未対応profileと後段失敗は旧状態を保持する。

品質違反なら小さい失敗原本と試作を残して通常採用を見送る。速度phaseだけの短縮や平均誤差で相殺して採用しない。これらは限定fixtureの受入条件であり、一般Scene品質の数学的保証ではない。

## 必要な確認・測定・整理

新しいfocused caseと最小Core／Physics closureを旧／新の同じ診断sourceで凍結する。1は実補正する回転・共有Geometry、原姿勢／現姿勢交互、raw／Joint等fallback、途中Load／Fork、後段bound失敗保持に絞る。2は除算の独立oracleと合法境界。3でSession保存を変更する場合だけ必要なSession closureと一fixtureを追加する。旧suite／GPU／Console／SDKを繰り返さない。

1の性能はCoreCLR通常JIT・自然GC、dense64 Jobs4とmoving64 Jobs4、各warm32／測定32の一組。2はまず準備費用を含むkernel一組。3は事前品質が通った場合だけdense64／moving64 Jobs4のwhole Tickを同じwarm32／測定32の一組比較する。有望な候補だけ同freezeの既定portable NativeAOTへ進む。悪化を消すための再測定はしない。

source／product／baseline SHAを監査後、今回の私有source・build・CLI・productと不要ログを削除し、小さい成功／失敗JSON・SHA・timing samples・見送り試作だけ残す。共有工具／NuGetや他taskのデータは対象外。密集64Hz・一般Joint／Controller／CCD・host60FPS・長期品質の完成扱いはしない。
