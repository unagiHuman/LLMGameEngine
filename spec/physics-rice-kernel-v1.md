# 球形米の投影kernelとJIT境界

2026-10-12。[結果・条件・原本](../plans/physics-rice-kernel-progress.md)。明示SphereCcd／SphereAdaptiveのsweep距離下限で、元と同じclosest-point parameterを限定整数式で計算する。既存のQ16最近接偶数丸め・checked部分更新順、候補とsolveの順、warm、W08／W09保存、侵入0.25mm・32repair・反復を維持する。

## 範囲限定投影

各成分`|delta|<=2^24`、`|move|<=2^16`を、例外を起こさないunsigned modular range判定で確かめる。この範囲は`move²`の和が`3*2^32`以下、`|dot(delta,move)|<=3*2^40`、`|-dot*S|<=3*2^56<2^58`なので、元のInt128積・左結合和・負号・符号付き除算の全中間値をInt64に保持できる。範囲の境界を含み、Int64両端と範囲外は元のunchecked Int128式へ戻す。Abs(long.MinValue)で新しい拒否点を作らない。

move²が0なら元と同じLengthFloor(delta)だけを先に評価する。正のsquareではdot>=0でparameter0、dot<=-squareでparameterSを除算前に確定する。残りの`-square<dot<0`だけが`-dot*S/square`を必要とし、ゼロ方向の除算後の値は既に[0,S)にある。元のtoward-zero除算→[0,S]clampと同じ結果で、端点ではInt64除算も不要になる。

parameter確定後は元の`move*F(t)`→`delta+move`→LengthFloor→LengthCeilingを共通の同じexpressionで実行する。元のQ16丸め、checked積・成分加算・signed平方・unsigned平方和の拒否順を維持する。fallbackではInt128の範囲外wrapも既存契約として維持し、数学的に広いBigIntegerの値へ勝手に置換しない。

旧private`SphereSweepDistanceLower(delta,move)`の名前・2引数を維持し、Wide参照・bounded predicate／parameterを別private helperへ分ける。追加cache・配列・保存項・公開workは無く、既存のAdaptive42／Coverage17／Geometry7項の論理量は同じ。

## JIT境界

StepPersistent、BeginPersistentContacts、PublishPersistentContacts、PrepareDenseAdaptivePairs、BuildSphereSweepsCore、BuildAdaptiveCoverageTreeの6methodにMethodImplOptions.AggressiveOptimizationを付け、通常CoreCLRでこれらのbodyを最初から最適化tierへ送る。数値式・制御の意味は変えず、Tick途中の大きいtier移行を避ける目的である。初回コンパイル費を消す変更ではなく、child calleeやframeworkのJITまで除去しない。指定methodはdynamic PGOや初期化済みclassに依存するtier最適化を使えなくなり得るため、code生成・memory・cold費とwarm済み時間を実測する。最初の呼出しとwarm済み窓を区別する。

プロセス全体のTieredCompilation／PGO／GC／affinityは通常設定を維持する。DOTNET_TieredCompilation=0のABBAと最終の比較は別の診断条件で、source最適化と混ぜない。固定ILのReadyToRunはCoreCLRでの別画像の試行であり、NativeAOT実行とは区別する。

## 確認入口

RiceProbeへ`--solver adaptive --shape sphere --ticks 1 --projection-fixtures --output <new-directory>`を渡す。load、別fixture、CCD diagnosticsとの併用を拒否する。旧Int128参照、独立BigIntegerのparameter・RNE・checked距離／整数sqrtで149caseを照合し、guard境界、符号、端点clamp、half tie、積・点加算・距離評価の拒否を確認する。

全Worldは固定製品のwarm32→元入力へ再Load→measured32で全Save byte・29整数統計と公開workを比較し、各自Replay32／途中Load16suffix・品質と新規160Tickの再開／拒否保持を確認する。比較・oracle・reflection・SaveはStep時計外。short窓のmeanだけで64Hz合格とせず、15.625ms超過数・p95・最大も記録する。

通常採用しない接線zero算術は[独立patch](../prototypes/physics-rice-kernel-candidates/README.md)へ残し、元の112B接線を維持する。Linux x64／SDK10.0.401／CoreCLR10.0.12／worker1の限定CPU確認で、AOT互換解析の有効維持をNativeAOT／Windows描画／GPU／SDK／他CPU・worker／長期64Hzの認証へ広げない。
