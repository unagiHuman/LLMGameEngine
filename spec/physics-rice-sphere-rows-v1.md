# 球形米の法線行配置と準備融合 v1

2026-10-11。[Sphere予測／CCD v8](physics-rice-sphere-ccd-v8.md)と[Tick準備再利用](physics-rice-tick-preparation-v1.md)に続く、SphereCcd限定の実行用データと走査の整理。数値結果の完全一致を条件とし、Solver選択・数値Contract・W08保存形式を変えない。性能測定は[進捗](../plans/physics-rice-sphere-rows-progress.md)へ記録し、この契約だけで速度改善や64Hz達成を受理しない。

## 法線行の所有

Sphere法線ImpulseはCOMを通るため、実行用の法線行に角Jacobianと角Responseを置かない。`GrainSphereNormalRow`はBody A/B、Direction、WallVelocity、TargetRaw、ImpulseRaw、InverseMassRaw、Preparedだけを持つ。

SphereCcdのconstructorは最大32,768行を確保し、旧`normalVelocity`配列を空にする。他Solverは従来の配列と処理を使う。接線行・contact planeは既存配列を使い、Sphereの摩擦とspinを残す。新しい法線行はscratchであり、保存authorityへ追加しない。

現Windows x64配置の行payloadは192byteから88byteへ減る。差は `104*32768=3,407,872byte`、3.25MiB／World。配列header、接線行、接触履歴、その他scratchを含む総heapや実メモリ測定ではない。

係数はexact Directionとpair／wall種別が同じ場合だけ再利用する。Body A/B、gap、wall速度、dtとwarm Impulseは現在区間の値へ更新する。normal変更時は法線係数と接線準備を無効化する。

## 数値演算

法線の質量分母は従来の `F(pair?2*S:S)*Dot(Direction,Direction)` を維持する。丸めたnormal normをSに置き換えず、その分母から得たInverseMassを保存する。

soft solveは `old + mass*inverseMass*correction - (One-mass)*old` の積と丸め順を維持する。積を一つにまとめたり、有効質量を近似したりしない。

hard solveとpositive-gap solveはm=Oneなので、Oneとの積とZeroの減算を省き `old + inverseMass*correction` を使う。Impulseの0〜512*S clampとcanonical接触順は同じ。

warm倍率が0ならImpulseを0、倍率がOneなら保存Impulseを直接使う。それ以外は従来のQ16積を使う。normal clampとgapによる接線有効条件は残す。両接線Impulseが0の摩擦clampは省く。

positive gapのTargetは、dtが正の2の冪でS以下なら `speedScale=S/dt.Raw` を区間ごとに求める。Sを割り切るため、`-gap*speedScale` は従来のnearest-even除算と同じ整数結果になる。

`gap<=long.MaxValue/S` の場合だけこの短縮式を使う。元の `gap*S` がoverflowする範囲、またはdtが条件外なら従来の `-F(gap)/dt` へ戻し、元のchecked算術・拒否を維持する。gap Targetの短縮はpositive gapに限定する。

pair gapはDotを一回だけ評価する従来式を使う。位置差とsupportを二つの丸めたDotへ分割しない。鍋のwarm gap共有も同COM／同Poseだけで、積分後のhard gapはfresh評価する。

## hard準備と保存の融合

積分後は各rowのgap／wall速度／Targetを更新して、直後にそのrowのhard法線solveを行う。Sphere法線solveは速度だけを変更し、COM・Pose・Normalを変更せず、他rowのTargetを読まないため、準備全行→法線全行と同じ依存順になる。

全hard法線solveを終えてから摩擦clampをcanonical順に行う。法線と摩擦をrowごとに交互実行しない。接線速度の追加solveは行わず、従来のbias relaxation後のCoulomb支持を維持する。

各摩擦clampと必要な差分Impulse適用の後、同じrowのImpulseをworking contactへ保存する。後続clampはその保存Impulseを読まないため、別のFinish全行走査を省ける。`workingPersistentStepRaw=dt.Raw` は全row後に一回だけ更新する。

accepted Bodies・warm・clockへの公開は従来どおり最終検査後に行う。融合途中の例外でaccepted状態を更新しない。Tick再試行はaccepted状態からworking contactsを再構成する。

## 維持する境界

- static／swept候補、候補追加とprediction replay、相対運動CCD、区間幅の選択。
- 候補65,536組、持続接触32,768行、0.25mm侵入上限、最大32passの終端repair。
- fresh residual、床／著者鍋の通過防止条件、摩擦spin、warm保存とcanonical順。
- SphereContacts、PersistentContacts、LocalContacts、CachedContacts、Legacyの既存実装。
- W02〜W08、公開mode選択と既定、保存・再開のauthority。

局所時計、Jobs、候補集合固定、接触方向の固定近似、pass削減や誤差上限の緩和を含めない。`StepJobs`のLocalContacts限定も維持する。

## 必要な短い確認

既存のCCD fixtureでcold／warm、候補追加、床／鍋、摩擦spin、拒否後の同World再実行を確認する。同一warm入力の短いあおりについて、測定外の各Tick Saveを旧製品と完全比較し、保存・Load再開、独立侵入oracleを変更範囲に絞って確認する。

速度は同じ入力・runtime・設定・実行順の比較で判断し、PreparationのContactRowsとVelocityの範囲を明示する。hard準備はVelocity内のままで、走査削減件数や配列payload差を時間短縮の証明にしない。計測完了前に改善率や15.625ms達成を断定しない。

他modeは狭い既存入口を確認する。無変更suiteの全反復、新GPU描画、NativeAOT、SDK、一般World／ECS、他CPU／Target、長時間・出荷と全root Buildの認証へ拡張しない。
