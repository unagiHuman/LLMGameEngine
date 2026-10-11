# AABB collector の局所比較

[予測共有・SIMDの結果](../../plans/physics-rice-simd-progress.md)。独立CoreCLR Probeで、同一製品・同一Worldの計測付きscalar／AVX2 collectorを比較する。EngineへのProjectReferenceはない。SDKは10.0.401。

```sh
/path/to/dotnet-10.0.401/dotnet restore tests/Engine.Physics.RiceBounds.Probe/Engine.Physics.RiceBounds.Probe.csproj --artifacts-path /tmp/rice-bounds-build -p:NuGetAudit=false -p:RestorePackagesWithLockFile=false -p:RestoreLockedMode=false
/path/to/dotnet-10.0.401/dotnet build tests/Engine.Physics.RiceBounds.Probe/Engine.Physics.RiceBounds.Probe.csproj -c Release --no-restore --artifacts-path /tmp/rice-bounds-build -o /tmp/rice-bounds-build/product
/path/to/dotnet-10.0.401/dotnet /tmp/rice-bounds-build/product/Engine.Physics.RiceBounds.Probe.dll --product /path/to/engine/product --input /path/to/W09.bin --output /path/to/new-run
```

W09を公開Loadし、Step(true)を1回だけ時計外で実行する。残った実初回sweepを元のminX／Body順へ整列し、その同じgeometryで各32回warm・各128回測定する。先行順は交互。閉delegate呼出し、SoAコピー、境界検査、membership、append、collector counterは時計内。整列、pairCount／membership reset、Save、全29統計・出力照合は時計外。各callの候補prefix、membership、added／needsReplay／成功を比較し、Save・統計・geometry／順序の不変も検査する。

両経路とも現製品の計測付きcollectorで、scalar(false)にはScalarTests加算も含まれる。旧23dbc2b scalar製品との直接比較ではなく、sort・予測生成・tree query・物理全Stepの時間も含まない。全体の品質・64Hz・高速化率は[全Step比較](../Engine.Physics.RiceComparison.Probe/README.md)で別に確認する。

reportは入力・DLL・harness・sweepのSHA、AVX2有効性、128個ずつのwall／thread CPU／割当／自然GC／work、mean／median／p95／maxを記録する。Linux x64のthread CPUはCLOCK_THREAD_CPUTIME_IDを使い、非対応環境はnull、native時計エラーはfailed。tiering／PGO／GC／affinityは変更しない。時計外の検証割当によるcache／GCへの影響は残る。非AVX2環境のsimd(true)はscalar fallbackで、SIMD利益の測定とは扱わない。
