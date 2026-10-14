# 米の処理負荷を細分化する計測入口

[結果](../../plans/physics-rice-load-audit-progress.md)／[計測範囲と解釈](../../spec/physics-rice-load-audit-v1.md)。これは二W09のSphereAdaptive full Stepを調べる診断用sourceで、最適化の採用patchではない。通常214 C#／7設定は89bc556と同一のまま。

- `load-detail.patch`：凍結した旧scalar＋型付き入口へprivate時計／counterを追加。216 C#／8設定、実compile195。56観測long＋dt scratch1、追加配列payload3,738,552bytes。元数値処理を変えず、全Save／公開統計・仕事量で照合する。**他solverのStepやfocused helper直呼出しには使わない**：この計測入口以外では診断配列を初期化しない。
- `adaptive-reasons.patch`：別の旧scalar＋型付き入口へ、既公開CCD診断のAdaptive hooksと分離証明候補counter2を追加。216／8、実compile195。通常版の診断がAdaptiveの理由を記録しないため作成した計測専用版。guard／dt／Save／公開workを変更しない。
- `audit-runs.py`：今回実行したdriverそのまま。`current`／`detail`の二入力順逆4run、warm32→元入力再Load→measured32、全Save gzip／29統計・work42／17／7と自己Replay32／Load16。診断時間は通常時間へ混ぜない。
- `build.py`：新しい私有sourceをfreeze／buildする補助。今回の正確な実行commandsとBuild logsはignored原本に保持。既存run・snapshotへ上書きしない。
- `reason-grid/`：最終版のmanaged観測consumer。`RicePhysicsProduct`を`adaptive-reasons.patch`製品へ指定してBuildする。Physics／Coreを再compileせず参照し、元入力から32Stepを計時無しで進め、`current-a-<window>`の全Save byte・全公開統計／workと照合する。実際の最後のstatic gridの`pairOrigin`から旧順rosterを再構成して一致を検査し、4件batch対象量／接触成分／分離margin候補／拒否理由を保存する。Reflection consumerはIsAotCompatible=false、Physics本体の解析設定は維持。

再現は新しいcache／artifacts名を使う。新しい通常214 C#／7設定のsnapshotを三つ作り、各々に[既存runtime-probe.patch](../physics-rice-contact-block-candidates/runtime-probe.patch)を適用して旧scalar入口を作る。`detail`には`load-detail.patch`、`reasons-v2`には`adaptive-reasons.patch`を追加する。同名pathで基準／候補を混ぜず、source hashをfreezeしてからBuildする。

```bash
export RICE_LOAD_AUDIT_ROOT=/workspace/.cache/llmge-rice-load-audit-NEW
export RICE_LOAD_AUDIT_RAW=/workspace/LLMGameEngine/artifacts/physics-rice-load-audit-NEW
python3 prototypes/physics-rice-load-audit/build.py freeze baseline-runtime
python3 prototypes/physics-rice-load-audit/build.py build baseline-runtime
python3 prototypes/physics-rice-load-audit/build.py freeze detail
python3 prototypes/physics-rice-load-audit/build.py build detail
python3 prototypes/physics-rice-load-audit/build.py freeze reasons-v2
python3 prototypes/physics-rice-load-audit/build.py build reasons-v2
```

`audit-runs.py`は実行時の絶対ROOT／RAW／SDKを残しているので、新しくコピーしたdriverの定数を上のNEW pathへ変更して使う。driverへ製品DLLを引数として渡す：`python3 <new-driver.py> current <baseline-runtime/product/Engine.Physics.RiceRuntime.Probe.dll>`、完了後`detail <detail/product/...dll>`。同時のBuild／engine実行を避ける。

観測consumerは`dotnet build reason-grid/ReasonGrid.csproj -c Release -p:RicePhysicsProduct=<reasons-v2/product> --artifacts-path <new-build> -o <new-product>`を使い、`dotnet <new-product/Engine.Physics.RiceLoad.Diagnostics.dll> --input <W09> --expected <NEW/current-a-first> --output <NEW/reasons-grid-v2-first>`、secondも同様。新たなRestoreはローカルcacheをsourceへ指定する。正確な実行flagsは原本の`*-build-commands.json`を参照。

原W09・lossless trace・製品・baseline manifest・全計測結果はこのworkspaceのignored `artifacts/physics-rice-load-audit-cloud-20261015/`と`/workspace/.cache/llmge-rice-load-audit-20261015/`に保存した。入力は既存`physics-rice-scan-cloud-20261011/baseline-before-first|second/final.rice.bin`、SHAは結果資料に記載。fresh clone単独ではこれらの入力を取得できない。SDK／package cache／DLL／rawはGitへ含めない。
