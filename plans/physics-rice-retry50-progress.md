# 50Hz再試行の接触構造と局所速度解決

2026-10-15 JST、親`e291f63`。ユーザーの「試して」により、支持グラフの再試行間保持と、guard拒否を起点にした同dt追加solveを実装・比較した。[契約](../spec/physics-rice-retry50-v1.md)／[全試作・再現](../prototypes/physics-rice-retry50/README.md)／[集計](../prototypes/physics-rice-retry50/results.json)。

## 比較条件

対照は前工程で採用したRefined gain100（W12）。1,000粒、fixed50Hz、TickAligned50、同じ元W12 body／warm、25Tick warm→入力再Load→相対0Toss→25Tick測定、独立process ABBA、各入力50標本、計時scope OFF。元compiled consumer／Coreをpinし、Physicsだけ変更。異cohortの絶対値・率を合算しない。

品質production0.25mm／独立oracle0.2501mm、escape0、repair32、dt／丸め／checkedを維持する。全Tickの独立499,500球間＋鍋／床oracle、各版自身の全Save／統計／全公開work Replay25／Load13を確認する。第1案は数値同値、実TopologyBuildRows／ReuseRowsだけ意図した変化を許す。第2案は私有の別軌道実験で、採用するなら公開W12を上書きせず新profile／codecが必要。

## 支持接続情報の保持

v1はdt依存のcache／dirty／速度追跡を旧通りcoldとし、次のBeginTopologyだけが同じactive slot／A/B／membership世代の隣接構造を復活させる。Refined専用の2配列＝384KiB。whole trial／Load／Step finally／支持例外／世代wrapは失効。

fresh200、focused16条件と旧Refined API／codec／late拒否は合格。一次ABBAの全Save・公開workも対照と完全一致したが、実復元0・retained rows0、構築数5,978.44／5,868.92件/Tickは不変。全Step mean18.505232→18.904512ms／17.814392→18.944558ms（+2.16%／+6.34%）、指定peak−3.11%／−2.18%。管理費だけが増え、v1は見送り。

v2は接触減少時も差分更新する。全保存辺のA/B／membershipを先検証し、各body chainを1回だけ走査してinactive辺をsplice、削除slotのmembershipを0に戻して保持listをcompactする。再活性化は元canonical登録へ戻す。endpoint／世代不整合はcold fallback、追加配列なし、走査O(Count+E)。v1原本を置き換えない。

v2はfresh200、focused29条件と既存API／codec、全Save・宣言した公開workの対照一致を合格。構築数は5,978.44→4,931.96／5,868.92→4,861.16件/Tick（17.50%／17.17%減）、実復元6回/25Tick。保持1,046.48／1,007.76行、削除77.80／75.96行、chain visit2,046.88／1,969.52件/Tick。しかし一次mean31.060798→31.379784ms／27.158133→32.384348ms（+1.03%／+19.24%）、指定peak+26.09%／−38.88%で通常時間の利益が揃わず見送り。

## 拒否接触の同dt追加solve

元guardが拒否した準備済みpairだけを起点に、現dt／gap／法線／TargetRaw／Impulseのまま既存hard支持solveを追加する。Impulseが動いたBodyのincidentへcanonical順に伝播し、2追加pass・1回512行・Step全体1024行／2episodeで打ち切る。新しい速度目標やguard余裕を導入しない。

変更後はCoverage→既存Future閉包（上限8）→元の全pair／床／鍋guardを1回再検査。無変化、予算切れ、再検証不合格なら元の復元・半幅へ戻る。Refined私有試作のみ、追加scratch payload8,320bytes（1,000粒）。全Step時計内の私有counterで実行機会を記録する。

fresh200とfocused17条件、旧Refined API／codec、自己Replay／Load、Compatibleの旧保存列一致を確認した。focusedのlate拒否は有効snapshot Load後の私有axis fault injectionで、追加solveのepisode2回に到達後のRICE_AXIS_NORM拒否で公開Save／統計／work／timings保持を確認する。通常APIで不正axisを受理できるという意味ではない。

一次ABBAの全Step mean24.526910→25.568030ms／19.554839→23.049777ms（+4.24%／+17.87%）、指定peak+14.21%／+22.84%。firstはretry13→11／substeps40→38、secondは7→7／33→33。firstの9episodeで2回救済、2,498追加checks／499追加solves／1budget拒否。secondは1episode、512checks／100solves／1budget拒否、救済0。

救済したfirst相対Tick23／24は、それぞれ251／194追加checks、43／34追加solvesだった。事前指定した重いTick0／9／12／13の救済は0。追加計算を抑えるだけでは、実際に救済した2件も失い得る。今回はピークを含む全体の利益を確認できず、一次結果では見送りとする。率全体を特定の命令・追加counterの費用へ因果帰属しない。

## 確認と範囲

v2／recoveryの各一度の別Thread CPU比較は、v2結果を読む前に採取条件を固定し、一次wall標本とは分けた。CPU meanはv2−23.75%／−4.05%、recovery−2.87%／−19.90%。指定CPU peakはv2−27.37%／−26.60%、recovery+15.19%／−26.85%。一次wallとは逆の結果が出ており、全体の安定利益を確認できなかった。率全量を特定の命令へ帰属せず、今回は通常採用0、元Refined gain100を維持する。

一次24＋別CPU16＋Compatible4＝44report／2,200行／88gzip、50比較の全Save bytes・SHA・公開29／42／17／7（宣言したtopology2項だけ差を許し合計一致）、私有counter反復一致、自己Replay25／Load13・品質を確認。fresh3×200、測定GC0／cgroup throttle増分0。6成功Buildは警告0／error0、PhysicsのAOT解析は有効。通常236入力は`e291f63`とbyte不変。通常のnew profile／codecは追加していない。

独立レビューで全88gzipのbytesと全row SHA、44final保存、50比較の公開値・同数値40比較の全私有counter、全cohort集計、source4／実製品10manifestとnormal236不変を確認した。監査初稿のas-built/pin後path混同は記録を保持して読取checkerだけ修正し、同じ対象へ再実施した。

Linux managed CPU限定。SDK／cache／DLL／rawはpushしない。Windows可視／GPU／他CPU・ISA／長期性能は未確認。
