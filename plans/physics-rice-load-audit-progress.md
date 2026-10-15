# 球形米の残留負荷を再測定した結果

後続の[三対象個別検証](physics-rice-target-candidates-progress.md)でstatic grid SIMDを通常採用し、Coverage／guardは見送った。この資料の214 C#不変・時間・仕事量は採用前の凍結sourceについての記録。

2026-10-15（日本時間）。[計測契約](../spec/physics-rice-load-audit-v1.md)／[診断patchと再現](../prototypes/physics-rice-load-audit/README.md)。現行コードを再測定し、通常時間と私有診断の仕事量を照合した。**次に試す対象は終端static gridのbatch／SIMD、Coverage葉の重複判定、鍋guardの証明改善**。小さいreceiptだけで64Hzに届く根拠はない。通常214 C#／7設定は基準89bc556（数値b528705系）から不変、今回のpatchは計測専用で通常採用しない。

## 通常製品の再測定

Xeon Platinum8573C／Debian13／.NET10.0.12／SDK10.0.401／linux-x64 Release、AVX2=true、CPU4・cpu.max=400000/100000。現行source／configと凍結旧scalar製品をhash照合して再利用。元W09 Tick128／warm5363とTick256／warm5412、dt1024raw＝1/64秒、予算15.625ms、relative0でtoss。入力SHA `b73cc0d3916511f0ee69c3a3acbb84406dd2014ed0428571072c245032e62834`／`cea797230d33c7f60df20d68315f4e193eb0f5d5a025f323dd8b6987ee0b8593`。

4別processをfirst→second→second→firstの順で実行。各runでdry warm32→元保存bytes再Load→measured32、直接Stepだけを計時。profile=true、Save／圧縮trace／全統計・work・独立double品質は時計外。PGO／GC／affinityを変更せず、他Build／engineを並行実行しない。

| 通常run | mean ms | median ms | p95 ms | max ms | 超過／32 |
| --- | ---: | ---: | ---: | ---: | ---: |
| current-a-first | 21.833667 | 16.136991 | 52.958758 | 73.393971 | 17 |
| current-a-second | 25.180280 | 20.909728 | 63.693384 | 71.250131 | 24 |
| current-b-second | 19.964381 | 17.941289 | 35.911436 | 40.794192 | 21 |
| current-b-first | 24.869155 | 19.716341 | 63.885031 | 105.496530 | 21 |

| 各窓a＋b＝64Tick | first | second |
| --- | ---: | ---: |
| mean ms | 23.351411 | 22.572331 |
| median ms | 17.699590 | 18.792337 |
| p95 ms | 52.958758 | 45.911605 |
| max ms | 105.496530 | 71.250131 |
| 予算超過／64 | 38 | 45 |

通常128Tick中83が15.625msを超過。平均からでも約33.1%／30.8%の短縮が必要。割当292／284bytes/Tick、測定GC全0、各whole processのcgroup throttling増分0。ただし同じSave／統計／workのa・bでも時間は変動し、same-Tick slow/fast比の中央値1.315／1.091、最大3.308／2.396。新CPU退行・物理algorithm退行とは断定しない。

## 通常の時間内訳

| 1Tick平均ms | first | second |
| --- | ---: | ---: |
| Preparation | 12.398452 | 11.437492 |
| CurrentDiscovery | 4.438194 | 3.683875 |
| ContactRows | 1.869809 | 2.126859 |
| FutureDiscovery | 1.342563 | 0.986518 |
| CoverageBuild | 1.518962 | 1.840026 |
| CoverageUpdate | 1.416636 | 1.196086 |
| MotionGuard | 1.479909 | 1.274484 |
| CoverageTreeQuery | 1.296753 | 1.087407 |
| Velocity | 5.898525 | 5.890085 |
| Geometry | 3.143675 | 2.434026 |
| Position | 0.496427 | 1.567581 |

Preparationは全Stepの約53.1%／50.7%、Velocityは約25.3%／26.1%。CoverageTreeQuery等はPreparationに、guardはCandidateCoverageにも重なる。FinalRepair0.656／2.128msはPreparation／Position／Geometryに重なるため合算しない。refitは0.042／0.035msで優先度が低い。

時間幅再試行0回の90Tickは平均17.703ms、1回の26Tickは27.910ms、2回の12Tickは51.686ms。最大105.497msはfirst relative14、4substeps／2retryで準備53.353ms・速度38.028ms。一方1substep／0retryでも73.394msの外れ値があり、Geometry41.731msなどが生じた。遅いTickは再試行だけでは説明できず、JIT／scheduling等の原因をこの測定だけで特定しない。

## 私有診断の細分化

`detail`の4runを同じ条件で実行し、各自再開と通常の全Save／29統計／work42・17・7を照合した。56観測counter＋dt scratch1、初回だけ追加割当3,738,720bytes。detail-a-firstで自然GC1／1／1、他3runは0。初回配列初期化・cache・timer/counter挿入があるので診断の全Step時間を通常速度へ混ぜない。最終Build5回（private Physics3、managed consumer2）は警告0／error0。PhysicsのAOT互換解析は維持、Reflection consumerはmanaged専用。

| 診断timer mean ms（通常時間ではない） | first | second |
| --- | ---: | ---: |
| CurrentPairs | 4.188792 | 5.423452 |
| CurrentBowl | 1.552872 | 0.789520 |
| CurrentOrder | 0.091954 | 0.367846 |
| Normal | 1.267922 | 1.045626 |
| Friction | 2.249797 | 3.655241 |
| Support | 2.523821 | 3.016433 |
| RelaxNormal | 0.953330 | 1.141758 |
| RelaxFriction | 0.638497 | 0.550483 |
| FinalBuild | 2.645850 | 2.719198 |
| ResidualPair | 0.559357 | 1.040764 |
| ResidualBowl | 0.045623 | 0.083961 |
| FinalAuthority | 1.111532 | 1.158993 |
| MovementClock | 0.078816 | 0.053115 |

CurrentPairsが中心で、initial normalだけでなく摩擦・支持・Relaxも残る。Normal／Frictionはlocal Futureの少数interleaved行を含まず、Supportはlocalも含む。FinalBuildの診断中央値1.646／1.610msは終端static gridとorigin copyの対象全体で、SIMD候補だけの時間ではない。ResidualPair／Bowlは全呼出し、FinalResidualは初回だけ。FinalAuthorityはbounds・airborne／escape分類・publish／copyを含む。

## 改善候補と仕事量の上限

| 候補 | first／secondの観測 | 判断 |
| --- | --- | --- |
| 終端static gridのbatch／SIMD | 近傍42,721／42,638pair、軸判定で55.8%／55.5%を拒否、4件chain対象59.4%／59.4% | 未試行の別Target。最優先でscalarと比較する価値がある |
| Coverage葉の重複判定 | Known非self葉45.77%／46.38%、先行expanded相手22.61%／21.58% | query全体の同率短縮ではない。membership先行とexpanded対称省略を別案で試す |
| Current分離marginの再利用 | Certify8,549／9,495回のうち同RelativePosition673／970回＝7.88%／10.22% | 新配列無しの小案。expiry更新は維持、sqrt時間利益は未測定 |
| Future→Guardのlower共有 | 実二重評価86／63回＝guard lowerの6.05%／5.35% | 実現可能だが優先度を下げる |
| 同位置movement clock省略 | 同位置77.78%／73.44%、対象全体の診断0.079／0.053ms | 割合は高いが絶対時間が小さい |
| Sphere residual二端点共有 | 完全重複1,437.5／2,250端点＝50%、Bowl loop全体0.046／0.084ms | 全Stepへの影響は小さい。SolveBowlへ拡張しない |
| Advance Ωの書込Body限定 | 摩擦書込unionが98.84%／99.22%、省略可能下限1.16%／0.78% | 今回窓では低優先。incremental Ωをcanonical値の代用にしない |
| guard normal norm共有 | 1,275／1,043 Dot/Tick | slot／Direction／準備寿命を定めた小案、未実装 |

Gridは現`BuildSphereGridPairs`のlinked近傍collectorで、既AVX2のsorted sweep AABB collectorとは違う。候補四件のpacked integer軸／距離比較、当たりlaneを旧順でscalar appendする案。axis通過後の成分は|δ|≤Cell39321なので64bit平方和は安全。RNE距離predicate・checked／容量拒否・cell境界fallbackを維持する必要がある。約40.6%はchain tailで、packing／gather／hash費は残り、4倍高速化を示す比率ではない。

Coverage Knownはnonself葉の割合で、全nodeに対しては約10.8%／10.9%。内部node走査は残る。未知葉の95.7%はoverlapで拒否されるので、membership先行はその葉へlookupを増やす費用も測る。先行expanded相手は全nodeの約5.3%／5.1%。

## 再試行の理由と密集集合

既公開CCD診断はAdaptiveが記録前にreturnするため全zeroだった。その原本を残し、別private observerでoptional hooksを接続。初稿はBuild後未実行のまま、Floor Delta規約を修正したv2と同RelativePosition counterを別source／製品にした。元guardを変えず、全64Tickの全Save・統計／workが通常と一致した。

| 二入力各32Tickの拒否 | first | second |
| --- | ---: | ---: |
| PostImpulse拒否 | 10 | 15 |
| WidthGrowth拒否 | 5 | 5 |
| 全reason pair | 7 | 9 |
| 全reason bowl | 8 | 11 |
| 全reason floor | 0 | 0 |
| truncated | 0 | 0 |

**PostImpulse25拒否は鍋16・pair9・floor0**。WidthGrowth10拒否は成長候補を使わなかった観測で、retry数ではない。reasonは各guard callの最初の拒否、全危険接触の数ではない。鍋で一粒のgateが全世界のrestore／幅縮小へ波及するため、方向・既接触・曲線／丸めの上界を使うguard証明を再検討する価値がある。閾値や品質を緩めたり、単に分離方向だから拒否を落とす案ではない。

accepted-Tick prepared contact graphの最大成分はfirst999〜1000、second全1000。static候補graphは両窓全1000。動く鍋を共通dynamic endpointにせず、各graphの親配列をresetして独立計測した。**単純な独立island分割では、この密集ケースの大部分を分離できない**。拒否attempt中のgraphや将来独立性の証明ではないため、局所時間分割全般を不可能と断定しない。本格的な別solverでは、単一密集集合の反復／依存処理を対象にする必要がある。

## 保存した結果と残る範囲

通常4＋detail4の8report、warm256／measured256Tick、各自Replay32／Load16suffixが合格。strict cross6本×64行で全Save byte／29統計／work42・17・7が一致、全Tick独立499,500pairと鍋／床・escape0を確認した。通常a・b時間は一致を要求しない。observer旧版64Tick（未接続理由＋grid）、修正版64Tickも全byte／公開workとordered static roster一致。observerは独立oracleと自己再開を再実行せず、通常とのfull Save一致で品質を引き継ぐ。

最後のgridはpairOriginから再構成し、repair後accepted COMとの差平均107／282Bodyも保持。両者が一致するのはfirst28／32、second22／32Tickで、accepted配置を無条件にgrid入力へ代用しない。

ignored `artifacts/physics-rice-load-audit-cloud-20261015/`に条件、全commands／Build logs／report／gzip全Save trace、tail分析、理由・grid・成分・候補counter、元診断の未接続とsource生成assertion失敗を含む原本を保存。private snapshot／製品は`/workspace/.cache/llmge-rice-load-audit-20261015/`に保持する。通常source／configの不変と診断source／製品hashを確認し、二patchを基準型付きsnapshotへ適用して最終二診断snapshotをbyte再構成した。

今回で速度改善は実装／認証していない。前工程で見送ったNativeAOT／探索並列／二接触block／保存幅hintを再採用した結果ではない。GPU／Windows描画／他CPU・ISA／新NativeAOT／一般World／fresh長窓／長期64Hzは未確認。SDK・cache・製品・測定原本はpushに含めず、Actionsは指示に従いskipする。
