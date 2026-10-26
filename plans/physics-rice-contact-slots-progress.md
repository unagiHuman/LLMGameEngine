# 球形米の接触スロット再利用

2026-10-11。[契約](../spec/physics-rice-contact-slots-v1.md)／[前工程](physics-rice-grid-cursor-progress.md)。SphereCcdのpairと鍋／床で、既に分かっている持続接触の格納先を使い、Store時の重複hash検索を削減した。**鍋／床の更新入口単体は約10.4%短縮。全Tickはほぼ横ばい、64Hz未達。** 候補や反復数、品質上限を緩めない限定変更。

## 実装

pairは既存Tick準備のfeature0接触slotをfresh witnessのAppendへ渡す。未知／新規は従来Storeへ戻し、同じ戻りslotを準備へ保存する。鍋／床はBody×feature0／2のslot表をconstructorで確保し、trial開始時に受理warm行からseedする。1,000粒で追加payload8,000byte、Tick中の追加割当0。既知slotでは表を書き戻さず、未知slotを作成した時だけ登録する。

working行はtrial中に移動しない。拒否後再試行、次Tick、Loadでは受理行から再seedする。pair準備履歴resetは壁slot表を消さない。既知slot経路と従来hash経路は同じ`UpdatePersistent`を使い、normal Dot・Parameter差・normal完全一致によるwarm引継ぎとenabled再有効化を従来どおり実行する。旧Solverは同じ更新式のhelper共通化だけで、専用slot経路へ入らない。

## 限定実測

Windows x64／CoreCLR10.0.12／SDK10.0.401／Release／worker1。旧HEAD3cc3d96の受理製品と今回の最終product-finalを同processの二AssemblyLoadContextへ読み込む。同W08 Tick128のwarm入力を使用する。

| [鍋／床の更新入口](../artifacts/physics-rice-contact-slots/store-kernel-final.json) | 従来Store | slot再利用 |
| --- | ---: | ---: |
| 経過時間合計ms | 313.420 | 280.693 |
| 平均ns／更新（反射費用込み） | 45.874 | 41.084 |
| 同thread CPU合計ms | 296.875 | 265.625 |
| 更新数／版 | 6,832,128 | 6,832,128 |

受理warm全5,273行のうち壁417行を元順で選ぶ。24warm後、16交互block×1,024巡。old `StorePersistent(value)`とnew `StoreSphereWall(value)`は同じstruct引数一つとint戻り値で、引数配列・boxed入力は事前確保する。新入口のslot表読取と未知判定を含む。経過時間約10.44%減。reflection呼出と戻り値boxingの費用を含むため、productionの純更新演算の絶対nsや接触準備全体の倍率にはしない。

warm後と各block終端で全working接触field・count・enabled全配列が一致し、同native threadを保持した。CPU差は31.25ms、正deltaの観測GCD15.625msの二刻み分で参考値。zero blockは旧2／新1。CPUの100ns格納単位を計時分解能や安定速度の証明にしない。

| [最終交互32Tick](../artifacts/physics-rice-contact-slots/interleaved-final-32.json) | 従来Store | slot再利用 |
| --- | ---: | ---: |
| 平均ms／Tick | 22.591 | 22.487 |
| 中央値ms | 19.538 | 19.884 |
| p95 ms | 37.357 | 38.125 |
| 最大ms | 51.411 | 49.342 |
| 15.625ms超 | 30/32 | 30/32 |
| 接触探索平均ms | 2.965 | 2.874 |

各版32warm後に入力へ戻し、順をTickごとに交替。全32Save・全整数統計・旧Tick160 golden `672e3808…d3895` が一致した。接触探索約3.05%減、全体平均約0.46%減の観測だが中央値／p95は微増で、全体の安定した短縮は確認しない。前工程の25〜26msや別runと直接比較せず、64Hz達成としない。

初期版は既知壁slotを更新する際にも同slotを表へ書き戻していた。[初期単体](../artifacts/physics-rice-contact-slots/store-kernel.json)は経過時間ほぼ同じ（約0.28%減）、粗いCPU計時も不安定。[初期交互32](../artifacts/physics-rice-contact-slots/interleaved-32.json)は23.983→23.997ms。最終版でその書戻しを省き、最終単体のblockを約6msから約20msへ伸ばしてaccountingの粗さを抑えた。測定巡回数も異なるので、初期と最終の絶対時間は直接比較しない。変更後の最終binaryだけで必要な確認をやり直し、旧suiteや長いrunは追加しなかった。

## 確認と製品

- 最終kernel内の10fixtureでwarm閾値／normal変更／parameter差／disabled再有効化、既存壁seed、未知床／鍋作成→再更新、Beginによるreset／再seedを旧経路と比較。これはworking Storeのprivate fixtureで、一般Sceneや容量満了の実runとはしない。
- [最終CCD12](../artifacts/physics-rice-contact-slots/ccd-fixtures-final/ccd-fixtures.json)で床／鍋、Impulse後新partner、相対運動、拒否保持／再試行を確認。
- [二回目あおり32](../artifacts/physics-rice-contact-slots/second-toss-final-32/report.json)はTick256→288、再実行16／Load32／negative・copy一致。米間最大0.248413mm／鍋床0.190277mm、逃出0、旧golden `73bcfb59…0db53`。初回は最終交互32へ集約。
- 最終Probe Build24.67秒、比較harness2.87秒／最終store harness3.75秒、警告0／error0。[build記録](../artifacts/physics-rice-contact-slots/build.json)に初期Buildも残す。quiet96／cold128・摩擦kernel・一般World・Native／GPUを反復しない。
- Lab／Rendering／shaderを受理製品から再利用し、最終数値8fileをbyte一致で反映。[最終Lab比較](../artifacts/physics-rice-contact-slots/lab-comparison-final.json)はW08 Tick292／旧既定256粒Tick4、親summaryの21field一致。新GPU録画は行わない。

```powershell
./eng/physics-rice-lab.ps1 -Grains 1000 -Solver ccd -Shape sphere -AutoToss -Product artifacts/physics-rice-lab/product-20261011-contact-slots
```

[製品](../artifacts/physics-rice-contact-slots/product.json)／[結果](../artifacts/physics-rice-contact-slots/completion.json)へ196Source／31製品、旧W08入力3点と比較harness6fileを記録した。今回の私有cache・置換済み旧Lab製品・同一保存178file／20,987,979bytes（約20.02MiB）を[cleanup](../artifacts/physics-rice-contact-slots/cleanup.json)へ簡易記録して削除し、残す236fileのhashを前後照合して全一致を確認した。共有tools／packages／Renderingと他作業を保持する。

次は接触探索の相対COM差をdrift／分離証明／Sphere witnessへ共有する。既存式とQ16丸め、counterを保ったまま重複読取・減算を減らし、利益は対象比較で判断する。法線／摩擦・gap計算と接触準備全体、局所時計／Jobs・host64Hz、GPU／Native／SDK／一般World・ECS／他CPU・長時間は残務。
