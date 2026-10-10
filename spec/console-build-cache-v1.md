# Console内のゲームBuild cache v1

2026-10-06。既存のConsole候補交換を維持し、Build準備を永続化する。公開ゲームAPI／保存schema／GPU実行は変更しない。

## 適用範囲

`DevelopmentBuild`（GravityGate／生成SDK）と`PhysicsDevelopmentBuild`（Walk／Mutable／Controller／生成SDK）が、`eng/private/development-build-cache.ps1`へ候補を渡す。対象は固定Sample／SDKの既知の宣言、CoreCLR／NativeAOT、Release・win-x64。通常CLIのcacheとは別の`.cache/console-build`を使用する。

Original projectのパス・Runtime・Restore方式をscopeとし、同scopeの固定mirrorでBuildする。各attemptの原本Source、Project、products、既存receiptは従来の場所に残す。同一Sourceは製品の完全manifest検査後にRestore／Buildを省略する。Source変更では既存のproject別内容依存cacheを使う。mtimeには依存しない。

CoreCLRの同じ`DevelopmentBuild` instanceに限り、Source・固定SDK工具・祖先設定・全環境・製品manifestを再照合して、以前のattemptを再利用する。hit直前にもSourceと検証keyを照合する。nullと空overrideを区別し、adapterが適格と認めた成功だけを登録する。別frontend PID・Physics・NativeAOTは持続cacheを検証して各attemptへコピーする。

## Source識別子と宣言

固定`BindDevelopmentCompiledSource`／`BindPhysicsCompiledSource`のXMLを属性・子要素・文字列まで検査し、候補のSHA256から同じnamespace・定数を持つ`DevelopmentCompiledIdentity.g.cs`をmirrorに生成する。元Targetをmirrorから除去し、通常のCompile入力に含める。候補の予約名はWindowsの大小文字同一視で拒否する。

固定の一階層Content wildcardは完全なfile一覧へ展開し、Linkの意味を維持する。一覧・全bytesを前後照合し、fileのread lockを保持する。固定engine参照はmirrorからの相対パスへ変換する。既知の`EnableGameDevelopment=true`既定値だけを除去し、commandからtrueを指定する。Original／Candidate／Mirrorの追加祖先設定を拒否する。

固定SDKの`RejectUnsupportedBuild` guardは、指定engine project・XML・SDK条件を厳密に限定して認識する。他のTarget／Import／動的入力などは、Buildを実行する前にunsupportedを返す。呼出側は従来の直接Buildへ戻る。Compile失敗・整合性失敗はfallbackせず、旧Runnerを保持する。pwsh不在時も直接Buildを使う。

## Restore・工具・製品

GravityGateは既存Locked restoreを維持する。Physicsは既存のPrivateOfflineを維持し、lock書込みなし・workspace package cacheのみをsourceに指定する。両方式のkey／stateを分離する。NativeAOTは既存の固定工具環境・fingerprint検査を使用する。

環境変数の値はすべて入力keyへ含める。Windowsだけ名前を大文字へ正規化してOrdinal順に並べ、同じ意味の`Path`／`PATH`差で再Buildしない。Unixでは名前の大小文字を維持する。正規化versionで旧stateを隔離する。診断は名前・値のSHA256とglobal入力fileのSHA256を保存し、環境値を出さない。

adapter専用CompactPathsでWindowsの長い出力パスを避ける。通常CLIの既定pathは変更しない。範囲を超えるパスはunsupportedとして直接Buildへ戻す。

adapterはgeneric cacheへ`RequireSupported`と`MaximumCompilerPathLength=260`を渡す。CoreCLRは最初の入力Graphで既知profileとpathを検査し、cache hit／Restore／Buildより前に拒否する。NativeAOTでは工具bootstrap前のGraph／path検査も保持する。Native工具探索が正常ならBuild前の全Graph検査をCoreCLR／NativeAOTとも1回とする。工具探索失敗時は、bootstrapまたは元工具errorより前の追加Graph／path判定を保持する。Build後の独立GraphとCandidate／Mirror／Content前後照合は維持する。通常CLIの新option既定はoff／0である。

adapterのNativeAOTだけ、scope内の`native-environment.json`を利用する。全環境値・Root・Native helperと設定のhashで分離し、保存stateのhashと実fingerprintを照合する。既存のinherited-checked経路で現在のVS選択・工具全bytes・library等のdirectory metadataを毎回検査し、無効なsnapshotは元環境で再探索する。`RequireExistingState`は不正な一時環境のまま再探索しないための内部optionで、通常探索の既定は変更しない。工具のBuild前後照合・read lockは維持する。library全bytesの新しい認証ではない。

一時的な4工具環境は、未定義／空文字／非空まで復元してから入力GraphとBuildを行う。profileとpath受理後だけsnapshotを保存する。generic cacheの`CacheNativeEnvironment`は既定off。破損・schema不一致・環境値変更・工具変更は再探索し、旧製品を無条件に追認しない。

製品／中間物の並列検査は全entryの列挙・祖先／reparse拒否・Ordinal順・全bytes hashを.NET側で行う。最大4 workerで、TopLevelOnlyでも除外subtreeのlinkを拒否し、失敗時も全streamを解放する。Candidateの最初の観測は保持read handleで一度hashし、そのhandleからmirrorへコピーする。mirrorの不要file一覧は名前だけ観測し、Candidate／Mirror／wildcardの独立した後照合を保持する。

adapterの`build-cache.json`（schema 1）はactual mirror Project、full scope key、input key、Runtime、Restore方式、Source変換前後、固定accepted製品manifest、cache hit、Restore／Build／全準備時間、adapter段階別時間・Native準備／preflight／入力Graph回数／工具originを保存する。内訳は親段階に含まれるため重複加算しない。Consoleはcache製品を各attemptの新しいproductsへコピーし、その全file集合・長さ・SHA256を固定manifestへ照合する。P6は元の全Source観測もBuild成功後に再照合する。

コピーは最大4 workerで行い、書込み先handleを全workerと全tree検査の完了まで排他で保持する。失敗時も全handleを解放する。`build-cache-copy.json`はhelper processとコピーのwallを分けて保存する。P6のproducts-manifestはadapterの固定manifestを転記し、変更済み製品を新しいhashで追認しない。

旧Runnerの終了は候補起動・完全状態／Source／epoch検査の後。失敗したattempt、旧製品世代、診断は保持する。cache容量回収、一般MSBuild解析、全Target、全旧回帰は本契約の範囲外。

## 確認

```powershell
pwsh -NoProfile -File eng/verify-console-build-cache.ps1 -OutputDirectory artifacts/console-build-new -Native -Sdk
pwsh -NoProfile -File eng/verify-console-build-adapter.ps1 -OutputDirectory artifacts/console-adapter-new
pwsh -NoProfile -File eng/verify-console-build-validation.ps1 -OutputDirectory artifacts/console-validation-new
pwsh -NoProfile -File eng/verify-console-build-native-failure.ps1 -OutputDirectory artifacts/console-native-failure-new
pwsh -NoProfile -File eng/verify-console-build-native-environment.ps1 -OutputDirectory artifacts/console-native-env-new
```

前者は実Console builderとPhysics CPU Runnerの別PID交換を確認する。GPU／UI操作／全履歴suiteは別検証。計測結果と残務は[進捗](../plans/console-rebuild-performance-progress.md)に記録する。
