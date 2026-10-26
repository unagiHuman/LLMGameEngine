# 球形米の50Hz固定更新（2026-10-15 JST）

後続の鍋動作の50Hz authorと余分な分割への対応は[整数Tickの鍋動作](physics-rice-aligned50-progress.md)へ。この文書は旧Continuous/W10を追加した時点の記録。

**SphereAdaptive／Sphereの新規Lab・通常Probeを名目0.02秒の固定更新へ変更した。** 内部の適応分割と品質条件は維持する。実際の50Hz測定は平均19.628／19.838msで20ms内だが、34/100Tickが超過し、安定50Hzは未達。[契約](../spec/physics-rice-fixed50-v1.md)／[CPU入口](../tests/Engine.Physics.RiceFixedStep.Probe/README.md)／[再現と集計](../prototypes/physics-rice-fixed50/README.md)。親は`4489fbfd44157d01537277a013d594e55b546bdc`。

## 動作と互換性

- `new RiceGrainWorld(1000, RiceSolverMode.SphereAdaptive, RiceCollisionShape.Sphere, 50)`が明示50Hz API。`FixedTicksPerSecond`／`FixedDeltaSeconds`を公開する。従来constructorは64Hzのまま。50HzはAdaptive／Sphere限定で、他solverや不正rateは拒否する。一般RigidWorldや他ゲームのclockは変更していない。
- `-Solver adaptive -Shape sphere`の新規Labと通常Probeは50Hz既定。`-FixedHz 64`／`--fixed-hz 64`で旧rateを選べる。外側accumulatorはworldのrateで進み、描画frameの経過時間を積分dtにしない。Pause／Resetと最大8catch-upを維持し、Resetは現在のmode／shape／rateを保持する。
- Q16では0.02秒を厳密に表せない。絶対境界`RNE((Tick*65536+clock)/50)`の差を使い、内部raw幅は1310／1311などになるが、外側の論理間隔は一定1/50秒。任意の区間分割の総和が同じで、50Tickで65536raw＝1秒となり累積時間誤差を生じない。これは可変frame dtではない。
- 鍋Tossは25Tick＝0.5秒、8区間のkeyframeは25/8Tickごと。区間端でclipし、guardはdtから幅を逆算せず実clock幅・実端点差と保守的回転時間を使う。線速度／角速度と自動開始2／4秒（100／200Tick）を維持した。
- 新`RICEW10`は52byte prefixにrate50、solver／shape、warm dtを記録する。保存Tickが量子化位相を決め、Load後も再現する。旧W02〜W09は64Hzと従来layout／bytesを保持。Load時にsolver指定がなければ保存mode／rateを尊重し、矛盾する明示rateは拒否する。旧64Hz保存を黙って50Hzへ読み替えない。
- Unityと揃えたのは固定更新の名目間隔。PhysX、UnityのmaximumDeltaTime既定値、描画補間や負荷特性の同等性は主張しない。

## 検証

SDK10.0.401／.NET10.0.12、Debian13 managed CPU、Xeon8573C／AVX2、cgroup4CPU。Build・engine実行を直列にした。227 C#／8設定、計235入力をprivate snapshotへ凍結し、runtime／focused／Labを警告0・error0でBuild。3製品のPhysics DLLは同一SHA。LabのRendering依存はCloud setupの既存DLLを再利用し、GPUは実行していない。

- BigIntegerの独立RNE参照で時計15,106case（50Tickの1秒・分割総和・tie・大clock）、独立鍋pose／速度1,607case、codec／不正入力16case、warmからの28Tick Replay、2Tick成功後に新50Hz経路で`RICE_POSITION`となるlate拒否1caseが合格。拒否ではSave・全粒・Bowl・統計・timing・公開work・診断を保持した。
- accumulatorはtimestamp周波数1003で描画30／60／144Hzを各10秒進め、全て物理500Tick・時間破棄0。catch-up8、Pause／Resume、Resetの計6caseも合格。
- fresh1,000粒を50Hzで200Tick／64Hzで256Tick、各4秒進めた。全Tickの独立499,500球間＋鍋／床oracleが0.2501mm以内、escape0。50Hz最大は球間0.248689mm／鍋0.233208mm／床0。2秒直前と4秒直前を入力保存した。fresh64Hzの両保存SHAは前工程の元W09と完全一致する。
- Labの新規既定50Hz、明示64Hz、W10読込、矛盾rate拒否をheadlessで確認。通常Probeの50Hz既定＋matched配置も4TickのReplay／Loadが一致した。
- 下記8速度report＋旧W09互換2report、計10reportで自己Replay全窓／中間Load suffixが合格。同rate反復4組＋旧64Hz原本2組のwarm／measured全保存gzipを直接照合し、全Save bytes／29統計・公開work42／17／7が一致した。584行・20gzipを独立レビューでも照合した。異rate間の保存・仕事量一致は要求していない。

## 実際の50Hz処理時間

同じ凍結製品、2秒／4秒時点の各入力、独立processで64a→50a→50b→64b。各rateで半秒warm（25／32Tick）→元保存を再Load→半秒測定。相対Tick0でTossする。`CollectTimings=false`、直接型付きStep外時計のみを一次時間とし、保存・gzip・oracle・再開照合は時計外。50Hz各窓は2process×25＝50標本。

| ms／Tick | 50Hz first | 50Hz second |
| --- | ---: | ---: |
| mean | 19.627605 | 19.837666 |
| median | 17.685023 | 17.015579 |
| p95 | 32.687140 | 35.002833 |
| max | 37.155363 | 50.547174 |
| 20ms超過 | 17/50 | 17/50 |
| 平均の20ms余裕 | 0.372395 | 0.162334 |

平均では20ms内だが、34/100Tick超過。物理Stepだけの壁時計平均を1秒へ換算すると981.38／991.88msで、他処理の余裕がほぼない。この値は描画を含む実ゲームFPSやOSのCPU使用率ではない。今回の短窓で安定50Hz達成とはしない。

同じ工程の64Hzはmean14.941115／15.145817ms、p9534.670883／26.709469ms、15.625ms超過18/64／25/64。異rateで軌跡・分割数が変わるため、同仕事量の速度改善率を求めない。50Hzの受理Substepsは2.52／2.52回/Tick、64Hzは1.375／1.53125。50Hzでは一度の時間が長く、keyframe clip・運動guardの分割と接触解決が増えた。非dyadic dtは既存のpower-of-two限定normal／support高速路も一般算術へfallbackするため、予算だけを20msへ広げた前回答の数値とは異なる。

全10reportの測定GC0、cgroup throttling増分0。50Hzの割当平均440.32／422.4bytes/Tick、64Hz292／284bytes。global PGO／GC／affinity、production侵入0.25mm／oracle0.2501mm・repair32・escape0を維持した。

## 保存と残る範囲

原本はignored `artifacts/physics-rice-fixed50-cloud-20261015/`、凍結source／製品は`/workspace/.cache/llmge-rice-fixed50-20261015/v1/`。source／製品hashと[集計JSON](../prototypes/physics-rice-fixed50/results.json)、実行driverを保存する。SDK／cache／DLL／測定原本はpushしない。Actionsはskip。

外側の固定50Hzへの変更は完了。次の負荷候補は50Hzの内部区間数と非dyadic算術だが、その追加最適化は今回実施していない。Windowsの可視描画、GPU、NativeAOT、他CPU／ISA、他solverの50Hz、一般World、長期50Hzの認証は範囲外。
