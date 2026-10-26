# 球形米の二接触支持blockの試験契約

2026-10-13。基準23e5f46（通常数値sourceはb528705）、SphereAdaptive／Sphere／W09、Q16／64Hz。[結果](../plans/physics-rice-contact-block-progress.md)／[再構成patch](../prototypes/physics-rice-contact-block-candidates/README.md)。v1とv2の通常採用は見送り、通常米検証対象214 C#／7設定を維持する。

## 変更範囲

dense支持補正の隣接canonical二行だけを連立で解く。初期soft normal・摩擦・sparse／local支持を維持し、support callあたり最大4pass、Coverage／sweep guard、侵入0.25mm／最大32repair、dt1024raw／予算15.625ms、W09保存形式を緩めない。新algorithmなので旧軌道・統計・workとの差を記録し、旧方式との全入力等価を主張しない。

Jacobianはdynamic Aに−n、Bに＋n。共有dynamic endpointが一つ、少なくとも一方pair、norm∈S±32、負の結合cross∈[−S−33,−S/4]に限定。二wall・重複・弱／正結合・不正normはscalarへ戻す。

## 数値と受理条件

対角a,c、cross=−q、det=ac−q²とする。e0=Target0−speed0、e1=Target1−speed1からδ0=RNE(S·(c·e0+q·e1)/det)、δ1=RNE(S·(q·e0+a·e1)/det)。admitted係数と|補正|≤512Sでchecked Int64の分子／detに収める。独立BigIntegerで境界とhalf tieを確認する。

- v1は両gate unsafe、e0/e1∈(0,512S]。
- v2は先頭unsafe、e0∈(0,512S]、e1∈[−512S,512S]。現在safeでも連立後に再閉鎖するpartnerを先取りする。正の分子だけをPositiveRatioへ渡す。
- 両rounded増分が正、各512S−oldImpulse以内でのみ候補とする。負／zero／丸めzero、cap／bound失敗は数値変更前にscalarへ戻す。成分clampやrelease／cap-activeの全active-setを追加しない。
- 最大3Bodyのstack速度で元ApplySphereNormalのQ16丸め・checked順を模擬し、双方の実支持gateがsafeなら受理する。連立行列の残差だけで認証しない。
- 2行分のgeneration roomを先に確認。canonical impulseとApply→Body generationを行ごとに更新し、両gateを最後の世代へstamp、velocity touchedと後続sparse失効を維持する。
- catchはspeculative preflightまで。commit後の予期せぬ例外はStepのrollbackへ伝播し、部分blockからscalarへ戻らない。

## 状態・診断

flagはprivateで通常false、全Load／Replay／Loadsuffixへ試験policyを再設定する。pairは現在canonical rowとvelocityだけから決め、新たな非保存hintに依存しない。追加固定配列無し、private long診断12／15とflagはworldに保持する。resetWork=falseのwhole-trial retryでも診断を累積保持する。

VelocitySolvesは成功blockでも論理行数2。実block・条件拒否・preflight残差等はprivateへ分け、公開Adaptive42／Coverage17／Geometry7を追加・意味変更しない。private診断は型付き入口の時計外に採取し、cache／再開へ厳密一致が必要なpublic workへ混ぜない。

## 検証条件

同じ各凍結DLL／共通型付き入口のOFF／ON別process ABBA、二W09各dry warm32→元serialized warm再Load→measured32、relative0であおり、profile=true。Step(bool)だけを計時し、Save／lossless全byte trace／統計・private診断／double oracleを時計外に置く。自然GCを包囲差分で保持し、強制GC・global PGO／GC／affinity変更をしない。phaseは加算しない。

旧scalarとOFF、同設定a／bのwarm32／measured32は全Save byte・29統計・公開42／17／7一致を必須とする。各設定自身のReplay32／Load16suffixも全field厳密一致。ONの旧方式との差は記録し、品質と自己再現の合格条件は緩めない。独立double全499,500pair／鍋・床、既oracle0.2501mm・production0.25mm、escape0を毎Tick確認する。

独立数式／signed incidence／cap・inactive・overflow無変更fallback／4pass・odd・旧CCD・warm restore・codecをfocusedで確認する。鍋内pileでblockを実行し、反復late拒否のStep自身でもprivate成功数>0、全公開authority保持と外部修復Loadを要求する。初回鍋外配置のescape失敗は保持し、入力fixtureを修正して再確認する。内部subdivision retry制御注入、soft／release／cap-active／sparse・local block／一般scene認証とは区別する。

全18report・失敗・source／config／製品／入力hash・patchを保持し、版間の絶対時間を短縮率へ流用しない。支持チェック削減、全Step・Velocity・repair仕事の変化、尾・予算超過を併せて採否を判断する。二W09の反復集計を長期64Hzや他CPU／ISA／Windows描画／GPU／新block NativeAOTの認証へ拡張しない。
