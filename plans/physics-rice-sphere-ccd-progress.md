# 球形米の相対予測・近傍CCD

2026-10-11。[v8契約](../spec/physics-rice-sphere-ccd-v8.md)／[前回v7](physics-rice-sphere-fast-progress.md)。全粒の絶対速度で細分化する条件を、接触近傍の相対運動と連続区間の分離証明へ置き換える明示 `SphereCcd` を追加した。孤立399cm/sの粒を加えても16粒の床pileは1区間のまま、pileの全Body保存bytesも一致する。**密集1,000粒の64Hzは未達で、この新経路の性能優位も受理しない**。fresh積上げ後の初回あおり32Tickは最終平均61.026ms、今回のv7対照は20.671msだった。入口の既定は維持する。

## 実装と条件

| 対象 | 実装 |
| --- | --- |
| 静的候補の維持 | 共通並進を除いた始点／予定終点の球包絡から、gridの未候補pairが接触skinへ入らないことを確認。Impulse後にも検査 |
| 予測候補 | 静的証明が使えなければ相対swept AABBへ移行。Body IDで安定整列し、membershipで重複を防ぎ、既存候補とunionを保持 |
| 近傍の細分化 | pairの相対線分の距離下界、床の線形軌跡、著者鍋の中心曲率・相対変換上界から、通過の恐れがある近傍だけが区間幅を要求 |
| 追加partner | Impulse後の候補増加を再検査。現在の一軸が準備reach外のpairはwarm検索前に不活性と証明できるため、coverageは保持して解き直しを省く。全軸内のpairは保守的に再実行 |
| 幅と終端 | 保存warmStepをhintとして使い、実guardで受理。最小1/32Tick、終端fresh侵入上限0.25mm・最大32repairを維持。repairのprevious COM／Axisは各pass直前の実位置から供給 |
| 保存・入口 | 明示enum5／W08、`ccd`＋`shape sphere`。元warm検査後の明示変換、Probe／Lab／wrapperへ接続。旧Sphere v7・W02〜W07・既定cached／Capsuleを維持 |

受理区間では全Bodyを同じclockで積分する。粒ごとの独立clock、Sphereの局所group積分／非競合Jobs、Tick一回の接触準備は今回追加していない。著者鍋の有限球面膜が対象で、厚いrim／外壁、任意回転入力や連続時間の侵入0.25mmを保証する一般CCDではない。相対候補と移動条件の整数丸め余裕・適用範囲はv8契約へ記録する。

## 比較と採否

限定Windows x64／CoreCLR10.0.12／SDK10.0.401／Release、1,000粒、worker1、profile有効。通常は128Tick warmup後の初回あおり32Tick。identity、Save／Load、独立全pair oracleは測定Stepの外。別processのwall timeに大きな変動があり、時間差をすべて実装変更の因果へ帰属しない。

| [原本](../artifacts/physics-rice-sphere-ccd/)・初回あおり | 平均ms/Tick | p95 ms | 最大ms | 予算15.625ms超 |
| --- | ---: | ---: | ---: | ---: |
| W06変換・初回CCD試行v1 | 251.623 | 933.363 | 1073.056 | 32/32 |
| W06変換・static coverage／縮小優先v2 | 81.344 | 139.804 | 184.538 | 32/32 |
| W06変換・saved幅hint／repair修正v3 | 33.315 | 47.930 | 154.305 | 31/32 |
| 同じW06の旧v7対照 | 47.707 | 97.030 | 205.753 | 32/32 |
| fresh CCD v5・追加pairの解き直しあり | 113.198 | 296.089 | 408.136 | 32/32 |
| fresh CCD最終v6・不活性pairの解き直し省略 | 61.026 | 110.129 | 175.444 | 32/32 |
| fresh旧v7対照・今回の同Source | 20.671 | 30.970 | 44.487 | 23/32 |

v1はmotion guardが幅縮小を要求する場合にも同幅を解き直していた。v2で縮小を優先し、安価な静的coverage証明を追加した。v3では前回受理幅のhintと、終端repairが古いCOMを参照する問題を修正した。旧v7との軌道は変更されるため数値一致を要求せず、旧mode自体のgolden一致を別に確認する。

最終v6とv5のfresh初回32Tickは最終Save SHA `672e3808…d3895` が完全一致。平均の実再実行は0.906→0、法線solve 59,997.656→55,312.969（約7.81%減）、manifold refresh 11,327.031→8,894.625（約21.48%減）、pair tests 16,011→13,578.594。区間5.156／終端repair3は同じで、予測候補追加自体は平均1.031回残る。数値を保つ計算削減は確認できたが、これだけで64Hzやv7より速いとはしない。

v7対照の平均区間は6.188、法線solve64,491.344。最終CCDは区間・solveを減らした一方、準備時間は平均32.003ms、速度16.953ms、位置2.881ms、幾何4.776msとなった。候補・連続区間guardと、各区間の接触準備費用が削減分を上回り得る。fresh v5の診断用固定JITは70.857msでSave一致、通常processの113.198msとは差があるが、JITだけで原因を説明できない。既定runtime設定は変えていない。今回v7の20.671msと前回44.115msの揺れも保持する。

## 必要な確認

| 対象 | 結果 |
| --- | --- |
| 最終CCD専用fixture | 12case passed。孤立高速粒／pile一致、Cell外接近、Impulse後新partner、終端repairと遠い粒、共通並進、床／鍋接近、曲率付きtoss、最小幅拒否、late位置拒否、warmStep16hint境界。受理suffixの保存一致と拒否後の同World再試行保持 |
| 最終Sphere fixture | 7case passed。pair／鍋／床一点、鍋／床の摩擦spinとCoulomb円、離床→再支持、warm late拒否。W06／W07／W08誤mode・元warm破損と明示変換、Root整数境界 |
| fresh128＋最終初回32 | Tick160受理、再実行16／Load32／negative・copy一致。米間0.246735mm、鍋床0.189209mm、逃出0 |
| v5からの休止96 | Tick160→256受理、平均16.033ms、超過32/96、米間0.248718mm・鍋床0.197601mm。最終v6は同初回Saveを再現しており、この無変更区間を重複実行しない |
| 最終二回目あおり32 | Tick256→288受理、再実行16／Load32／negative・copy一致、平均30.299ms、超過26/32、米間0.248413mm・鍋床0.190277mm、逃出0。実再実行1回を含む |
| 旧v7 golden | 同Sourceのfresh保存 `c2401a07…7648`、W06変換保存 `64543e7e…965b18` が旧値と一致。前回成功済みCapsule全検査を繰り返さない |
| Lab CPU入口 | 検証済みCore／Physics DLLとPDBを再利用し、W08 Tick288→292と旧既定256粒cold4Tickを受理。Build警告0／error0、既存Rendering6DLL／shaderを再利用。新GPU実行は含まない |

初回新partner fixtureは入力が実際のpartner追加を起こしていなかったため配置を修正した。Mode5の離床fixtureはskin内に残る支持0のspeculative rowを接触中と誤判定していた。gapと法線支持で離床を定義し、Coulomb cap0と再支持を確認した。数値条件・初速を緩めて通したものではなく、旧v7の期待は維持する。最初の失敗JSONを保持する。

## 使用と次工程

```powershell
./eng/physics-rice-lab.ps1 -Grains 1000 -Solver ccd -Shape sphere -AutoToss -Product artifacts/physics-rice-lab/product-20261011-061524-df79a3
```

新modeは比較用として明示選択し、普段の速度目的で既定へ昇格しない。次の主工程は**候補と接触準備をTick一回へ寄せ、substepは局所anchor／gap更新で進める構造**。密集部分の全Body反復を避ける局所group処理、同じ係数／行列の再利用と非競合Jobsはその後に接続する。区間上限・侵入誤差・摩擦を緩めて速度を達成したとはしない。

再現warm入力、Tick256／288保存、小原本、製品とSource hashを [product](../artifacts/physics-rice-sphere-ccd/product.json)／[completion](../artifacts/physics-rice-sphere-ccd/completion.json)へ残した。[cleanup](../artifacts/physics-rice-sphere-ccd/cleanup.json)の193file・39,175,664bytes（37.36MiB）を回収し、private build／途中製品・重複保存／ログと旧Lab製品を整理した。最終193Source／31製品／3保存のhashを確認済み。共有tools／NuGet／Rendering、他作業のcacheへ触れない。一般World／ECS／SDK、NativeAOT、GPU込みhost、他CPU／Target、長時間／全root Buildや正式出荷の認証ではない。
