# 球形米の格子候補共有

2026-10-11。[候補生成の契約](../spec/physics-rice-ccd-work-v1.md)／[前工程](physics-rice-sphere-rows-progress.md)。SphereCcdの静的候補生成で、同じ格子cellにいるBodyが27近傍のHeadを共有する。**候補生成単体の費用を削減し、候補順と数値結果を維持した。64Hzは未達。** 初めに試したCCD算術・同clock geometry・対称membershipは全Tickの利益を確認できず、通常実装へ残さなかった。

## 採用した変更

`grid.Build`はBody ID降順に挿入し、各cellのHeadは最小IDになる。候補生成はID昇順なので、そのBodyが27近傍を現在buildのrowへ保存し、同じcellの後続Bodyが読む。stampやTickごとのclearは不要。近傍のdz→dy→dx順、各Headからのj順、Q16距離判定、候補appendと上限は従来どおり。cell境界では従来の逐次Head lookupへ戻し、拒否の順を保持する。

SphereCcdだけにconstructorで`Count*27`個のintを確保する。1,000粒でpayload108,000byte（約105.47KiB）。候補生成中の割当は増やさない。旧Solver・W08・warm／摩擦・幅／pass、fresh侵入0.25mmと最大32repairを維持する。

[比較入力の最初の格子](../artifacts/physics-rice-ccd-work/first-grid-work.json)は1,000粒／191cell。Head lookupは27,000回から6,157回へ減る。これはその固定配置の仕事量であり、全Tickの平均call数や速度倍率ではない。

## 採否の比較

限定Windows x64／CoreCLR10.0.12／SDK10.0.401／Release／worker1。旧版はe8a3112の凍結数値製品、最終版は今回のgrid-only product-v3。W08 Tick128の同じ非空warm入力を使用する。

| [候補生成単体](../artifacts/physics-rice-ccd-work/grid-kernel-512.json) | 旧版 | cell共有 |
| --- | ---: | ---: |
| 経過時間平均ms／BuildPairs | 1.164 | 1.047 |
| スレッドCPU平均ms／BuildPairs | 1.190 | 0.946 |
| CPU合計ms／512呼出 | 609.375 | 484.375 |
| 候補組数 | 14,886 | 14,886 |

同processの二AssemblyLoadContextで24warm後、16交互block×32呼出。accepted COMを固定し、同じreflection呼出と引数配列を使う。全blockの候補count・全tupleの順が一致。経過時間は約10.01%、CPU合計は約20.51%短縮した。CPUは同じnative threadのGetThreadTimesで測り、zero block0、観測した正deltaのGCDは15.625ms。100nsは格納単位で、clockの分解能とはしない。単体の結果を移動中の全Tickや64Hzへ拡張しない。

| [最終版の交互32Tick](../artifacts/physics-rice-ccd-work/interleaved-final-32.json) | 旧版 | cell共有 |
| --- | ---: | ---: |
| 平均ms／Tick | 109.541 | 94.933 |
| 中央値ms | 39.027 | 34.165 |
| p95 ms | 327.466 | 277.416 |
| 最大ms | 461.489 | 289.317 |
| 15.625ms超 | 32/32 | 32/32 |
| 候補／CCD平均ms | 21.834 | 18.830 |

各版32warm後に入力へ戻し、測定順をTickごとに交互にする。全32TickのSaveと全整数統計が一致し、Tick160の旧golden `672e3808…d3895` を保持した。今回の全体平均は約13.34%短縮の観測だが、変更していない速度拘束にも31.190→25.034msの差があり、すべてを今回の変更の効果にしない。後述の別runでは旧版の平均自体が59→182msへ動いている。前工程の54.396msや今回の別runと直接比較せず、固定COMの単体比較を採用根拠とする。

## 見送った試案

- component範囲を証明したInt64 sweep距離・端点clampとmove square再利用。
- 同clock／toss startの鍋start geometryのlazy共有（32,000byte／1,000Body）。
- 対称membershipから既知sweep候補をY/Z前で省略。

[最初の二者比較](../artifacts/physics-rice-ccd-work/interleaved-32.json)は旧59.053→試案60.121ms、候補／CCD13.282→13.033ms。[grid追加の三者比較](../artifacts/physics-rice-ccd-work/interleaved-grid-32.json)は旧182.288／試案181.320／追加181.566ms。全Save・goldenは一致したが、初めの三変更の利益は確認できなかった。余計なscratchとbranchを通常実装へ残さず、[試案Source](../artifacts/physics-rice-ccd-work/prototype-source)と小原本だけ保持する。旧式との1,043入力一致・overflow6も試案の記録であり、最終製品へ新しいCCD kernelを追加したという認証ではない。

## 必要な確認と整理

- 最終製品の既存CCD12fixtureで床／鍋、Impulse後新partner、共通移動、拒否保持／再試行を確認。
- 初回あおりは最終交互32Tickで確認し、同じ初回Probe32を別途反復しない。
- [二回目あおり32Tick](../artifacts/physics-rice-ccd-work/second-toss-final-32/report.json)はTick256→288、serial再実行16／Load32／negative・copy一致。米間最大0.248413mm、鍋床0.190277mm、旧golden `73bcfb59…0db53` を保持。
- 初期試案でSphereCcd向けSphere7を実行した。最終版の接触・摩擦kernelは親版と同一Sourceで、変更した候補生成は最終CCDと全Tick一致へ絞って確認。成功済みquiet96／cold128・一般World全suite・Native／GPUを繰り返さない。
- 最終Probe Build117.41秒・比較harness3.21秒・kernel harness8.21秒、いずれも警告0／error0。初期試案とgrid追加を含むBuild記録を小JSONへ残す。
- Lab／Rendering／shaderは受理製品を再利用し、検証済みCore／Physics／Probe8fileをbyte一致で接続した。W08 Tick288→292と旧既定256粒Tick0→4のCPU入口を確認し、主な数値summary fieldも親製品と一致した。

```powershell
./eng/physics-rice-lab.ps1 -Grains 1000 -Solver ccd -Shape sphere -AutoToss -Product artifacts/physics-rice-lab/product-20261011-ccd-work
```

[製品記録](../artifacts/physics-rice-ccd-work/product.json)／[結果](../artifacts/physics-rice-ccd-work/completion.json)へ最終196Source／31製品・比較harnessのhashを記録した。再現保存は旧W08 Tick128／256／288を共有し、今回の同一保存を重複して残さない。残す240fileのhashを整理前後に確認し、今回の私有build・旧Lab製品・重複保存210file／24,931,422bytes（約23.78MiB）を回収した。小さな[cleanup](../artifacts/physics-rice-ccd-work/cleanup.json)へ記録し、共有tools／packages／Renderingと他作業cacheは維持する。

次の対象は、同cellの後続Bodyで再び走査している`j<=i`の列と、残る接触／warm準備・速度拘束の仕事量。単純なCCD算術の軽量化だけで全Tickを大きく削れないことが今回の結果。局所group／Jobs、接触準備全体のTick一回化、host64Hz、GPU／Native／SDK／一般World・ECS／他CPU／長時間・出荷は今回の完成範囲外。
