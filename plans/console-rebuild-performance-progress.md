# Console内のゲーム再ビルド高速化

最新の追加工程は[入力検査・工具準備の削減](console-rebuild-validation-performance-progress.md)。以下は0b31c93までの実装・測定履歴として保持する。

2026-10-06。「Console内のゲーム再ビルドの高速化」に対応する。前工程`88d3d69`から`codex/console-rebuild-speed`を分けた。実装範囲はBuild準備と製品コピーで、ゲームの保存形式・状態移行・描画APIは変更しない。[契約](../spec/console-build-cache-v1.md)を参照する。

索引と長期計画の§11、104週計画W23〜28を確認した。再CompileとRunner交換の状態保持に関する改善であり、W28全受入・100 Build・他Targetを完了したと扱わない。

## 実装

`DevelopmentBuild`と`PhysicsDevelopmentBuild`が、既存のattempt Sourceを保存した後、専用adapterへ候補を渡す。Original project・Runtime・Restore方式ごとに固定mirrorと内容依存cacheを維持する。ゲームSourceだけの変更では同じCompile入力パスを使い、変更projectとその参照元だけを再Compileする。GravityGateのLocked restore、PhysicsのPrivateOffline restoreを分離し、既存のlock書込み方針を維持する。

固定Source binding TargetのXML全構造を認証し、候補の実SHA256を持つidentityをmirrorに生成する。固定Content wildcardの全一覧・bytes、参照、設定・SDK工具・環境・Native工具も検査する。mtimeだけによる再利用はしない。元Candidate・既存receipt・SourceScopeは従来の場所と意味を保つ。

製品はgeneric cacheが受理した固定manifestを使い、各attemptの新しいproductsへ最大4 workerでコピーする。全file集合・長さ・SHA256を検査し、コピー先の排他handleを全workerと前後のtree検査終了まで保持する。P6のproducts-manifestも固定manifestを転記し、変更済み製品を新しいhashで追認しない。

CoreCLRのBuild前Graphを3回から1回、NativeAOTを3回から2回へ整理した。Nativeの工具bootstrap前検査、260文字のCompiler出力path検査、Build後の独立Graph照合を維持する。通常CLIの新option既定はoffのまま。

CoreCLRの同じ`DevelopmentBuild` instanceでは、元のmemory hitを維持する。Source・工具・祖先設定・環境・製品を再照合し、hit直前にもSourceと検証keyを確認する。nullと空overrideを区別し、適格なcache経由の成功だけを登録する。Physics、別frontend PID、NativeAOTは持続cacheの全製品検証とattemptへのコピーを行う。

## 測定条件

Windows x64、固定.NET SDK 10.0.401／Runtime 10.0.12、Release win-x64、warm NuGet、排他Buildで確認した。Build呼出しwallにはstaging、入力検査、PowerShell起動、必要なRestore／Compile、製品検証・コピーを含む。Runner起動・状態復元・GPU表示の時間は含まない。

変更前frontendは`88d3d69`のConsole Source snapshotへ診断probeだけを追加し、現在と同じengine参照に接続した。診断probeは実Console builderを呼び、元Source・同Source・実logic変更・意図的Compile失敗・修復retryを測る。比較用frontendはCoreCLRであり、ゲームRuntimeをCoreCLR／NativeAOTに切り替える。

最終の`artifacts/console-rebuild-speed/comparison-v2/report.json`は10case passed、測定前後のSource／frontend製品1,326fileのhash一致（`inputsUnchanged=true`）。これは列挙した入力の前後照合であり、独立した全依存閉包監査ではない。初期の`before-walk-core-1`、中間の`comparison-v1`とは合算しない。

|対象・条件|変更前|変更後|比較の範囲|
|---|---:|---:|---|
|Walk CoreCLR・同Source|10.757秒|3.799秒|3交互反復中央値、約64.7%短縮|
|Walk CoreCLR・Source変更|11.178秒|10.824秒|3交互反復中央値、約3.2%短縮|
|Walk CoreCLR・Compile失敗後の修復retry|11.562秒|2.893秒|3交互反復中央値、約75.0%短縮|
|Walk NativeAOT・同Source|22.129秒|5.893秒|単回観測、約73.4%短縮|
|Walk NativeAOT・Source変更|21.582秒|29.696秒|単回観測、約37.6%悪化|
|Walk NativeAOT・修復retry|22.406秒|5.742秒|単回観測|
|GravityGate CoreCLR・同instance同Source|0.121秒|1.350秒|単回観測、追加検査で悪化|
|GravityGate CoreCLR・Source変更|11.265秒|10.684秒|単回観測|
|GravityGate CoreCLR・同instance修復retry|0.122秒|0.520秒|単回観測、追加検査で悪化|

CoreCLRのSource変更は変更前10.217〜11.565秒、変更後10.411〜20.786秒で、中央値の小幅改善を一貫した高速化の保証としない。同Sourceの改善と、Source変更時の実Compile／検査コストを分ける。Native変更時はRestore 0、helper全時間29.089秒のうちBuild 11.856秒で、検査・保存等の残る時間が大きい。追加の測定で成功結果へ置き換えず、悪化を次の優先Backlogへ残す。

比較probeの`initial`はcache hit／missが混在するのでcold Build比較に使わない。別の正しさrun `acceptance-v6`のcache miss初回は、warm NuGetのWalk CoreCLR 24.526秒／NativeAOT 36.442秒、GravityGate CoreCLR 39.360秒／NativeAOT 41.724秒。固定mirrorとcacheの初回作成費用であり、初回短縮の証明ではない。

## 正しさ

`acceptance-v6/report.json`は環境名正規化と重複Graph整理後、実装凍結後の24case・216検査passed。v5の24case・216検査passedも保持する。Walk／GravityGateと生成SDK2種の実builder、両ゲームRuntime、Source変更、Compile失敗とretry、別frontend PIDの再利用を確認した。Physicsでは実CPU RunnerのPID・epoch更新、完全Game保持、失敗時の旧live Runner保持、Step後retryとexact Source identityを確認した。全8組の変更SourceではRestore 0、fresh-hitではRestore／Build 0。Gravity／生成Gravityはbuilderの確認で、GPU／画面再表示とは分ける。

`generic-regression-v3/report.json`は重複Graph整理後、23検査・12case passed。v2の環境名修正後の23検査・12case passedも保持する。通常CLIのCompactPaths既定offのまま、差分Compile、依存変更、mtime保持破損、Restore不完全、失敗時旧世代保持、未知入力fallbackを確認した。修正前のv1も保持する。`adapter-v1/report.json`は追加Target・変更されたhash algorithm・大小文字を変えた予約名・Candidate祖先設定の4拒否検査passed。Candidateを変更せず、Build前にunsupportedを返す。

`adapter-v3/report.json`は8検査passed。旧4拒否、WindowsのPath／PATH名差が同key・値変更が別key、CoreCLR／NativeAOTのCompiler path超過をMSBuild前に拒否する2検査を確認した。bootstrap／compiler／productsを作らず、Nativeの工具検査より前に拒否する。全環境値の検査を維持し、Unixのcaseは変更していない。v1の4検査・v2の6検査も保持する。

`extra-v1/report.json`は25検査passed。Mutable CoreCLR、Controller CoreCLR／NativeAOTの実builderとfresh-process hitを追加確認し、Controllerの長い出力パスもBuildできた。Controller NativeAOTは実exeを起動して引数拒否exit1を確認したが、Controller状態／GPUの再受入ではない。追加の無作用Targetを持つWalk fixtureではadapterがunsupportedを返し、実Console callerが旧直接Buildへ戻って成功した。

`copy-safety-v1/evidence/report.json`は実frontendのprivate copy関数を呼ぶ19検査passed。小file完成・大fileコピー継続中の書込みとrenameを3回とも共有違反32で拒否した。14file・201,326,617bytesの全manifest hash一致、正常終了・不正固定SHAによる失敗後の全source／target handle解放、frontend DLL／runtimeconfig／depsの前後一致を確認した。ビルドを追加せず、実製品コードを検査した。

## 失敗履歴

- `comparison-v1`は実行・前後入力一致の検査passedだが、性能はWalk CoreCLRのSource変更中央値14.547→15.434秒、NativeAOT単回26.902→31.681秒、GravityGate CoreCLR単回12.161→12.695秒と悪化した。この観測を受けて重複Graphを整理した。最終v2は変更後の独立runで、v1を削除・合算していない。最終v2にもNative変更時とGravity memory hitの悪化が残る。
- `frontend-build-v1`のBuild用`--locked-mode`誤指定、v2のNuGet audit endpoint未取得、v3の既存DebugConsole development lockとPhysics参照の不一致を保持する。検証frontendは既存Physics同様のprivate offline/no-lockでBuildした。共有dependency lockは更新していない。
- `walk-core-v1`は固定CoreCLR guard未認証によるfallbackと長いcache pathのMSB3030を保持する。厳密なguard認証とadapter専用compact pathを追加した。
- `acceptance-v2`のfresh-hitは、同じmirror manifestでもinput keyが異なりRestore／Buildを再実行したためfailed。細分key診断が旧runにないので原因未特定。後続成功を原因解決の証明としない。診断は環境値を出さず名前とhashを残す。
- `acceptance-v3`はWalk両Runtimeとfresh-hitまで通過した後、Gravityの`DEV_BUILD_SOURCE_CHANGED`でfailed。同時の実装編集を既存のbroad SourceFiles前後照合が検出した。実装凍結後のv4を別runとして扱う。
- `acceptance-v4`はSample両RuntimeとSDK Walk CoreCLR本体まで通過し、SDKのfresh-hitが余分に再Buildしてfailed。診断の唯一差は環境名Path／PATHで値hash・global入力・mirrorは一致した。Windowsのcase-insensitiveな名前をraw caseでkeyへ含めていたことを特定し、PSとCoreCLR memory keyをWindows名正規化＋Ordinal順へ修正した。v2は診断がないため同じ原因と断定しない。

## 再現と残務

```powershell
pwsh -NoProfile -File eng/verify-console-build-cache.ps1 -OutputDirectory artifacts/console-build-new -Native -Sdk
pwsh -NoProfile -File eng/verify-console-build-adapter.ps1 -OutputDirectory artifacts/console-adapter-new
pwsh -NoProfile -File eng/verify-build-product-cache.ps1 -OutputDirectory artifacts/console-generic-new
```

未知Target／Import／動的入力・追加祖先設定・固定参照外・変更されたSource binding・予約名・長過ぎるpathは従来Buildへfallbackする。cache外のdotnet、helper／pwsh不在も同じ。Compile失敗や整合性失敗は候補失敗とし、旧Runner・旧製品を保持する。SDK名のunderscoreは現在のgeneric Assembly制限によりfallbackする。

最優先の残務はNativeAOTのSource変更時の検証・保存コストと、GravityGate CoreCLRのmemory hitに追加した工具／設定／環境検査のコスト削減。完全な入力・製品照合を維持して内訳を測る。初回cache準備・全Native cold Compile、一般MSBuild解析、任意SDK名・独自Targetのcache対応、容量回収、他PC／Target、GPU／UI操作、全旧suite・新規clone／CI・正式保存点は別工程。前工程のCLI publication時間と今回のConsole時間を連続した同条件比較として合算しない。
