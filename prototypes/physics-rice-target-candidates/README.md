# static grid・Coverage・鍋guardの個別試作

[実測・採否](../../plans/physics-rice-target-candidates-progress.md)／[比較契約](../../spec/physics-rice-target-candidates-v1.md)。通常採用はSphereAdaptiveのstatic grid SIMDだけ。Coverage二案とguard三方式は私有試作として保持する。

通常版の境界検証入口：

```bash
dotnet <Engine.Physics.RiceProbe.dll> --solver adaptive --shape sphere --ticks 1 --grid-simd-fixtures --output <NEW_DIR>
```

再構成patchの基準は`86fa9c3`時点の通常214 C#／7設定へ[既存runtime-probe.patch](../physics-rice-contact-block-candidates/runtime-probe.patch)を適用した215 C#／8設定。snapshotへ含める通常C#は`src/Engine.Core`、`src/Engine.Physics`、`src/Engine.Physics.RiceProbe`と`tests/Engine.Physics.RiceComparison.Probe`。設定7個は`global.json`、`Directory.Build.props`、`NuGet.Config`と上記4projectのcsproj。全repositoryの他用途sourceを混ぜない。独立した三snapshotへ`target-runtime.patch`を追加し、各々へ`grid-v2.patch`、`coverage.patch`、`guard.patch`の一つだけを適用する。guardの最終fixtureは`guard-fixture-v3.patch`を追加する。候補のflagは全て既定OFF、runtime入口が`--feature grid|coverage-known|coverage-symmetric|guard-l2|guard-planar|guard-both`で有効化する。各候補を一つのDLLのOFF／ONで比較し、異なる候補DLLの絶対時間を直接比較しない。

最終採用版はこのcommitの通常216 C#／7設定を新snapshotへコピーし、同じ`runtime-probe.patch`→`target-runtime.patch`→`adoption-runtime.patch`の順で適用する。最後のpatchは、私有flagの初期化を通常版の`sphereGridSimdEnabled = (feature == "grid")`へ対応させ、通常既定ONの同じDLLをOFF／ONで比較可能にする。`build.py freeze final-grid`→`build.py build final-grid runtime`→`build.py build final-grid focused`→`bench.py final-grid grid final-grid`。通常版のfixture名は`--grid-simd-fixtures`。この入口を含めた217 C#／8設定も凍結sourceと全byte一致を確認した。

- `build.py`：source freeze、offline restoreとmanaged Release Build。runtime製品を先に作り、focused製品はその正確なPhysics／Core DLLを参照する。Probeだけの変更は数値closure不変を照合した上で既存runtime製品を再利用できるが、その記録を残す。
- `bench.py`：各featureの独立process ABBA、元W09を保持したwarm32→元入力reload→measured32、全Save gzip、自己Replay32／Load16、29統計とwork42／17／7、独立499,500pair＋鍋／床oracleを保存する。
- `grid-cost/`、`cost-build.py`：exact grid-v2 runtime DLLを参照するmanaged観測consumer。全Stepから得た64配置をfull Saveで照合し、同じ配置へ8 ABBA rounds、各mode512call／入力を実行。これはgrid.Build／origin copy／collector込みの局所時間であり、全Step時間ではない。
- `final-grid-cost/`、`final-cost-build.py`：診断時計を除いた通常採用版の正確なDLLで同じ局所比較を再確認する。
- `results.json`：個別比較の集計。全計測原本をGitへ含めないため、対象phase・仕事量・品質・GC・軌道差と最終採用版の結果を残す。

今回のdriverは実行した定数とコードを保持する。再実行時はコピーしたdriverの`ROOT`／`RAW`／`REPO`／`SDK`、grid-costの入力・expected trace・参照DLL pathを**新しい**場所へ直す。先に`baseline-configs-template.json`を新RAWの`baseline-source-manifest.json`へコピーする。freezeはこの7設定のpathを読み、各snapshotの実bytesからhashを作る（template自体は数値baseline認証ではない）。`build.py freeze <snapshot>`、`build.py build <snapshot> runtime`、`build.py build <snapshot> focused`の順で実行し、`bench.py <snapshot> <feature> <group>`を呼ぶ。出力とmanifestは既存のものへ上書きしない。Buildと時間測定は同時実行しない。

私有fixtureの入口は`--grid-target-fixtures`、`--coverage-leaf-fixtures`、`--bowl-target-fixtures`。通常版とは別のProbeなので、`--solver adaptive --shape sphere --ticks 1 --output <NEW>`も指定する。grid-v1は例外捕捉の試験不備、guard-v1／v2は狙ったproofへ到達しない配置の失敗を保持した。最終guard-v3は受理済み二Step後に近いbodyだけを現在の鍋底へ再配置し、遠いbodyのRICE_POSITION拒否・公開状態保持・外部修復は通ったが、同じ拒否Stepで新proofへ到達する条件はv3も全9件で不成立だった。条件は緩めず未確認として残し、guardは通常採用しない。

原W09は`artifacts/physics-rice-scan-cloud-20261011/baseline-before-first|second/final.rice.bin`。rawはignored `artifacts/physics-rice-targets-cloud-20261015/`、私有source／製品は`/workspace/.cache/llmge-rice-targets-20261015/`。fresh cloneだけでは原W09・traceを取得できない。SDK、package cache、製品DLL、測定原本はpushに含めない。
