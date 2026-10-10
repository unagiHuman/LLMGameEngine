# Batchedの接触面単位Solver v4

2026-10-10の「接触点単位のSolverを、接触面単位へまとめる」依頼。[基盤計画](../plans/physics-batched-foundation-plan.md)へ追加する明示実験で、旧RigidDynamicsWorld／Game／Lab／Console／SDKの既定は変更しない。

## 数値契約

`BatchedSolverSettings.ContactSolveMode = BatchedContactSolveMode.SurfaceManifolds` を明示する。既定は従来の `PointRows`。Q32／64Hz／sub4／iter8、接触1/128m・Joint1/64のfresh品質上限、最小支持接触1/1024m、無入力支持energy増加1/1024J・1rag1/4Jを変更しない。新旧は摩擦と処理順の異なる算法であり、軌道の完全一致を要求しない。

Body pair／child pairと完全に同じ法線を持つ連続Feature順を一つの面にする。法線が違えば分割し、平均法線へ黙って置換しない。対応primitiveは一面最大8点（予測Box／Planeの8候補を含む）。超過は `BATCHED_SURFACE_POINTS` で候補全体を拒否する。全Featureの法線rowと法線warmは保持する。法線は面内で逐次解き、4×4の連立法線Solverとは呼ばない。

接触中の点だけを平均した中心に、共有接線2方向とねじれ1方向を置く。Speculativeの正の間隔の点は法線解法だけに使い、中心／摩擦荷重合計／ねじれ半径から除く。A／Bの腕を別々に平均し、共有Geometry.Pointから両腕を再生成しない。法線4点の面は12行から7自由度（4法線＋2接線＋1ねじれ）へ変わる。単一点はねじれ上限0で、接触面が小さい場合の性能改善を保証しない。

2×2有効質量は現在Body応答から準備し、丸めで非対称になった交差項はRNE平均、softnessは両対角へ加える。Int128のexact determinantとRNE除算で逆行列を作る。非正値／raw64以下のpivot相当は明示scalar fallbackとして実計数し、overflowはfallbackで隠さず拒否する。fallbackは荷重減少時の円内補正後、他軸を固定した円の幅 `floor(sqrt(R²−other²))` を上限にX→Y逐次解法を使う。同時対角更新＋放射投影は異方性の強い行列でエネルギーを増やす反例があるため使わない。反復中の連立積和はInt128／一回RNE、割当・行列逆算を行わない。

同じ更新前速度とImpulseから接線2方向の差分を計算し、蓄積Impulseを `μ × Σ eligible normal impulse` の円内へ投影して差分だけ適用する。円投影はUInt128平方和、整数ceil sqrtとゼロ方向丸めで保守的に内側へ置く。ねじれ上限は `μ × Σ (eligible normal impulse × 接線方向の接触半径)`。半径は中心からA／Bの腕差の接線長の平均（PlaneはAだけ）。荷重0／eligible0／単一点半径0から独立した摩擦やspin dampingを作らない。

## Warm・Jobs・保存

点warmには法線だけを保持し、面warmにはFeature先頭key、点範囲／eligible mask、法線、両局所中心、荷重合計、世界接線Impulse、ねじれImpulse、最大半径を保存する。前面の点数／mask、法線dot99/100以上、両中心の移動1/32m以下を検査し、現在荷重の上限へ再clampする。点ごとに同じ面Impulseを複製しない。

Jobsのgreedy color／範囲は面全体を一拘束として扱い、同じDynamic Bodyを書き換える面とJointを同じ色へ置かない。色順・面内Feature順はworker数非依存。失敗時は全workerをdrainし、Body・点warm・面warm・Joint warm・Tick・統計を公開前状態に保持する。Speculativeの全状態を戻すSwept再試行も維持する。

新規保存はBATCHQ01 v4、新fingerprintとoffset112のContactSolveModeを追加。Surfaceはwarm state2、Pointは旧state1のpayloadを保持する。v1～v3は旧fingerprint／旧layout／Point modeで読み、旧versionのbyte形式で再保存する。面warmは全点のcanonical最大runを過不足なく分割し、mask・法線荷重・円／ねじれ上限・並び・容量を検査する。派生Jacobian／逆行列／色表は保存しない。

`ContactCount` はFeature法線点数、`ContactManifoldCount` はSurface面数、`ConstraintCount` は実Solver群＋Joint、`RowCount` は法線点数＋摩擦付き面×3＋Joint row。面数／rowはphase最大、`SurfaceFrictionFallbackCount` は全phase・失敗試行を含む実合計。

## 必要な確認・費用

`eng/verify-physics-batched-foundation.ps1 -Probe Surface`。pure2×2と円投影の独立BigInteger oracle、密集64箱／rag1・4／滑り／純spin／3段stack／最小支持／Speculative混在・離隔の限定fixtureでfresh品質を確認する。Colored serialとworker1／2／4の全Save、途中Load／Fork、v1～v3 codec、拒否保持・drain／retry、短い無入力energyを確認する。成功済み旧suite／GPU／Console／SDKを再実行しない。

同じ凍結sourceのCoreCLR／NativeAOTで全決定性fieldを照合後、同productのPoint→Surfaceをdense64／rag4、両方SweptPairs・LocalBlocks・Colored Jobs4・warm16／measure16で一回比較する。独立品質／保存／hashは計測窓外。16個の生sample、全thread割当、悪化、失敗を記録する。15.625ms到達・全active数千Body・長期／host／クロスCPUの認証とは区別する。必要な確認後、今回の私有source／Build／product／詳細logを削除し小さい結果とSHA台帳を残す。

参考はBEPU v2の[Contact4](https://github.com/bepu/bepuphysics2/blob/master/BepuPhysics/Constraints/Contact/ContactConvexTypes.cs)／[TangentFriction](https://github.com/bepu/bepuphysics2/blob/master/BepuPhysics/Constraints/Contact/TangentFriction.cs)。面共有摩擦の構造を参考にした独自Q32実装で、BEPUとの数値同一性や同条件性能比較を主張しない。
