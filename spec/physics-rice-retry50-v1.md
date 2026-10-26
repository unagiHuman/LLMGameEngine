# 50Hz再試行の接触構造保持・局所速度解決

2026-10-15 JST、親`e291f63`。ユーザーの「試して」により、次の2案を順次実装・比較する。元のRefined（gain100）を対照とする。最大2実装系統、Build／engineはrootが直列で実行する。

- 第1案はRefinedの再試行で支持グラフの接続だけを保持する。slotのA/B、active集合、canonical rank、追加／inactive edgeを管理し、whole trial／Begin／Load／世代wrapで失効する。dt依存Target／cutoff／warm倍率、速度gate、dirty／unsafeと速度追跡は従来通り再準備する。単にcacheValidを維持して旧速度判定を使う変更はしない。
- 第1案v1はinactiveをcold fallbackとしたが、実測で復元0／構築削減0だった。増減差分の案を実行するため、v2を1回追加する。全保存辺のA/B／membershipを先に検証し、body chainを1回ずつ走査してinactive辺だけspliceし、保存slot listをactiveだけへcompactする。追加配列なし、O(Count+E)の管理費を含める。endpoint変更・世代不整合はcold fallbackを維持し、v1の原本を置き換えない。
- 第1案は数値・全Save bytes・29統計・AdaptiveWorkの40項・Coverage17項・Geometry7項を対照と厳密一致させる。実仕事を示すSupportTopologyBuildRows／SupportTopologyReuseRowsの2項だけは意図した差を許し、両項の合計は一致させる。同版のReplay／Loadはこの2項も含め完全一致。Compatibleは全項一致する。
- 第2案は、準備済み粒子pairのpost-impulse guard拒否だけを起点に、原因接触と影響した隣接行を同じdtで有界回数追加解決する。coverage／Future／元の全guardを再検査し、不成立なら従来通りrollback／半幅へ戻る。安全判定を緩めず、追加solve数・影響closure・再検査回数を有限上限に固定する。Toss中のRefined私有試作のみ。
- 第2案の初稿は最大2追加pass、1episode512 row-check、Step全体1024 row-check／最大2episodeとする。既存の同dt TargetRaw／gap／Direction／ImpulseRawに対しUnsafeAtSpeedとhard支持solveを使い、新しい速度目標・倍率・摩擦係数を導入しない。Impulse変化Bodyのincidentだけをcanonical昇順のcurrent／nextへ伝播する。no-changeは停止、row予算の途中枯渇は救済失敗として元rollbackへ戻す。2pass終了後にcoverage→Future閉包（既存上限8）→元の全guardを1回再検査し、needsReplayなしで通った場合だけ受理。同widthへ追加episodeを再帰しない。guard witnessは毎call失効し、slot A/B／active／prepared／rank／clock／width／dt等を消費時に確認する。
- 第2案の新旧軌道一致は要求しない。同一版の全Save・統計・全公開workのReplay／Loadは厳密一致を要求する。通常採用する場合は公開済みW12の数値契約を上書きせず、新profile／codecとして区別する。試作中のprivate W12は公開互換の主張をしない。
- 品質production0.25mm／独立oracle0.2501mm、escape0、repair最大32、50Hz固定dt／鍋運動／checked丸めを維持する。旧Compatibleの数値・保存は維持する。拒否Stepで公開状態を保持する。
- 共通compiled consumer／元Coreをpinし、Physics DLLだけ変更する。元W12 first／secondは同body・warmのまま使い、25Tick warm→元入力再Load→相対0Toss・25Tick測定、独立process ABBA、計時scope OFF、各入力50標本。mean／median／p95／max／20ms超過、事前指定peak first[0,9,12,13]／second[3,9,10,12,13]、retry／substeps／pass／公開work／GC／割当／cgroupを残す。
- 各候補はfresh1,000粒200Tickを全Tick独立499,500球間＋鍋／床oracleで検査する。候補の自作seedも採用時に2Tossの自己再開を確認する。第1案は実再試行を含む元Refined原本との数値同値を、第2案は自身の軌道・品質を確認する。適用率や局所solve成功率は専用観測か明示counterで記録し、時間差から逆算しない。
- 第1案の採否を決めてから第2案の親を固定する。小差は一度の別Thread CPU ABBAで診断可能だが、採取前に疑問を固定し、通常wall時計へ混ぜない。失敗原本を保持し、成功するまで再測定して置き換えない。
- 第1案v1は復元0・数値／仕事量不変・mean両窓悪化で不採用。第2案の親は元Refinedのbaseに固定する。v2の差分削除は独立候補として同じbaseへ比較し、もし両方が採用候補になれば別の併用比較が必要で、個別の率を合算しない。
- recoveryの一次はretry first13→11／second7→7だったが、全Step meanと指定peakは両窓悪化した。v2の結果を見る前に、v2とrecoveryについて各1回だけ、既存CPU consumer＋実測数値DLLをpinした独立Thread CPU ABBAを追加する。目的は実仕事の変化が主thread CPU時間にも出るかを確かめることで、一次wallの不利益を別cohortの数字で置き換えない。v1は実再利用0なので追加CPU比較しない。
- Linux managed CPU限定、SDK／cache／DLL／rawはpushしない。ソース・全候補の復元patch・集計・結果を記録し、既存承認によりブランチ／PR更新、Actions skip。Windows可視／GPU／他ISA／長期性能を未確認として残す。
