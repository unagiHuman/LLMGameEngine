# 球形米のNativeAOT・予測基準・保存幅の試験契約

2026-10-13。基準32567b2（通常数値sourceはb528705）、SphereAdaptive／Sphere／W09、Q16／64Hz。結果は[専用進捗](../plans/physics-rice-frame-aot-progress.md)、再構成は[候補patch](../prototypes/physics-rice-frame-aot-candidates/README.md)。全方式の通常採用は見送り、通常214 C#／7設定を維持する。

## 共通条件

- productionの侵入0.25mm／最大32repair、dt1024raw／予算15.625msを維持する。元W09 warmをcold solverへ変換しない。
- 各方式の別process ABBA、二窓各warm32→元bytes再Load→measured32、relative0であおり、profile=true。Step(bool)だけを計時し、Save／lossless trace／統計／oracleを時計外に置く。自然GCのclock包囲差分を保持し、強制GC・global PGO／affinity変更をしない。
- 29統計と全公開Adaptive42／Coverage17／Geometry7を記録する。各方式自身のReplay32／Load16suffixはSave全byteと全fieldを厳密比較する。
- Nativeは旧数値式そのものなので、runtime間もSave全byte／29統計／全公開workの一致を必須にする。固定frameと幅hintは新algorithmとして旧側との差を記録し、旧側との一致を成功するように強制しない。各方式自身の厳密再現と既品質条件は緩めない。
- 全499,500pair／鍋・床を独立doubleで毎Tick検査する。既oracleのquaternion再正規化と0.2501mm診断閾値を維持し、production0.25mmを変えない。

## NativeAOT

Core／Physicsの数値sourceは基準のまま、型付きStep入口とsource-generated JSONを追加する。Linux x64 NativeAOT＋GCCで実ELFを作り、AVX2 ISAを明示して既AABB SIMDの使用条件を揃える。CoreCLRの通常Tier／PGO／GCを比較対象とする。AOT互換解析を無効にしない。

RuntimeFeature.IsDynamicCodeSupported／Compiled=falseとAvx2=trueを実reportで確認する。CoreCLR別起動やAOT互換解析の成功だけをNative実行と呼ばない。source／config／製品／入力hashを凍結し、compile失敗・TaskHost IPC拒否も成功製品の結果へ置換せず保持する。

## 固定予測基準

最初の成功post-solve全Coverage更新で、位置／origin／dtとuniform common／shiftを固定する。uniform referenceはpair相対軌道から相殺され、既丸めpadding＋8でendpoint差を覆うことを独立整数で確認する。成功normal／tangent書込hookのdirty Bodyだけpending／boxを再準備する。現meanへ追従する方式との候補／proof／統計差を認めるが、normal／friction solve順・guard／repair・保存形式を維持する。

全速度成分±floor(Int64Max/Count)で旧checked prefix sumの非overflowを保証し、範囲外は元full updateへ戻す。初回成功full pendingが無ければreceiptを作らない。局所partial更新前に失効し、checked box／refit／query成功時のみ再発行する。gravity／restore／advance／Begin／dt／単独pending／拒否／終了で失効する。flag falseは旧数値本体へ委譲する。

追加payloadは28×Count＋8×ceil(Count/64)。Load後のprivate prepareでclock外に移す費用を消失とは扱わない。private実処理counterは別の計時無しtoolから診断し、Save SHA／29統計／全公開workが実測候補と一致することを確認してから走査量の根拠にする。内部subdivision retry専用注入とmanual invalidation／実Step拒否を区別する。

## 保存幅hint

clock0のcoarse幅だけを、W09のaccepted warm contact数と保存済みstepRawから決める。v1はstepRaw×128（一段grow）、v2は×64（同幅）、最低S/32／coarse clamp。cold／非法step／旧CCD／flag falseは元selector、以降のguard／refinement／rollback／repair32は元のままにする。

policyは全Loadに再設定し、非保存cacheを決定入力にしない。codec合法のsynthetic step64でselector実動・再現／途中Load・late拒否／外部修復を確認する。元W09全窓のRetryだけでなくSubsteps／VelocitySolves／BodyIntegrationsと全Step時間を評価する。末尾の小幅は最大安全幅ではなく、失敗削減が成功計算の増加を招き得る。

## 判断範囲

全32run、悪化、同製品a／bの変動、allocation／自然GC、clock外準備、全source・製品とpatchを保持する。別時刻・別方式の基準値を流用しない。phaseは重なるので加算しない。短窓の観測率を確定利益や長期64Hz達成へ拡張せず、対象仕事／時間の利益が不確定なら通常採用を見送る。

二W09と限定focusedのCPU確認であり、Windows描画／GPU／全Engine NativeAOT／他CPU・ISA／fresh160・旧CCD全窓／一般scene／長期64Hzを認証しない。通常compiled sourceへ候補flagや追加scratchを組み込まず、patchと再現入口として残す。
