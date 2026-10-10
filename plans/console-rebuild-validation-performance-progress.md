# Console再ビルドの入力検査・工具準備の削減

2026-10-06。`0b31c93`から別branch `codex/console-rebuild-validation-speed`で実施。ConsoleのゲームAPI・保存schema・候補交換・完全状態保持は変更しない。

## 実装

- NativeAOTの工具探索が正常なら、実fingerprintを持つ入力GraphをBuild前に1回観測する。工具探索が失敗した場合は、従来のunsupported／compiler path判定をbootstrapや元工具errorより先に行う。Build後の独立Graphは維持する。
- 製品と中間物の並列検査は、全fileの列挙・祖先／全entryのreparse拒否・Ordinal順・全bytes SHA256を.NET側にまとめる。最大4 worker、失敗時の全stream解放、TopLevelOnlyでも除外subtreeのlink拒否を維持する。Build前後・製品移動前後の別観測を統合しない。
- Candidateは全file名を先に確定し、保持read handle上で一度hashし、そのhandleでmirrorへコピーする。mirrorの不要file削除のための一覧は名前だけ観測する。Candidate／Mirror／wildcardの後照合は維持する。
- adapterのNativeだけ、scope内に`native-environment.json`を保存する。Root・全環境値・Native helper／設定のhashで分離する。再利用時は従来のinherited-checked検査に接続し、現在のVS選択・工具全bytes・library等のdirectory metadataを再照合する。無効な保存値は元の環境で再探索する。Build時の工具read lockと前後照合は維持する。library全bytesの新しい認証とはしない。
- 工具検査の一時環境は未定義／空文字／非空を区別して復元し、Build入力Graphへ保存値の環境を混入させない。工具snapshotはknown profileとpath受理後だけ保存する。通常CLIの新optionは既定off。
- schema 1のreceiptへadapter各段階、Native準備／preflight／入力Graph回数／工具環境のoriginを追加する。重なる内訳を合算しない。Gravity同instance memory hitのreceiptは以前のattemptなので、今回のphase内訳として扱わない。

## 計測

最終値は`comparison-v2/report.json`。変更前は0b31c93の算法にタイマーだけ追加した3helper、変更後は最終3helper。実Console frontendと固定SDK／Release／win-x64／warm NuGet。同一PCでNative3交互反復、Gravity CoreCLR単回。各case中helperを固定し、715個の列挙Source／frontend前後SHAと実adapterのSource／製品照合を確認する。全依存閉包／他PC／一般性能の認証ではない。helper切替の影響でinitialはcold/hitが混ざるため性能比較に使用しない。旧88d3d69直接Build比較とも分ける。

|操作|変更前|変更後|観測|
|---|---:|---:|---|
|Walk NativeAOT・同Source|6.253秒|3.581秒|3交互反復中央値、42.7%短縮|
|Walk NativeAOT・Source変更|24.599秒|20.405秒|3交互反復中央値、17.0%短縮|
|Walk NativeAOT・Compile失敗後retry|6.181秒|3.401秒|3交互反復中央値、45.0%短縮|
|Gravity CoreCLR・Source変更|12.767秒|11.420秒|単回、10.6%短縮|
|Gravity CoreCLR・同instance同Source|1.553秒|1.604秒|単回、3.3%悪化|

Native changedの範囲は変更前23.107〜25.018秒、変更後19.368〜21.037秒。Build中央値13.614→12.471秒と、非Build部分10.395→7.934秒を分ける。入力検査3.921→1.158秒、内訳の工具準備2.195→0.249秒、preflight0.889→0秒。Publicationは3.673→4.072秒、ProjectStateは2.179→2.633秒と悪化しており、全内訳を改善済みとしない。個別中央値の合算は全体中央値にならない。

全Native phaseの工具originはchecked-snapshot。最初の工具探索・保存費用を含むcold改善ではない。Gravity memory hitの追加検査は残り、今回短縮済みとしない。全Raw receipt／logsと各caseの実helper SHAをartifactに保持する。

## 検証

- `acceptance-v1/report.json`: Sample Walk／GravityGate、生成SDK2種、両Runtimeの24case・216検査passed。変更SourceのRestore 0、同Sourceと別frontend PIDで再利用、Compile失敗後retryを確認。Physicsでは実CPU RunnerのPID／epoch更新・完全Game／Source保持・旧live Runnerの失敗時保持を確認。GPU／UIの再受入ではない。
- `generic-final/report.json`: 通常CLIの新option既定offで24検査・14case passed。差分Compile／依存変更・mtime保持破損・Restore不完全・source race・旧製品保持・unsupported fallback、Native実exeとcache hitを確認。
- `adapter-final/report.json`: 8検査passed。Windows環境名alias／値変更、宣言／予約名／祖先設定拒否、両Runtimeのcompiler path上限をMSBuild前に拒否。
- `scanner-v2/report.json`: 34検査passed。独立22fileのfull／top manifest、Unicode／hidden／system／read-only／空file・mtime保持変更、root／nested／ancestor junction拒否、worker失敗後／正常後の全handle解放・retry。
- `native-failure-final/report.json`: Build 0の4case・26検査passed。bootstrap候補と任意工具errorに対するunsupported／path判定の優先順と、元errorの保持、lock解放、env不変。
- `native-snapshot-shape-final/report.json`: 新pwshの13case・controller17＋worker169＝186検査passed。実read-only discoveryと保存／復元、未定義／空／非空、JSON／key／SHA／decoded state／fingerprint／空配列schema・SHA拒否、child-only VS／tool hashの模擬変更と元error、RequireExistingStateのcmd 0を確認。実工具／packageは変更していない。旧11caseのnative-snapshot-final（156検査）も保持。

性能測定の3helperは統合検査まで同じSHA。最終reviewでmalformed schema／SHAの空配列をscalar型で拒否する2行を追加した。`comparison-v2/final-helper`との差はこの形状guardだけで、測定はwell-formed snapshotに限る。形状修正後は上記13caseと実Nativeの`shape-native-base`／`shape-native-hit`を実行し、両report passed。別frontend PIDの再利用は3.807秒、Restore／Build 0、工具origin checked-snapshot、入力Graph 1回を確認した。全24case matrixを繰返した認証とは分ける。

## 観測・失敗を保持

- `comparison-v1`はGraph／列挙改善までの中間版。Native changedは23.980→24.884秒の中央値で、全体改善を確認できなかった。Input 4.052→3.507秒、ProjectState 2.715→2.233秒の削減と、Build 13.203→14.621秒の揺れを分け、最終版と合算しない。
- `profile-after-v2`では保存工具環境の検査自体は約0.24秒まで短縮したが、未定義の3環境変数が空文字に変わった。input keyが変わり、sameでBuild 19.285秒を再実行した。probeのstatusはpassedだが、同Source高速化の成功結果として扱わない。欠損変数を明示削除して復元する修正後の`profile-after-v3`はsame cache hit／Build 0、3.464秒。
- 最初のscanner-v1は既存の手動fixture directoryと重なり実行前に拒否された。上書きせず、新規scanner-v2で検証した。

- native-snapshot-v1はfixtureの環境一覧がPath／PATHの同canonical名で衝突して実検査前にfailed。重複tupleと件数を保持するordinal一覧へ修正。v2は工具SHAのstubが1要素配列をstringへ展開して適用されずfailed。実工具は不変で、stubの配列保持と適用数検査を修正したv3は11case passed。後続checked native-snapshot-finalも独立した成功結果。
- 最終reviewの`schema=[]`／`sha256=[]`拒否漏れは、PowerShellの比較結果が空arrayになる問題。schemaはscalar integer、SHAは64hex stringを検査する2行を追加し、shape-finalの実拒否／再探索と元env保持を確認。任意製品のfalse hitを観測したものではない。

## 再現・残務

```powershell
pwsh -NoProfile -File eng/verify-console-build-cache.ps1 -OutputDirectory artifacts/console-build-new -Native -Sdk
pwsh -NoProfile -File eng/verify-build-product-cache.ps1 -OutputDirectory artifacts/console-generic-new -Native
pwsh -NoProfile -File eng/verify-console-build-adapter.ps1 -OutputDirectory artifacts/console-adapter-new
pwsh -NoProfile -File eng/verify-console-build-validation.ps1 -OutputDirectory artifacts/console-validation-new
pwsh -NoProfile -File eng/verify-console-build-native-failure.ps1 -OutputDirectory artifacts/console-native-failure-new
pwsh -NoProfile -File eng/verify-console-build-native-environment.ps1 -OutputDirectory artifacts/console-native-env-new
```

Nativeの変更後も全体AOT compile/linkが残る。初回cache準備、Gravity memory hitの追加検査、一般MSBuild解析、cache容量回収、他PC／Target、GPU／UI、全旧suite／clone／CI／正式保存点は別工程。今回の局所的なtool／file検査短縮を、全Native cold Buildや全Sceneの保証としない。
