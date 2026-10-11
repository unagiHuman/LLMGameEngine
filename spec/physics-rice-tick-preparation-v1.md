# 球形米のTick単位接触準備再利用 v1

2026-10-11。[Sphere予測／CCD v8](physics-rice-sphere-ccd-v8.md)の数値結果を維持し、候補配列の作り直しによって失われていたpair slotと非接触証明の寿命をTickへ移す。SphereCcdだけへ適用し、SphereContactsは従来経路の比較対象として保持する。候補・区間幅・拘束式を変える新Solverではなく、保存されない準備情報の再利用を対象にする。性能結果は[対応する進捗](../plans/physics-rice-tick-preparation-progress.md)へ記録する。

## 再利用の単位

候補配列のindexではなく、正規化したBody組 `(A,B)` をキーに、持続接触のslotと分離certificateを参照する。同じTick中にgrid／swept候補の順序やindexが変わっても、同じ組の準備情報を取り直さない。新しい組だけを初期化する。

準備履歴とhash領域はconstructorで事前確保する。履歴容量は `min(65536, Count*(Count-1)/2)` を基本とし、Bodyが1個の場合も最小1slotの領域を持つ。候補本体の上限65,536とは別に、Tick内で訪れたBody組の履歴をこの容量へ制限する。

Tick開始と受理状態からのTick再試行でキーとcountを初期化し、別Tick・拒否試行の情報を新しい試行へ引き継がない。配列indexが別のBody組を指す場合に古い証明を誤用しない。過去の組が履歴を満たした場合は、準備履歴のキーをclearしてcountを0へ戻し、現在の全候補を再mapする。候補本体・warm本体・候補順を変えず、履歴満杯だけを理由に新しい拒否を追加しない。候補本体の既存上限と診断は維持する。

正接触は従来どおり、現在相対COMと保存相対COMの変化を使うmanifold有効条件で判断する。正接触の有効性判定とwarm取得を先に行い、その後に分離証明を検査する順序を変えない。接触が作られた組では、同じキーが正しいworking contactを指すように更新する。

Sphereの分離証明は保存COM間距離の厳密floorからreachと丸め余裕を差し引いたMarginを持つ。現在相対COMと保存相対COMの差のL1長がMargin未満の場合だけ、接触準備を省略できる。Body組の同一性と現在位置による検査を省かない。

## 変えない処理

- 各区間の候補集合、static／sweptへの切替、追加partner、membershipと再実行条件。
- v8の幅hint、Impulse前後の相対motion guard、床・著者鍋の通過防止条件。
- canonical接触順、soft法線／摩擦／積分／hard relaxation、warm倍率と摩擦spin。
- 最終fresh residual、0.25mm上限、最大32pass repair、失敗時の受理状態保持。
- 公開Solver選択、既定、数値Contract、W02〜W08保存形式。

Tick全体の候補unionへの変更は含めない。Sphereのexact normalとpair／wall種別に依存する質量・接線係数の既存再利用は維持し、COM gap、wall速度、dtとwarm Impulseの更新は各区間で行う。鍋のnormalをTick内で固定する近似は導入しない。

## 鍋の同一評価の共有

接触探索で計算したlocal Yとradialの`LengthRaw`を、直後のwarm Rowsのgap更新へ再利用する。保存したcandidate COMと現在COM、保存したposeと現在poseがそれぞれ完全一致する場合に限定し、gapは従来と同じ `BowlRadius-Radius-length` とする。

積分後のhard Rowsはfresh評価を行い、探索時の古いCOMを再利用しない。接触normalの正規化に使うRootとwall速度の計算式は従来のまま維持する。異なる時刻や動いたCOMに同じlengthを流用する近似ではない。

## 準備時間の内訳

`RiceGrainTimings`とProbeの`ProfilePhases`へ、保存されない次の診断を追加する。

| 項目 | 対象 |
| --- | --- |
| `CandidateCoverage` | `Preparation`内で行う候補coverageの準備・再検査とmotion guard |
| `ContactDiscovery` | `Preparation`内で行う持続接触の探索・証明判定・生成とcanonical順の準備 |
| `ContactRows` | `Preparation`内で行うgap／target／wall速度とwarm Impulseの準備 |

これらは既存`Preparation`に含まれる内訳であり、`Preparation`や`Total`へ再加算しない。`Preparation`にはTick開始準備・repair前準備なども含まれるため、三項目の和を準備全体と同一視しない。測定clockのFrequencyを使い、ProfilePhasesは受理Tickごとに平均・中央値・p95・最大を集計する。再試行費用を含む親の時間と、受理試行だけの値を混ぜて比較しない。共通Timing型には項目を持つが、SphereCcd以外の経路では三項目は0とする。

保存されない仕事量統計も追加する。

| 項目 | 意味 |
| --- | --- |
| `PairPreparationEntries` | 新しいBody組の準備slotを作成した回数。履歴clear後の再作成も数えるため、同一Tickのユニーク組数や現在countとは異なる |
| `SeparationProofReuses` | 現在相対COMによるMargin検査が成立し、分離証明を再利用した回数 |
| `PreparationCacheResets` | 履歴満杯により準備履歴をclearして現在候補を再mapした回数。通常のTick開始clearは数えない |
| `BowlGeometryReuses` | 同COM／同poseの探索sampleをwarm Rowsの鍋gap更新へ再利用した回数 |

統計は受理した最後のTick試行について公開し、拒否試行の仕事量を含む合計ではない。性能の親時間がTick再試行費用を含む点と区別する。SphereCcd以外の経路では四項目は0とする。

## 必要な確認

同じSphereCcd入力からのSave完全一致を主条件とし、短いCCD／Sphere fixture、warm保存・再開、拒否後の再試行、独立侵入oracleを変更範囲に絞って確認する。配列indexの変更、同じBody組の再登場、新partner生成後のslot更新を重点対象にする。

性能測定では同じ入力・runtime・設定の結果と三つの準備内訳を併記し、証明や探索の削減件数を時間短縮と混同しない。64Hzの15.625ms達成は実測で判断する。新GPU／Lab描画、NativeAOT、SDK、一般ECS、他CPU、長時間と全root Buildの認証へ拡張しない。
