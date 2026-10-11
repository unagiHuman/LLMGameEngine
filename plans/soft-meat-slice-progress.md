# 1〜2cmの肉スライス・たわみ・転倒と実測

2026-10-10。`codex/venison-butchery`。[起動と操作](../src/Samples.SoftMeat/README.md)／[限定契約](../spec/soft-meat-slice-v1.md)。通常の[自由切断Sample](soft-meat-sample-progress.md)を保持し、20×8×10cmの肉塊から厚さ10〜20mmの一枚を切り離し、たわんでまな板へ倒れ、静止する操作を追加した。代表厚さは15mm。皮・骨・調理は後続へ保持する。

## 制作と確認結果

CPU doubleの体積XPBDと実際のtet接続を使い、刃が通った有限patchから接続を解放する。予定の材料面から20µm未満の代表刃だけ、その面を保持する限定近似を選んだ。完全分離後に薄片上部へ一度だけ+Xの刃押し速度を与え、その後は重力、弾性、減衰と接触で動く。回転・たわみ・着地姿勢をclockのanimationで指定しない。元肉塊との接触は、現在AABBを使う+X一方向の非反作用proxyであり、一般の柔軟体同士の面接触や自己接触は実装していない。

[CPU原本](../artifacts/soft-meat-slice/checks-v1/checks.json)は39/39 passed。既存自由切断と、10／15／20mmの分離・体積と質量保存・たわみ・床での静止・刃押し一回限定を確認した。CPU fixtureの15mmは分離frame106／静止30frame確認177、描画Hostの代表負荷は分離105／静止確認176であり、入口のframe番号を混同しない。

限定Sample Buildは37.10秒、警告0／error0。同じ凍結製品を使う[実入力チェック](../artifacts/soft-meat-slice/native-s-v2/native-input-checks.json)は5/5 passed。起動したconsumer自身の前面・所有者を確認してS／R／closeを送り、実WndProcから代表切断、たわみ、静止30frame確認、未切断肉塊へのresetと正常回収を検証した。この操作runは通常の実時間物理であり、主FPS測定とは別に保持する。最初の入力fixtureは自身の窓の前面状態を確立できず、S／Rを送信せず正常終了した原本を `native-s-v1` に残す。

同じ製品の[実録画原本](../artifacts/soft-meat-slice/visual-v1/report.json)は600描画frame、CaptureEvery2、30fps相当の実PNG300画像。切断前、薄片がたわんで倒れる途中、平たく着地した画像を確認し、今回の代表visualを受理した。具体的な画像は[切断前](../artifacts/soft-meat-slice/visual-v1/captures/frame-0028.png)、[たわみ途中](../artifacts/soft-meat-slice/visual-v1/captures/frame-0057.png)、[着地](../artifacts/soft-meat-slice/visual-v1/captures/frame-0088.png)。録画のwall費用はFPS評価へ合算しない。

実PNG300画像から[slice-15mm.gif](../artifacts/soft-meat-slice/slice-15mm.gif)を960×540で生成した。GIFの10ms量子化に合わせ30／40msを周期的に配分し、30Hz原本の10秒simulation時間を維持する。画像とsimulation tickの対応は `visual-v1/captures.json` に残す。

## 主測定と60FPS判定

**このPCで常時60FPSは未達。** 凍結製品で600frame warmup後、60Hz待機ありの1,800frameを測定した。Windows CoreCLR、RTX 4070 Laptop GPU、producer1920×1080／表示窓1440×810、FIFO・3 Present contexts。PNG Capture／内部GPU Profilerは停止し、毎描画frameで120Hzの物理を2step進めた。通常操作の実時間accumulatorとは区別する。

| 主測定区間 | frame数 | Work中央値 | p95 | 最大 | 16.67ms超過 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 全frame | 1,800 | 8.6483ms | 14.7747ms | 35.6258ms | 54 |
| 切断開始〜静止確認 | 351 | 8.5302ms | 16.9189ms | 35.6258ms | 20（5.70%） |
| 刃を操作しているframe | 183 | 9.2498ms | 19.6284ms | 35.6258ms | 20 |
| 実際にtopologyを更新したframe | 30 | 13.4148ms | 24.5054ms | 35.6258ms | 10 |
| 刃操作終了後の転倒〜静止確認 | 168 | 7.7545ms | 13.1116ms | 16.4892ms | 0 |

主測定の3cycleは開始／分離／静止確認が660／705／776、1260／1305／1376、1860／1905／1976。各cycleで切断開始から確認まで117frameを含む。frame番号は0始まり。切断〜静止区間の20超過はすべて切断中にあり、最も長いstageはCut10件／Draw5件／Physics5件だった。全frameの54超過には、この区間の外の34件も含む。切断後168frameのWorkが期限内だったことを、全frameの安定60へ広げない。

切断〜静止区間のstage中央値はCut .2733ms／Physics 3.6731ms／Mesh .0658ms／Draw 3.3233ms／Present返信 .6566ms。最大frame683は受理切断で、Cut22.1910ms／Physics7.0197ms／Mesh.1273ms／Draw5.4396ms／Present返信.8410ms、Work35.6258ms。Draw wallはCPU uploadとGPU待機等も含み、Shader単独の時間ではない。

全frame開始間隔は平均16.6667ms（59.99994回/秒）、p95 17.0845ms、最大35.6283ms。完全な30個の1秒窓は59〜61frame開始。切断〜静止区間のframe間隔もp95 17.1889ms／最大35.6283msで、平均60だけを各frameの期限達成としない。Workは入力・切断・solveと診断・surface生成・GPU Draw／共有copy・consumer Present返信を含む。pacing、frame観測rowのbuffer追加とrun後のfile書出しは除き、入力／cut／cycle記録のbuffer費用は各stage内に含む。frame間隔はpacingと観測費用を含む。Present retirementとframe開始の観測であり、physical scanoutを測定していない。

## 初回cutを含む独立run

[cold-v1](../artifacts/soft-meat-slice/cold-v1/report.json)はwarmup0の600frameで、切断開始60／分離105／静止確認176。切断〜静止の117frameは中央値7.3043ms／p95 24.5789ms／最大39.4253ms、14超過。最初の受理切断frame72はWork31.6993ms／Cut26.2039msだった。全600frameには最大179.2907ms／76超過もあり、起動後の処理をwarmupで消して初回60達成としない。coldとwarm主測定は同じ製品の別runとして保存し、run間ばらつきを速度改善へ読み替えない。

## 状態・資源・凍結原本

主測定は最大350node／1000tet、最小signed体積比.551013、最大strain.294431、Step3600適用／拒否0。各cycleは2片へ分離し、分離した薄片の質量.1248kg、最大たわみ4.580mm、剛体fitを除いたRMS残差最大2.898mm、最大node残差11.023mmを記録した。静止確認時は傾き89.864度、床からの最高高さ14.905mm、RMS速度.0001513m/s／最大速度.0003014m/s、床contact30node。proxy侵入の観測最大は0mだったが、これは一般面接触の検証ではない。

主測定・cold・録画はcompleted、最終topology適合true、未対応内部face／非多様体face／境界tag不一致／非多様体表面edgeの4件数すべて0。主測定は全2,400frameのPresent retirement、通常画像readback0、producer／consumerのLive0・AllocationBytes0、NT handle9／9の回収を確認した。cold600／録画600も正常回収。録画の明示診断転送は通常画像転送と区別する。

製品は `artifacts/soft-meat-slice/products/v1`。Sample DLL SHA256は `78ba3275de36acbd07cf91f6965c30b43c80d031778af2a32e5071ca30a9220a`。主測定・cold・録画の`ProductSha256`と`FinalState`は同一で、最終state hashは `56f8560c69b6fb15f808848152f0c42ae3412c4f267b0cf839879474534ed590`。製品、今回の原本、旧自由切断の原本を保持する。

主原本は[benchmark-v1/report.json](../artifacts/soft-meat-slice/benchmark-v1/report.json)と[analysis.json](../artifacts/soft-meat-slice/benchmark-v1/analysis.json)、同runの`frames.jsonl`／`cuts.json`／`slice-cycles.json`。初回は[cold解析](../artifacts/soft-meat-slice/cold-v1/analysis.json)、実画像は[visual解析](../artifacts/soft-meat-slice/visual-v1/analysis.json)と`captures.json`／PNGを参照する。録画の計測値を主測定へ混ぜない。

各runの`manifest.json`に製品・Shader・SourceのSHA256とPC条件を記録し、[completion.json](../artifacts/soft-meat-slice/completion.json)に照合結果をまとめた。実行した凍結Sampleの7入力と現在Sourceが一致し、CPU39確認、実入力5確認、実PNG300画像、3runの製品・最終state一致と正常回収を確認済み。

## 残務と次の改善

今回は限定Sampleの実装・代表visual・実測を完了し、16.67msの性能予算を維持して未達をBacklogへ残す。次の性能対象は、初回と受理切断の候補生成・接続検査、CPU体積更新とslice診断、Mesh upload／Draw待機の尾部。今回の成功済みrunを再測定して置き換えず、次の変更の影響を個別に測る。

予定material plane、+X一方向の非反作用AABB proxy、自己接触なしという範囲を維持する。一般斜め切断、任意の近接planeでの反復切断、元肉塊への反作用、複数スライスの積み重なり、実測物性への校正、皮・骨・調理、完全Save／Load、SDK／NativeAOT／他Targetは残務。Horn fitは単一seedの反復なので、厳密な180度反転などで剛体回転を除けずたわみ／傾き診断を誤る例外が残る。今回の約90度の代表転倒の確認を、全姿勢の診断保証へ広げない。
