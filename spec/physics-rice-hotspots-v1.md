# SIMD採用後の残留負荷の計測契約

親`71efc56c735269191d04026867c5ffd2ff08749e`の通常物理216 C#／7設定を凍結して計測する。通常sourceの最適化はこの工程では変更しない。前回の候補全試験を繰り返さず、現在の全Step・内訳・時間変動と、省ける仕事の母数を調べる。

通常版4process、private detail版4processはfirst→second→second→first。元二W09のwarmを保持し、warm32→元入力再Load→measured32、各自Replay32／Load16suffix。Step(bool)直接呼出しだけを計時し、全Save byte、29統計、公開work42／17／7と独立499,500pair・鍋／床のdouble oracleは時計外で確認する。SIMDは通常既定ON、未採用guard等は含めない。観測用の時計・counter・配列は通常版へ持ち込まない。

SDK10.0.401／.NET10.0.12、Linux managed、cgroup4CPU。dt1024raw＝1/64秒、予算15.625ms、production侵入0.25mm／oracle0.2501mm、repair32、escape0を維持。PGO／GC／affinityを変更せず、強制GCをしない。Build・engine時間測定は直列。過去や別製品の絶対時間から改善率を推定しない。

## 時計の解釈

通常の外Step、内部Total、Integration／Preparation／Velocity／Position／Geometryの和を比較し、未帰属差を別に記録する。Preparation等には細分phaseが含まれるため、MotionGuard／FinalRepair等を重ねて合算しない。

private detailは旧計測patchを現行sourceへ適用し、Current pair／bowl／order、normal／摩擦／支持／Relax、終端grid／残差／publish等を観測する。配列・counter・時計がcache／JIT等を変えるので、detailの絶対時間を通常版の速度や削減保証へ転用しない。仕事量と全Save／公開workを通常版と照合する。

同じTick・同じ仕事量の繰り返し間差、上位25%の時間share、予算超過時間の和、retry／repair有無の層別を記録する。retryとrepairは重複し得る。repairの判定は`PositionIterations`等の実反復を使う。未使用の`PositionRepairs==0`だけで修復が無いと解釈しない。

## 候補の計数

別private observerで、旧分岐を変えず次を数える。

- Separated pairの片端expiryが切れたが、双方の実movement合計ではcertify時margin内に残る件数。Current／Future／Guardの実訪問と旧分岐を区別する。warm処理を落とせるとの証明は別に必要。
- sparse Currentでの全Body再走査、minimum再構築、incident列・重複queue。
- 準備済みnormalの同Directionに対するguard norm再計算。
- normal／support／Relaxの行訪問、early return、impulse差0とcap。
- 同一support呼出しのpass≥1で、unsafe継続・Dirtyなし・endpoint世代不変の行。元の再判定とsolveが無変更だったかを整合counterで検査する。call間の再利用とは区別する。
- 摩擦準備・更新差0、Clampのゼロ／円内／再scale、前回成功結果と同じtangentおよび同じ／拡大capが再現する件数。

合計や分類とinvariant failureを確認し、省略可能件数を全Step短縮率と同一視しない。診断scratch初期化と割当を記録し、このobserverの時間は通常時間へ混ぜない。

## 尾の追加観測

通常版に具体的な未帰属差や同仕事量の変動が残るため、正確な同Physics／Core DLLを参照する別consumerで、Step境界EventSource markerとLinux thread／process CPU、context-switch差を観測する。EventPipeのsample／JIT／GC記録は帰属用で、通常速度を置き換えない。marker・CPU読み取りはStep時計外だが追加費用を持つ。thread CPUはmarker等を含む近似、process CPUはruntimeの別threadも含む。

sample件数はmsではなく、inclusive frameは重複する。JIT start→load区間は排他的compiler CPUではない。GC区間はpauseそのものとは限らない。eventsLost／marker対応／未対応JITを報告し、JIT相関時間をwallから引いて物理時間としない。新traceのない過去製品のJIT記録を現行版の原因確定へ流用しない。

[結果](../plans/physics-rice-hotspots-progress.md)／[入口と再現](../prototypes/physics-rice-hotspots/README.md)。
