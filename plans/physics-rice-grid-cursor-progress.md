# 球形米の候補prefix再利用

2026-10-11。[契約](../spec/physics-rice-grid-cursor-v1.md)／[前工程](physics-rice-ccd-work-progress.md)。SphereCcdの共有27Head rowで、同cellの後続Bodyが既に除外された`j<=i`をたどる費用を削減した。**候補生成単体は短縮、全Tickの短縮は未確認。64Hzは未達。** 数値結果・保存・品質上限を維持して採用する限定変更。

## 変更と仕事量

gridのcell内リンクとBody処理はともにID昇順である。同cellの現在Bodyで`j<=i`を除外して最初の`j>i`をrowへ保存すれば、後続Bodyは不要prefixを再走査しなくてよい。有効列の走査終端は保存せず、partner列を維持する。所有者は不変のgrid.Head、毎buildの最小IDが全27要素を初期化する。境界fallbackは従来のloopのまま。

追加配列・stamp・clear・build内割当は0。前工程の108,000byte／1,000Body payloadを再利用し、候補集合・順・Q16丸め、W08、幅・pass、0.25mm上限／最大32repairを変えない。

[固定Tick128の仕事量](../artifacts/physics-rice-grid-cursor/first-grid-work.json)は1,000Body／191cell。対象外prefixのリンク読取は52,723→12,276（約76.72%減）、有効ID列の列挙は両方51,723。これは最初の静的格子での解析値であり、cursorの読取／書込費用や全Tick平均を含まない。

## 限定実測

Windows x64／CoreCLR10.0.12／SDK10.0.401／Release／worker1。同processの二AssemblyLoadContextに旧HEAD197c2e9の受理製品と今回製品を読込み、同W08 Tick128の非空warm入力を使う。

| [候補生成512呼出](../artifacts/physics-rice-grid-cursor/grid-kernel-512.json) | 27Head共有 | prefix再利用 |
| --- | ---: | ---: |
| 経過時間平均ms／BuildPairs | 1.021240 | 0.940878 |
| 同thread CPU平均ms／BuildPairs | 1.007080 | 0.946045 |
| CPU合計ms | 515.625 | 484.375 |
| 候補組数 | 14,886 | 14,886 |

24warm後、16交互block×32呼出。固定COMのprivate BuildPairsを同じreflection引数配列で呼び、warm後と各block終端のtiming外で全候補tuple・順を比較した。全block一致、同native threadを維持。経過時間約7.87%、CPU合計約6.06%減。CPU zero block0、正deltaの観測GCD15.625msはaccountingの量子化であり、clock分解能や全Tick速度の証明にしない。CPU差31.25msは観測刻み二つ分なので参考値として扱う。

| [交互32Tick](../artifacts/physics-rice-grid-cursor/interleaved-32.json) | 27Head共有 | prefix再利用 |
| --- | ---: | ---: |
| 平均ms／Tick | 25.734 | 26.159 |
| 中央値ms | 22.654 | 23.688 |
| p95 ms | 41.984 | 44.346 |
| 最大ms | 54.561 | 60.297 |
| 15.625ms超 | 30/32 | 28/32 |
| 候補／CCD平均ms | 6.075 | 5.980 |

各版32warm後に入力へ戻し、測定順をTickごとに交替。全32Save・全整数統計・旧Tick160 golden `672e3808…d3895` が一致した。全体平均は約1.65%増で、全Tickの利益は確認できない。変更していないvelocity6.659→6.981ms、contact rows3.737→3.933msにも差があるため、悪化原因をcursorと断定しない。固定COMのkernel短縮と仕事量削減を限定採用の根拠とする。前工程の94.933msや別runの値を今回と直接比較しない。

## 必要な確認

- [cursor専用5case](../artifacts/physics-rice-grid-cursor/cursor-fixtures.json)：交互ID／負cellの候補50組、次buildの所有者交替、65,536組prefixと容量拒否、その後のreset、候補1組追加後の境界拒否。全candidate tuple／順・pairRevision・拒否が旧新版で一致。合成COMはkernel専用で、public位置上限外の境界配置を受理Sceneとはしない。
- [CCD12](../artifacts/physics-rice-grid-cursor/ccd-fixtures/ccd-fixtures.json)：床／鍋、Impulse後の新partner、共通運動、拒否保持・再試行を確認。
- [二回目32Tick](../artifacts/physics-rice-grid-cursor/second-toss-32/report.json)：Tick256→288、再実行16／Load32／negative・copy一致、米間最大0.248413mm／鍋床0.190277mm、旧golden `73bcfb59…0db53`。初回は交互32で確認し、同じProbe runを別に反復しない。
- Probe Build182.66秒／比較harness4.28秒／kernel2.95秒、警告0／error0。quiet96／cold128・摩擦kernel・一般World・Native／GPUは反復しない。
- Lab／Rendering／shaderを受理製品から再利用し、検証済み数値8fileをbyte一致で反映。W08 Tick288→292／旧既定256粒Tick0→4のCPU入口と、親summaryの21数値・契約field一致を確認した。新GPU録画は行わない。

```powershell
./eng/physics-rice-lab.ps1 -Grains 1000 -Solver ccd -Shape sphere -AutoToss -Product artifacts/physics-rice-lab/product-20261011-grid-cursor
```

[製品hash](../artifacts/physics-rice-grid-cursor/product.json)／[結果](../artifacts/physics-rice-grid-cursor/completion.json)と小原本、harnessを残す。再現W08 Tick128／256／288は旧原本を共有し、同一保存を重複保持しない。私有build cache・置換済み旧Lab製品・今回の重複保存160file／17,473,975bytes（約16.66MiB）を[cleanup](../artifacts/physics-rice-grid-cursor/cleanup.json)へ簡易記録して削除した。残す196Source／31製品／3入力／7harness計237fileのhashを整理前後に照合し、全一致を確認した。共有tools／packages／Renderingと他作業cacheは保持する。

次は持続接触の既知slotを直接更新し、`StorePersistent`の再hash検索を省く。pairはTick準備に既知slotがあるため、同じwitness／warm移譲条件を維持したまま使う。新規／不明slotは従来検索へ戻し、鍋／床のBody×feature slotもTick寿命へ寄せる。その後、探索済み相対COM差をdrift／分離証明へ共有する。いずれも今回未実装で、利益は新たな対象kernelの比較で判断する。局所時計／非競合Jobs・接触準備全体のTick一回化・host64Hz、GPU／Native／SDK／一般World・ECS／他CPU・長時間は残務。
