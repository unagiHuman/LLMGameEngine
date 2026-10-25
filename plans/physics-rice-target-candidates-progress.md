# 米の残留負荷：三対象の個別検証（2026-10-15 JST）

採用後の追加計測と次の候補は[SIMD後の残留負荷](physics-rice-hotspots-progress.md)へ。

**static gridの整数SIMDだけを通常採用した。Coverage二案と鍋guard三方式は見送る。全Stepの改善は未確定で、64Hzは未達。** [比較契約](../spec/physics-rice-target-candidates-v1.md)／[再構成patch・入口](../prototypes/physics-rice-target-candidates/README.md)／[集計JSON](../prototypes/physics-rice-target-candidates/results.json)。

親`86fa9c3443f74ef07716777b1c27eb59783f794c`の通常214 C#／7設定から開始。三候補を別snapshotへ実装し、各候補と最終採用版を**同じDLLのOFF→ON→ON→OFF**で比較した。各processは元のW09を保持してwarm32→元入力再Load→measured32、Step(bool)だけを計時。各run自身のReplay32／Load16 suffix、全Save gzip、29統計・公開work42／17／7と独立499,500pair＋鍋／床のdouble oracleを時計外で実行した。

SDK10.0.401／.NET10.0.12、Debian13 managed、Xeon8573C／AVX2、cgroup4CPU。既存PGO／GC／affinityとhot method方針を維持。dt1024raw＝1/64秒、予算15.625ms、侵入production0.25mm／oracle0.2501mm、repair32、escape0を変えていない。異なる候補DLLや以前の時間帯の絶対時間を改善率に使わない。

元入力は`physics-rice-scan-cloud-20261011/baseline-before-first|second/final.rice.bin`：

- first：`b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834`、Tick128、warm5363。
- second：`cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593`、Tick256、warm5412。

## 個別試作の結果

各値は同じmodeの2process×32Tick平均ms。first／secondは二つの元軌跡であり、各候補を同一の時刻に測った結果ではない。

| 試作 | first OFF→ON | second OFF→ON | 判断 |
| --- | ---: | ---: | --- |
| static grid AVX2＋private観測 | 21.135→19.300 | 23.379→22.668 | 局所効果を追加確認し通常採用 |
| Coverage known membership先行 | 18.445→19.387 | 20.509→20.331 | queryが両窓悪化し見送り |
| Coverage先行成功queryの対称省略 | 20.245→19.137 | 21.014→21.144 | queryが両窓悪化し見送り |
| 鍋guard相対速度L2 | 19.785→21.987 | 32.117→23.338 | first悪化、secondの公開仕事量は不変。見送り |
| 鍋guard XY回転lever | 23.027→23.676 | 22.480→25.290 | 証明は狭まるがretry不変。見送り |
| 鍋guard二案併用 | 21.743→20.832 | 28.796→25.042 | retry不変、他modeとの時間差も大きく安定利益未確認。見送り |

56本の全Step report（上記48＋最終採用版8）は、各自の品質・Replay32／Load16に合格。warm／measuredは各1,792Tickだが、同じ二元入力の繰り返しで、独立多数sceneや長期試験ではない。全28本のOFF report、計1,792行は前工程の通常版と全Save byte／29統計／work42・17・7が一致した。測定GCは全56本で0、各ABBA群のcgroup throttling増分も0。時間変動の原因は特定していない。

## 採用したstatic grid SIMD

既採用のsorted swept AABB collectorとは別の、終端等のlinked grid collectorを4件ずつ比較する。fresh gridのKey範囲からdeltaのsigned Int32適合とInt64平方和を証明し、packed整数の軸／RNE距離判定を使う。当たりはlane順にscalar appendし、容量検査と旧順prefixを保つ。短いtail、cell境界、AVX2非対応、旧CCD、fresh receipt無しは元scalar。追加配列payloadは0、通常版へprivate時計／仕事量counterを持ち込んでいない。

prototypeの全Step平均だけではcollector平均がsecondで悪化したため、同じ64配置を用いる局所比較を追加した。元軌跡の全Saveを照合後、そのTickの`pairOrigin`を取得し、別collector Worldの同じ配置を8 ABBA roundsで比較する。元Worldのwarmを壊さず、grid.Build／origin copy／collectorを時計に含める。各窓・各mode512call。強制GCなし、正確なruntime Physics／Core DLLを参照し、ordered rosterも一致した。

| 局所中央値ms | first OFF→ON | second OFF→ON | 32配置中ONが速い数 |
| --- | ---: | ---: | ---: |
| private観測版 | 1.443300→1.178050 | 1.414850→1.179000 | 30／31 |
| 通常採用版 | 1.403100→1.213500 | 1.402200→1.206350 | 31／28 |

通常版の局所短縮は**13.51%／13.97%**。全Stepの同率短縮を意味しない。最終版の全Stepは次のとおりで、平均は両窓悪化した。

| 最終版・64Tick／mode | first OFF→ON | second OFF→ON |
| --- | ---: | ---: |
| mean ms | 18.901533→19.135754 | 21.454592→22.124989 |
| median ms | 14.941106→14.930434 | 19.071165→19.172116 |
| p95 ms | 38.547368→36.525897 | 40.150055→51.009805 |
| max ms | 56.587773→72.403390 | 53.999142→81.290183 |
| 15.625ms超過 | 28→30 | 47→43 |

ONは**73/128Tickが予算超過**。局所処理の削減として採用するが、全Stepの安定した改善・64Hz達成を主張しない。新規製品のfirst／secondの侵入最大はpair0.246760／0.246422mm、鍋0.230203／0.208593mm、床0、escape0。OFFと全Save byte／29統計／公開workが一致し、allocation平均292／284bytes・測定GC0も同じ。

最終通常sourceは**216 C#／7設定**、型付き入口を加えた凍結snapshotは217／8、runtimeの実compileはCore7＋Physics187＋入口1＝195。通常変更は新partial・fresh receipt hook・dispatchとProbe入口／fixture。既存設定7個は親とbyte一致。製品SHAは集計JSONと原本manifestに記録した。

最終fixtureはBigInteger mask260、RNE境界18、ordered roster17、容量prefix5、実Step拒否2が合格。`DOTNET_EnableAVX2=0`で同じ製品を起動し、mask／直接kernel容量試験はskip、scalar roster17と拒否2に合格した。他ISA実機の認証ではない。旧SphereCcdもfresh64粒×16Tickで最終全Saveと全Tick29統計が比較版と一致し、各自Replay16／Load16が合格した。この短い対照は長期CCD全般の認証ではない。

## Coverage：実比較は減るがquery時間は改善せず

| query平均ms | first OFF→ON | second OFF→ON |
| --- | ---: | ---: |
| known membership | 1.397765→1.508572 | 1.256810→1.383167 |
| 先行成功queryの対称省略 | 1.362557→1.445725 | 1.226684→1.307592 |

knownは平均9,881.75／9,119.94葉比較を省く一方、21,589.69／19,662.09回のmembership lookupを追加する。対称省略は4,881.13／4,243.47葉比較を省くが内部nodeは残り、query平均を改善しなかった。追加判定の費用を含む結果であり、その内訳時間は分離していない。成功queryだけを記録するbitmapは1000粒でraw128bytes。両案を合わせたfocusedは通るが、個別で対象phaseの利益が無いため併用の全Step測定は追加しない。

focusedは42差分比較、容量3、lifecycle5、境界3、旧prediction overflow1、実Step容量拒否4設定が合格。全公開訪問数を旧位置で加算し、実比較／省略をprivate counterへ分離した。候補順・membership・容量拒否prefix、standalone／Begin／finallyのreceipt失効と公開状態保持が一致。通常sourceへは入れていない。

## 鍋guard：証明上界の改善と残った未確認

L2は著者Q16回転のmetric reserveを含み、XY leverはz軸回転だけに適用した。旧checked計算・3D rounding reserveを維持し、旧上界とのminだけを採る。二案ともboundは狭まり、L2／併用のfirstはsubsteps44→42、BodyIntegrations44,000→42,000、VelocitySolves694,878→676,230。ただし**SegmentRetriesはfirst10／second15のまま**。secondは三方式とも全Save・公開仕事量が旧版と一致し、XY単独はfirstも一致した。guardの小さい追加証明だけで大きな全Step改善があったと解釈しない。

L2／併用のfirstは全32Tickの軌道と仕事量が旧版から変わる。各方式自身のReplay／Loadと独立品質を厳密に検査し、旧版との一致を装っていない。focusedのceil norm161、relative168、lever15、著者metric13,147、実guard5、旧overflow2と3modeのReplay18／Load9、品質・外部回復3は合格した。

一方、**focusedのlate拒否試験は最終v3も全9件で新proof到達条件が失敗**。RICE_POSITIONコード、全Save／統計／公開work／timing／診断参照の保持と外部修復は合格したが、その拒否Stepのfallback proof行数は0だった。v1のcompound assertionをv2で分割し、v3で近いbodyを再配置しても同じ結果。条件を外さず、失敗原本を保持した。「変更した証明を実行した同じStepでのlate拒否保持」は未確認。この不足と安定利益未確認の両方を理由に、guardは試作のままにする。

## 原本と次の対象

ignored `artifacts/physics-rice-targets-cloud-20261015/`に条件、全source／製品manifest、Build logs、56reportとlossless Save trace、局所比較、旧CCD／ISA無効化、全比較、初稿の失敗を保存。私有snapshotと製品は`/workspace/.cache/llmge-rice-targets-20261015/`。grid-v1の例外捕捉不備、guard-v1〜v3の到達条件失敗、patch初稿のnew-file mode欠落、CCD比較consumerのfield名不備も記録し、数値sourceの変更と区別した。最終三試作はpatchから217 C#／8設定を全byte再構成した。

残る大きな対象は現在候補探索・密集集合の逐次速度解決と反復／時間分割そのもの。前回計測のprepared最大成分999〜1000という条件は変わらず、小さいbitmapやguard上界だけでは負荷を根本から減らせなかった。次の段階ではこの依存構造に対する別方式を、品質・保存再開の契約と合わせて設計する必要がある。

SDK／cache／DLL／測定原本はpushに含めず、Actionsはユーザー指示に従いskipする。Linux managed CPUの限定結果で、Windows描画／GPU／他CPU・ISA／新NativeAOT／一般World／長期64Hzは未確認。
