# NativeAOT・固定予測基準・保存幅の候補

[結果・全32run](../../plans/physics-rice-frame-aot-progress.md)／[契約](../../spec/physics-rice-frame-aot-v1.md)。基準`32567b2b612a50446553d9b3c59bdce8b705298c`（数値sourceはb528705）。全案の通常採用を見送り、固定frameの走査削減を次の検討へ残す。通常compiled source214／設定7を維持する。

各候補は**別の基準checkout**へ次の順で`git apply`する。Native、frame、幅v1／v2を一つの性能候補へ合体しない。

| 候補 | 適用順 | snapshot C#／設定 |
| --- | --- | ---: |
| 固定frame＋focused入口 | fixed-frame.patch | 216／7 |
| 幅v1＋focused入口 | warm-width-v1.patch | 216／7 |
| 幅v2＋focused入口 | warm-width-v1.patch → warm-width-v2.patch | 216／7 |
| Native／CoreCLR型付き入口 | runtime-probe.patch | 215／8 |
| 固定frame型付き入口 | fixed-frame.patch → runtime-probe.patch → fixed-frame-runtime.patch | 217／8 |
| 幅v1型付き入口 | warm-width-v1.patch → runtime-probe.patch → warm-width-runtime.patch | 217／8 |
| 幅v2型付き入口 | warm-width-v1.patch → warm-width-v2.patch → runtime-probe.patch → warm-width-runtime.patch | 217／8 |

全7snapshotのC#／設定byteを凍結manifestに照合して再構成を確認した。型付き入口projectは`tests/Engine.Physics.RiceRuntime.Probe/Engine.Physics.RiceRuntime.Probe.csproj`、元W09を`--input FILE --output NEW_DIR --label LABEL`で渡す。fixed-frame入口は`--fixed-frame true`、幅入口は`--warm-width true`。flagは全Load／Replay／Loadsuffixへ設定する。品質／各自の厳密再現を緩めず、旧algorithmとのSave／work差は外部crossに残す。

focusedはReleaseの`src/Engine.Physics.RiceProbe/Engine.Physics.RiceProbe.csproj`をbuildし、次の入口を使う。frame／幅はprivate flag=falseが通常状態の試作なので、focused以外の普通のRiceProbe起動だけでは新policyを有効にしない。

```text
--solver adaptive --shape sphere --ticks 1 --fixed-frame-fixtures --output NEW_DIR
--solver adaptive --shape sphere --ticks 1 --warm-width-fixtures --output NEW_DIR
```

[cloud-runtime-restore.sh](cloud-runtime-restore.sh)→[cloud-runtime-build.sh](cloud-runtime-build.sh)は今回のNative＋managed製品の正確なbuild command。NativeAOTはlinux-x64／GCC／AVX2で、CoreCLR版もAVX2使用をreportで確認する。成功時のpublishにはILLink TaskHost用local socket IPCを使える実行環境が必要。AOT互換解析は有効のまま。通常repoのSDK／GC／PGO設定へ変更を加えるrecipeではない。

[cloud-fixed-frame-build.sh](cloud-fixed-frame-build.sh)／[cloud-warm-width-v1-build.sh](cloud-warm-width-v1-build.sh)／[cloud-warm-width-v2-build.sh](cloud-warm-width-v2-build.sh)も各候補の正確なmanaged build commandを保存する。これらのsource／build／outputは今回のcloud絶対pathなので、再現時は別のNEW rootへ置き換え、既存製品・原本を上書きしない。project-local artifacts／lockを使用し、元repoのlockを書き換えない。

[runtime-bench.py](runtime-bench.py)はrootの全ABBA orchestration・lossless full byte比較そのもの。引数`native`／`frame`／`width`／`width-v2`。凍結source manifest・元入力hashの照合、元bytesを保持したwarm32→measured32、全結果保持、同candidate a／b strictを行う。manifestと元W09はignored local原本であり、このpatch bundle単独に保存入力・測定値の原本は含めない。再実行はROOT／RAWと元入力pathを新rootへ設定し、対応manifestを生成してから行う。

[diagnostics](diagnostics/Program.cs)は凍結frame-runtime Physics／Core DLLだけを参照する別typed tool。`FrameDiagnostics.csproj`の2HintPathを対象製品へ設定してRelease buildし、`--input FILE --output NEW_DIR`で全32Tickのprivate receipt counters／Save SHA／public work／saved幅を出す。双方の計時を無効にし、authority保持と実測traceの一致を確認する。reflection JSONを使うdiagnosticだけIsAotCompatible=false、実測engine／Runtime ProbeのAOT解析を無効にしたものではない。時間比較にこの別toolの結果を混ぜない。

SDK・cache・DLL・raw traceをGitへ含めない。二窓の品質／再開とfocusedは合格したが、一般scene／Windows／他ISA・OS／長期64Hzや、旧algorithmとの全入力軌道一致は未認証である。
