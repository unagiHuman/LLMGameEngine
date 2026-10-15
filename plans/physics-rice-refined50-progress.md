# 50Hz Refined solver の収束・区間判定試行

2026-10-15 JST。ユーザー指定の順序で、収束確認、補正係数／走査順、拒否軌道の十分条件を個別に比較した。試験前の[契約](../spec/physics-rice-refined50-v1.md)、[再現・集計](../prototypes/physics-rice-refined50/README.md)を参照。

## 数値契約と最終候補

旧軌道を維持する `Compatible` を既定とし、別軌道を許す明示 `Refined` を追加する。Refined は Adaptive／Sphere／50Hz／TickAligned50 のみ、識別は新W12。旧W02〜W11はCompatibleのまま読み書きする。固定刻み、鍋のauthor key、production 0.25mm／独立oracle 0.2501mm、escape 0、checked整数、補正最大32passを維持する。

候補gain100は投げ動作中だけ補正係数を1.5→1.0にし、既存の1／2／4／8／16／32passの品質確認へ10／12／14等を加える。各passの走査順は従来通り。新旧間のSave・仕事量差は許すが、各版自身の全Save／公開workのReplay25・Load13は厳密一致を要求する。非Tossの補正は従来通り。

## 比較結果

独立process ABBA、1,000粒、同じbody／warm、25Tick warm後に入力を再Load、25Tick計測、同じcompiled consumer／Core、計時scope OFF。各入力50測定標本。表の率を異cohort間で加算しない。

|候補|対照|first平均変化|second平均変化|指定ピーク平均変化 first／second|判断|
|---|---|---:|---:|---:|---|
|checks|Compatible|+18.05%|+7.35%|+39.83%／+27.53%|fresh Tick2で角速度上限拒否、見送り|
|checks-toss|Compatible|+6.04%|−27.88%|+24.63%／+1.20%|適用域を限定した比較親|
|gain100|checks-toss|−16.44%|−20.57%|−19.17%／−41.33%|次段の親|
|gain125|checks-toss|+6.97%|+26.13%|+9.55%／−1.13%|見送り|
|alternating|gain100|+22.99%|+10.24%|+73.24%／−2.69%|見送り|
|gain100-direct|Compatible|−10.78%|−15.61%|−11.33%／−24.96%|合成版を旧方式へ直接比較|
|guard-proof|gain100|−13.80%|+29.36%|−2.92%／+9.15%|retry不変、見送り|

直接比較の平均は25.726→22.952ms／24.253→20.468ms。新側p95は42.206／35.938ms、最大147.547／42.783ms、20ms超過24/50＋18/50、合計42/100Tick。安定50Hz未達。平均repair passは1.92→1.72／2.64→1.64。別cohortのthread CPU平均は−22.51%／−28.09%、指定ピーク−27.56%／−27.40%。CPU consumerの時計を一次のwall標本へ混ぜない。

## 拒否軌道の診断

観測版は最初のpost-impulse拒否だけを固定列へ出力し、元のSaveと全公開workが一致することを確認した。時計は観測費込みなので速度の根拠にしない。Unique拒否はCompatibleがpair10／鍋12、Refinedがpair10／鍋10、床0。

pair20件はすべて現在接触の準備済み。粒ごとの丸めを含めた実端点でも全件が許容深度を超える。単純な余裕削減では救えず、pair guardを維持する。

鍋はRefinedの4件でclosed-ball軌道全体をquartic Bernstein十分条件で証明できた。これは最初のbodyだけの結果で、trial全体の成功やretry減を意味しない。候補は旧predicateの最後の拒否だけへ追加し、Refined／Toss／単一key／bounded domain、256rawの丸め余裕、checked Int128を用いた。独立BigIntegerの直接幾何→Newton補間137条件／1,918評価、fallback26／実4記録、fresh200、実Step品質／自己再開は合格。しかしretry13→13／7→7、substeps40→40／33→33、全Save／公開workが親と同一で、実際の不要分割を削減できなかった。全体時間もsecond悪化のため見送り。該当candidate-b-second processのcgroup throttle51.252msを保持し、差全体をproof演算へ因果帰属しない。

最終採用はgain100。通常API／CLI／物理／fixture等236入力が計測済み凍結sourceと全byte一致し、私有seed入口だけを除外した。最終通常sourceから数値patchを逆適用してapi-onlyを復元し、元237入力のhashも一致した。guard helperは通常sourceへ入れていない。

## 確認範囲

各候補はtargeted全Tickの499,500球間＋鍋／床oracleと自己Replay／Loadを確認した。checksのfresh拒否原本を残し、同じDLLのCompatible fresh200Tickは合格。他の第2段階候補はfresh200Tickを合格。gain100は自分で作ったfresh first／second seedから2回のTossの自己Replay／Loadも合格した。API／codecは8／50旧codec／45新codec／26不正入力／28Replay／実late拒否1を確認した。旧codec確認は現DLL内の一致であり、別の旧binaryとの全数値比較とは区別する。旧50Hz targetedの別binary Save／workは直接比較のCompatibleで厳密一致した。

一次ABBA56＋別CPU8＋観測4＋自作seed2＝70report、3,500行／140gzipを全Save hash・品質で再確認した。記録済み54比較は全Save bytesと公開29／42／17／7値を再照合し、GCは0。10成功Buildは警告0／error0、PhysicsのAOT解析は有効。独立レビューは通常236入力、実製品14manifest、全cohort集計と70report品質、直接／CPUの全Saveと旧参照、86commandの実DLL hashを確認した。

Linux managed CPU限定。LabのBuildとheadlessチェックを実施、可視UI／GPU／Windows／他ISA／長期安定性は未確認。SDK／cache／DLL／測定原本はコミットしない。失敗候補も再生成できるスクリプトを保持する。
