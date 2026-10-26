# 50Hzの探索・算術・行配置候補の比較契約

2026-10-15 JST。ユーザー指定の3群を実試行する。基準HEAD `f73f9fc30deee8b94cbd2c20d7e71579b8d611b1`、通常数値は`7d70d09`。対象はSphereAdaptive／1,000粒／fixed50Hz／TickAligned50。侵入production0.25mm／oracle0.2501mm、repair32、dt・分割・反復・接触順・丸め・checked例外・保存を維持する。

1. preorder木のstackless query。旧DFS順・node/leaf訪問・append順・容量拒否prefixを保持。既存Left欄のsubtree終端利用を最初の候補とし、数値変更やoverlap省略を混ぜない。
2. 50Hz非dyadic算術。支持cutoffの前計算とpositive-gap定数除算を別候補にする。dyadic既存路と範囲外の旧式fallbackを保持。前計算overflowは新たな拒否にしない。既存公開DivisorReuses指標の意味を変えない。
3. 接触準備・配置。Currentの有効warmを先に判定できる非overflow範囲だけを早期打切りし、範囲外と不明slotでは旧順へ戻す。normalはWallVelocityを同slot cold配列へ分離して88→64Bをまず比較する。追加配列1、同じ総payload＋配列headerの案であり、容量削減と称さない。layoutのみ公開NormalRowBytes=64への意図的診断差を許可し、それ以外の公開仕事量は全項一致。追加SIMDは配置案の結果を見て、必要がある場合に同一接触内の別候補とする。

- 私有snapshotで個別に実装し、Build／engineはrootだけが直列実行。数値実装はrootと算術担当の最大2系統。個別数値patch、focused fixture、全source／製品manifest、失敗を含むrawを新規folderへ保持する。
- 一次比較は同じ元W11二入力、半秒warm25→元保存再Load→測定25、相対0Toss。CollectTimings=falseの直接typed Step外時計を用い、各候補独立processのbase→candidate→candidate→base（各窓50標本）。同一数値を同じsaved trajectoryで比較し、全Save byte・29統計・公開42/17/7・品質・自己Replay25／Load13を照合する。consumer sourceは同一、可能なら元consumer binaryを全製品へ固定する。
- 個別候補は同時に混ぜない。全Stepと対象phaseを区別し、計時ON／private診断は通常性能へ混ぜない。平均・median・p95・max・20ms超過・cold warm・GC・割当・cgroupを残す。別cohortの時間・率を合算しない。
- treeとcutoffの初回全Save一致後、treeは両窓悪化・cutoffは一窓悪化。gapの初回は+0.30%／-3.79%で小差だった。残るearly／layoutの結果を採否へ使う前に、gap／early／layoutの3案について一度だけ別thread CPU ABBAを追加する。元CPU consumer binaryと今回の正確な数値DLLをそのまま共有し、新Buildしない。目的は小差と準備費の解釈を補助すること。一次時間へ混ぜず、都合のよい再測定として置き換えない。
- earlyの一次はmean -3.21%／-0.14%と小さいため、私有派生版でeligible／safe／warm-hitのlong3項（24byte、配列0）だけを数える。元earlyとの全Save／公開workを照合し、実Stepで省ける予測数を確かめる。観測版の速度は採否へ用いない。
- tree v1では終端のworld fieldをloop条件から繰り返し読む形だった。appendが木を変更しない条件に基づき、treeCountをquery入口で一度localへ読むv2を一度だけ追加比較する。v1の失敗結果は残し、同じcandidateの単なる再測定とは区別する。候補順・仕事量の条件は同じ。
- 数値／保存／拒否保持が通り、両窓で全Stepの利益が安定する変更だけを通常採用候補にする。単回のnoiseが疑われる場合は同じ候補を都合よく反復せず、同一DLL対照または対象phase／thread CPU等の解消する疑問を固定した追加確認を行う。利益不安定の試作も再現可能な形で記録する。
- 採用併用版は親との直接比較、関連focused、旧Continuous50／64または旧CCDの主要互換、関係する拒否Stepの公開状態保持を確認する。通常sourceは計測した採用snapshotとbyte同一にする。Windows可視／GPU／他Target／長期安定性へ結果を拡張せず、Actionsはskip。既存承認に基づきbranchへpushしPRを更新する。
