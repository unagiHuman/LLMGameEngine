# Box型別処理と接触出力の再利用

2026-10-10の「つぎよろしく」による18.4a。対象は実験BatchedのSweptPairsとSpeculative失敗時のSwept再試行。BEPUの型別pair処理・共有作業領域を参考に、現在のQ32 BoxBox／BoxPlaneの結果を変えずに配列とListの生成を減らす。SIMDや新しい距離近似は今回の範囲に含めない。

## 実装契約

現在rootの検証とTick包絡内の包含を従来どおり確認する。固定topologyの単一Boxについて、毎substepの姿勢から回転行列とraw三軸を一度準備し、型別に並んだ候補pairとPlaneで共有する。Geometryの単一BoxはChild0で、Leaf.Legacyと同じId・寸法・姿勢を使う。Sphere／Capsuleを含むpairは従来判定を継続する。

SAT15軸の順、strict比較、exact-zero crossの除外、評価位置でのNormalize、checked・RNE、clipの四隅／側面順と境界maskを維持する。Feature昇順のexact point unique、最大深度、最大最小距離のstrict選択、残り候補の順、最終Feature昇順を維持する。元の配列APIとBoxBox／BoxPlane本体は差分oracleとして残す。

逐次batch所有者のBoxWorkspaceはclip二面・候補・最大4接触出力を保持する。初期4頂点、各clip最大2倍、4passから64slotを保守上限とし、容量超過を拒否する。公開queryにborrowed領域を返さない。Faceのpair内配列／List生成を除き、edgeの厳密BigInteger演算と内部割当を維持する。

Worldの接触bufferは65536上限内で増容量し、実件数だけをcanonical sortしてSolver.PrepareへReadOnlySpanで渡す。Prepareは同期中に独立した拘束rowを作り、借用Spanを保持しない。件数は毎phaseで0へ戻し、各Box姿勢も再準備する。失敗候補は公開せず、次回Reset／再試行で作り直す。別World／Forkには別ownerを持たせる。Snapshot v4、fingerprint、公開設定、決定論的統計を変更しない。

## 必要な差分確認と測定

`eng/verify-physics-batched-foundation.ps1 -Probe BulkBox`。従来Swept配列処理をfriend probeの派生スイッチで選択できる同productを使う。直接kernelの接触全field、Face／edge／referenceB、clip境界、近平行、margin、raw／Geometry混在、4→0→4と不足出力拒否を比較する。Worldは密集箱・ragdoll、共有static A/B、回転混在、他形状fallback、Point、実Speculative再試行を対象とする。毎Tickの完全Saveと決定論的統計、worker数、Load／Fork suffix、容量失敗後の保持・retryを必要な短期だけ確認する。

最終品質のfresh broad/narrowと公開Contactsは従来実装を維持し、新kernelから独立させる。接触1/128m・Joint1/64mの上限を緩めない。旧codec／数学／GPU／Console／SDKの成功suiteは繰り返さない。

同じ凍結sourceのWindows x64 CoreCLR／NativeAOTでverify全決定論的fieldを比較する。Costは両経路Surface／Swept／LocalBlocks／Colored Jobs4、warm16／measure16、自然GC／JIT、主窓の工程時計を無効にする。対向経路の最終Saveと全測定Tickの独立品質は計測外。別warm16／profile8でCollisionと残りの工程を区別する。測定順・JIT／GC／温度の因果は分離しない。

結果と採用判断は[進捗](../plans/physics-large-world-progress.md)へ記録する。必要な小さいreport／SHAを残して今回の私有source／Build／product／CLI cacheを削除する。共有tools／packagesは維持する。Speculative初回のcold Box距離、一般形状bulk、SIMD、拘束準備、64Hz・512ragdoll・数千active Body・制作入口の移行は残る。

参照：[BEPU BoxPairTester](https://github.com/bepu/bepuphysics2/blob/master/BepuPhysics/CollisionDetection/CollisionTasks/BoxPairTester.cs)。型別計算とmanifold出力の構造を参考にした独自の固定小数点実装である。
