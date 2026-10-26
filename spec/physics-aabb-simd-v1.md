# 整数AABBの連続配列・SIMD・NativeAOT実験

2026-10-09。[数千Body計画](../plans/physics-large-world-plan.md)の追加工程11。ユーザー依頼の計算単位分離→連続配列→Jobs／SIMD→native比較を、小さいAABB kernelで試す。これは物理World全体のnative移植や新Solver modeではない。実測と採用判断は[進捗](../plans/physics-large-world-progress.md)へ残す。

## 入出力と数値契約

`AabbBatchKernel.Scan`はMinX／MinY／MinZ／MaxX／MaxY／MaxZの6本の連続`ReadOnlySpan<long>`、Queryの6個の`long`、caller所有の`Span<byte>`を受ける。Q32.32 raw値のsigned比較だけで、接触境界を含む閉AABBの判定を行う。減算、近似、浮動小数点、座標の量子化を行わない。入力のAABB有効性検査は呼出側の責任で、kernelは旧Overlapと同じ6個の比較式を実行する。

各入力列は同じ長さN、出力はN以上。byte領域の重なり検査に使うSpan長から、Nは`int.MaxValue / sizeof(long)`以下に制限する。入力と出力のbyte領域が重なる場合も含め、全検査を最初の書込より前に終える。出力の先頭N個だけへ0／1を書き、後続領域を変更しない。戻り値はhit数。入力は変更せず、計算中の割当、辞書アクセス、World／Bodyコピーを持たない。列同士の読み取り共有は許可する。

Scalar、Vector128、Vector256を明示比較する。Autoは実行環境で256→128→Scalarを選ぶ。明示したSIMD幅が利用できなければ診断付きで拒否する。SIMDは2／4件を並べて同じsigned比較を行い、未満の端数はScalarへ戻す。配列の終端を越えてloadしない。入力順の出力とhit数はISA／worker数によらず完全一致させる。

## 所有・JobsとWorldの境界

既存の`Engine.Core.Jobs`を使い、固定区間の入力列と出力sliceを独立Jobへ渡す。coordinatorが入力を固定し、全Complete後に昇順で出力を照合する。共有World、空間tree、witness、Save、event、Island／PGSの演算順へ変更を加えない。Jobsの宣言／Schedule／Completeの費用・割当を含めて測る。

今回のSoAは独立probe所有で、WorldのForkへ永続共有しない。既存treeは疎配置で大量の比較を省いているため、全Body scanのkernelが速いだけでtreeより速いとは判断しない。通常のQuery／broadphaseへ自動採用する前には、既存候補順・filter／容量拒否・tree枝の削減・dirty列更新とcopy-on-writeを含む別の実測が必要である。

## CoreCLR／NativeAOTと共有DLL

同じkernel sourceをCoreCLR probe、NativeAOT probeとNativeAOT共有DLLへCompile Linkする。DLLは`UnmanagedCallersOnly`のpointer／count／status ABIで一度の大きいbatchを受け、入力・結果領域はcallerが所有する。WorldをDLLへmarshalしない。確保・所有・Release APIは追加しない。無効なpointerの可読性まで検査するABIではなく、callerは指定長の有効な領域と実行中の寿命を保証する。

DLL呼出境界は計測範囲に入れる。配列は全経路で事前確保・pinningし、pinningの確保／解除、初回Load／bootstrapは通常scan窓の外へ置く。従って今回のDLL比較は安定bufferを再利用する場合で、都度pinningを含む一般interopの費用ではない。hostとDLLの埋込runtimeのGC／割当counterは別々に取る。両processは実際のISA能力を記録し、NativeAOTのAVX2専用publishはそのTargetを明示して対応CPUでだけ実行する。起動前のCoreCLRによるhardware確認と、AOT内のcompile targetを含むcapabilityを区別する。一般portable NativeAOT、ARM、他OSの認証へ拡張しない。NativeAOT DLLは公式にunload非対応なので、独立probeのprocess終了を寿命の終端とする。既存Console Reload／collectible moduleへ接続しない。

## 最小の確認と測定

入口は`eng/verify-physics-aabb-simd.ps1`。新しい専用OutputDirectoryで`-Action Build`を一度実行し、同じ出力に`-Action Verify -Runtime Both`、`-Action Cost -Runtime Both`を順に実行する。Buildは実hardwareのCoreCLR確認後、両実行版と比較用共有DLLを生成する。実装sourceは13fileの私有mirrorへ固定し、Source／ProductのSHAで照合する。SDK／NuGetをdownload・更新せず、既存工具を使う。NativeAOTのtaskhost通信がsandboxで拒否された場合は、同じpublishを承認済み経路で実行し、その失敗と復旧を記録する。

Scalar参照、signed Int64極値、touch、空・端数、入力列の長さ／出力容量／mode／alias拒否と書込前失敗を確認する。同じ入力のScalar／128／256／Auto、Jobs1／2／4とnative出力全byte・hit数を比較する。AABB専用の変更なので、無関係なGPU／Console／全旧Solver suiteを繰り返さない。

短い通常JIT・自然GCの測定で、64／4,096／65,536件、疎な早期拒否と高hitを分ける。事前packedのscan、AoS→SoAのpacking、pack＋scan、JobsとDLL callを区別し、median／p95／最大、割当、結果hashと実Source／ProductのSHAを記録する。p95／最大は固定内loopの32sample平均call値であり、個々のcallや物理Tickのtail latencyではない。kernel時間を物理Tick全体の改善率に置き換えない。

完了後はtask専用のmirror／build／CLI cacheを削除し、小さい結果、悪化・拒否を含む要約、出所だけを残す。共有.NET／NuGetと他taskの生成物を削除しない。

参考: [.NET SIMD](https://learn.microsoft.com/en-us/dotnet/standard/simd)、[NativeAOT共有ライブラリ・公開entryとunload制約](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/libraries)。
