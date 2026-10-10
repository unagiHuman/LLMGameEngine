# 球形米の法線行縮小と準備融合

2026-10-11。[数値・保存契約](../spec/physics-rice-sphere-rows-v1.md)／[前工程](physics-rice-tick-preparation-progress.md)。SphereCcdの法線実行行から不要な角Jacobian／Responseを外し、積分後のgap準備と法線solve、摩擦clampとwarm保存を融合した。**数値結果を維持して準備・速度拘束を削減したが、64Hzは未達**。W08、候補・区間幅・反復数、0.25mm／32repairと旧既定を維持する。

## 実装

| 対象 | 変更 |
| --- | --- |
| 法線の配置 | SphereCcdだけ専用88byte行を使い、旧192byte行配列を確保しない。32,768slotでpayload3,407,872bytes／3.25MiB減。配列header・他scratchと総heapは含まない |
| 積分後の走査 | 現在COM／Poseから各gapとTargetを更新して直後にhard法線solve。全法線を終えてから摩擦clampと同rowのwarm保存を実行し、4走査を2走査へ |
| Targetとwarm | 2冪dtのpositive gapは割り切れる整数倍率へ。旧overflow領域は従来除算へ戻す。warm倍率0／1と接線Impulse両0の恒等演算を省く |
| 法線算術 | hard／positive gapのm=Oneだけ恒等積を除外。softの二つの丸めた積、normal norm、canonical順・差分Impulse適用順は維持 |

pair gapを二つのDotへ分割せず、鍋のhard gapもfresh計算する。法線と摩擦を接触ごとに交互実行する変更、近似したnormal／mass、pass減、局所時計・Jobsは含めない。二つの独立読取監査で全generic normal配列参照と融合の依存、丸め・overflowの条件を確認した。

## 同じ入力での比較

限定Windows x64／CoreCLR10.0.12／SDK10.0.401／Release／worker1。旧版はd1245a5の凍結Lab数値製品、新版は今回のproduct-v1。両Worldへ同じW08 Tick128の非空warm入力をLoadし、各32Tickを先に実行して同じ入力へ戻す。測定32Tickは同processの別AssemblyLoadContextで実行順をTickごとに交互にし、Save・Load・統計読取をStep測定外へ置いた。

| [交互比較の原本](../artifacts/physics-rice-sphere-rows/interleaved-32.json) | 旧Tick準備版 | 法線行縮小・融合 |
| --- | ---: | ---: |
| 平均ms/Tick | 62.857 | 54.396 |
| 中央値ms | 51.097 | 47.994 |
| p95 ms | 189.553 | 156.906 |
| 最大ms | 300.324 | 169.034 |
| 15.625ms超 | 32/32 | 32/32 |
| warm行準備平均ms | 11.160 | 8.576 |
| 速度拘束平均ms | 17.895 | 13.893 |
| 候補／CCD平均ms | 12.966 | 12.867 |
| Preparation全体平均ms | 32.926 | 29.313 |

今回の平均は約13.46%、中央値は約6.07%短縮。warm行準備は約23.16%、速度拘束は約22.37%減った。硬い準備の時間は従来どおりVelocity内。変更しなかった接触探索にも8.321→7.396msの差があり、時間のばらつき・JIT／cacheを含む一回の比較から改造単体の普遍倍率を断定しない。前工程の45.195msと今回54.396msは別runであり、直接の改善・悪化比較には使わない。

全32Tickの完全Saveが旧版と一致し、Tick160のSHAは `672e3808…d3895`。両版の平均は法線solve55,312.969、区間5.156、接触5,173.594、pair tests9,326.406、refresh4,642.438、repair3で同じ。candidate／warmの仕事量を減らした結果ではない。候補／CCD約12.87ms・速度約13.89ms、warm行準備約8.58msが残り、接触全体をTick一回にする完成形ではない。

## 必要な確認と入口

- CCD12、SphereCcd向けSphere7、旧SphereContacts向けSphere8の短fixtureを受理。床／鍋・摩擦spin・warm、候補追加、拒否保持／再試行を確認。
- 初回あおりは交互比較の全32Saveと旧goldenで確認し、同じ初回Probe32を再実行しない。
- [二回目32Tick](../artifacts/physics-rice-sphere-rows/second-toss-32/report.json)はTick256→288、serial再実行16／Load32／negative・copy一致。最大侵入は米間0.248413mm・鍋床0.190277mm、逃出0。旧SHA `73bcfb59…0db53` と一致。
- 二回目の単独Load runは平均29.204ms・中央値20.943ms・p9540.787ms、超過26/32。初回JITを含む単独条件で、交互比較や前工程の単独値と倍率を作らない。
- Probe Build94.18秒・警告0／error0、比較harness8.78秒・警告0／error0。成功済み休止96Tick／cold積上げ・一般World全suiteを反復しない。
- Lab C#／Rendering／shaderは受理製品を再利用し、Core／Physics／Probe8fileを検証済み製品とbyte一致で接続。W08 Tick288→292／旧既定Capsule256粒Tick0→4のCPU入口を確認し、新GPU実行は行わない。

```powershell
./eng/physics-rice-lab.ps1 -Grains 1000 -Solver ccd -Shape sphere -AutoToss -Product artifacts/physics-rice-lab/product-20261011-sphere-rows
```

[製品記録](../artifacts/physics-rice-sphere-rows/product.json)と[結果](../artifacts/physics-rice-sphere-rows/completion.json)に195Source／31製品、比較harness Sourceと小原本を残した。再現保存は旧W08 Tick128／256／288を共有し、今回の同一保存を重複して保持しない。195Source／31製品／保存3点のhashを整理前後で確認し、私有build・旧Lab製品・重複ログ／保存の141file／16,964,689bytes（約16.18MiB）を回収した。小さな[cleanup](../artifacts/physics-rice-sphere-rows/cleanup.json)を残し、共有tools／packages／Renderingと他作業cacheは維持する。

次の主対象は**相対候補・CCD guardの反復計算**と残るwarm／摩擦kernel。法線の配置変更だけで15.625msへ届くという結果ではない。GPU、NativeAOT、SDK、一般World／ECS、他CPU／Target、長時間・出荷と全root Buildは今回の受理範囲外。
