# 50Hz Refined solverの段階的試行

2026-10-15 JST、ユーザーが補正判定・収束・guardを順次実施するよう指定。親`e6cfffc`。旧版と同じ軌道を要求する最適化から範囲を広げ、旧方式を残す明示別profileで検証する。

- `RiceAdaptiveSolverProfile.Compatible=0`／`Refined=1`をimmutableで識別。既存constructor／CLI既定はCompatible、新6引数だけRefinedを選べる。RefinedはSphereAdaptive／Sphere／50Hz／TickAligned50のみ。旧W02〜W11はCompatibleの旧数値・全Saveを維持する。Refinedは新W12（rate28／motion32／adaptive36／solver40／shape44／warmCount48／warmStep52／body60）で保存し、未知／0 profile・不正組合せ・非canonical長・warmを拒否する。暗黙のprofile変換を行わず、Load／Resetは保存profileを保つ。
- 新旧間の軌道／Save／仕事量一致は合格条件にしない。品質production0.25mm／独立oracle0.2501mm、escape0、repair最大32、固定50Hz／鍋運動／整数丸めとcheckedを維持する。同一版・同入力内のReplay／Loadは全Save・統計・公開work一致を必須とし、拒否Stepは公開状態を保持する。
- root=数値／harness、API担当=profile／codec／CLI／focused、最大2実装系統。独立レビューは読取のみ。Build／engineはrootが直列実行し、新snapshot／原本へ保存する。
- 第1段階は元1/2/4/8/16/32の検査へ、8以降の10/12/14等を2pass刻みで加える。既存の品質閾値を満たした時に終了する。各passは従来の一方向走査1回であり、回数上限を変えない。
- 全時刻への追加判定版はtargeted対照を通ったがfresh Tick2でRICE_ANGULAR_SPEED拒否となったため採用しない。原本を残し、新規にToss中だけ追加判定する版を1案比較する。cold／静止時の元補正を保ち、同じ品質・角速度上限でfreshを確認する。対照のCompatibleも同じ製品でfresh実行する。
- 第2段階は第1段階を親に、球間位置補正の係数1.5を1.0／1.25へ変更した2案を独立比較する。その結果で品質と時間が良い親を固定して、走査方向をpassごとに交互にする1案を比較する。往路・復路は各々1passに数え、双方向を1passへ隠さない。速度支持の旧二接触blockとは別の案である。
- 第1段階のfresh拒否を踏まえ、第2段階の係数・方向変更もToss中だけに限定し、cold／非Tossは元の係数と順を維持する。これは事後に品質上限を緩める変更ではなく、明示した適用域の別候補としてsourceを保持する。
- 第3段階は、まず拒否されたpost-impulseのpair／鍋の実軌道・現在接触・余裕を観測し、保守余裕が過大な件数を確認する。実際の侵入・準備不足を単に許可する変更は行わない。新しい十分条件が成立する範囲だけを試作し、証明できない場合は元guardへ戻す。保存幅hintや一律半Tick制限を新案として反復しない。
- targeted比較の元W11 first／secondを完全Load検証し、私有harnessでprofileを明示したW12へheaderだけ拡張する。body・warm全値は保存し、今回warmの単位・表現・作用を変えないため、有効な同一初期推定として使う。公開の暗黙変換APIは追加しない。
- 各数値版は同一compiled typed consumer／Coreへpinし、半秒warm25→元入力Load→測定25、相対0Toss、CollectTimings=false、独立process ABBA、各入力50標本。基準旧方式は元保存列と厳密比較する。各候補自身のReplay25／Load13、全Tickの独立499,500球間＋鍋／床oracleを確認する。新旧の差は保存bytes差・統計／仕事量／品質の変化として記録する。
- 各候補はfresh1,000粒4秒を全Tick oracleで検査し、2秒／4秒seedを保持する。採用版は自分のfresh seedから2回のTossの自己Replay／Loadも確認する。targeted同初期状態と、各solverが自分で生成した軌道からの比較を区別する。
- 全Stepのmean／median／p95／max／20ms超過・warm／GC／割当／cgroup、事前選択ピークfirst[0,9,12,13]／second[3,9,10,12,13]、補正pass／区間試行を残す。観測時計や異cohortの率を速度利益へ合算しない。小差の場合は解消する疑問を固定した一度の別thread CPU診断が可能だが、成功するまで反復しない。
- 第2段階でgain1.0はchecks-toss対照のmeanを両入力で改善したが、第1段階単独の利益は不安定だったため、合成gain1.0版をCompatibleへ直接比較する。採取前に、同じ正確な数値DLL＋既存CPU consumerを使う一度の別thread CPU ABBAも固定する。目的は段階間の率を合算せず、新方式全体のCPU仕事とピークを確認すること。後続guard案の採否はこの親へ独立比較し、必要なら最終版をCompatibleへ直接比較する。
- 第3段階の観測ではpair拒否20件がすべて準備済みで、粒子ごとの丸めを含む実端点でも許容深度を超える。pair guardは変更しない。鍋の追加十分条件はRefined／Toss／単一author key内、相対座標の各成分16S以下・Cayley値S/4以下に限定する。旧判定を先に実行し、その最後の拒否だけをclosed-ball軌道全体のquartic Bernstein全係数<=0で救う。計算はchecked Int128、量子化local距離誤差208raw未満に対して256rawを差し引く。prepared深度は旧条件のinitialRadius<=Rかつactive bowl rowがある場合だけ加える。証明不能・適用域外は旧拒否を保つ。offlineのopen／細分証明は通常候補へ入れない。最初の拒否bodyを証明できても後続bodyやtrial全体の成立を意味しないため、実測のretry／全Stepで採否を決める。
- 品質・保存再開・旧互換と、全体／ピークの安定利益を採否で区別する。主な失敗・未採用案を保持し、未確認GPU／Windows可視／他CPU・ISA／長期安定性を明示する。SDK／cache／DLL／rawはpushせず、既存承認でbranch／PR更新、Actions skip。最終採用版だけを通常sourceへ反映し、既存Compatibleは保持する。
