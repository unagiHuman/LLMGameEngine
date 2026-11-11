# Build高速化：区切り2（途中報告）

**区切り2は未完了。** 項目1のcache予算・診断と項目3の原因計測を実施した。項目2のSDK検査共有、項目3の公開iteration設定と配布拒否、項目4の作者／Scene分離と自動再利用は実装していない。検査・予算を緩める代替は入れていない。

## 場所と条件

`codex/build-speed`、`artifacts/worktrees/engine-iteration`。基点 `d43a4bb`、実装commit `32e61bf`、`4b62dbd`、`524506e`。検証用SDKは `32e61bf` から同worktree内の `artifacts/build-speed-stage2-sdk` へBuildしたもので、公開SDKではない。後の二つのcommitは診断保持と結果APIの追加であり、B結果の実行では検証SDKのB製品コピーに最終sourceからBuildしたVulkan DLLを差し替えて確認した。公開SDKのcurrent.jsonは変更していない。

GPUを開くCook・描画・Shader compiler・SDK出力はすべて共通 `gpu.lock` を排他取得。他lockは30秒ごとに待ち、他者のlockを削除しない。全dotnet子processには指定の3環境変数を渡した。Windows・証明書・電源設定は変更していない。各実行は単回、温まったNuGet・OS／driver cacheを使用。coldは新しいゲーム側Shader cache、warmはその再利用。各processのCPU sample、上位process、lockと他Build候補は `*-load.jsonl`、時刻・秒は `timings.jsonl`、対応一覧は `timing-summary.json`。短いprocessは直近sampleになる場合があり、同JSONに明記。compiler serverやMSBuild nodeの単独活動は `compilerOrServerPossible`、別Buildと判別できたものは `otherBuildObserved`。sample間に走った短いBuildは否定できない。項目1以外の変更を行っていないため「項目ごと」の前後表は完成していない。

## 実装と確認：項目1

- `ShaderCookCacheBudget.Compatibility` は1,048,576 byte／fileを含め変更しない。B形式は既存公開C# `ShaderCookCacheBudget` の明示constructorを利用し、標準 `cook-game.ps1` は新しい `-ShaderCacheFileBytes` で明示できる。他のentry／memory／persistent予算は互換値のまま。無効な組合せは `AUTHORING_CACHE_BUDGET_POLICY` で拒否する。
- 上限超過時に `AUTHORING_PERSISTENT_CACHE_FILE_LIMIT`、ファイル名、必要byte、現在の予算とC#／SDKの指定例を表示し、Cook成功済みのownerは維持する。件数と最後の超過診断は後続の別cacheエラーでも失われない。
- `RenderAuthoringBuildResult.CacheHits` は既存互換のmemory hitのまま。`PersistentCacheHits`／`PersistentCacheMisses`／`PersistentCacheOversizeWrites`／`PersistentCacheOversizeDiagnostic` を追加し、作者job・Vulkan宣言Compile・lighting Reloadの結果で別に返す。SDK標準Cookの `GAME_SHADER_CACHE_NATIVE` にもmemory hit・disk hit／miss・超過を別表示する。
- compiler呼出しごとのentry、stage、出力内source path、経過秒を最大256件で取得する診断を追加した。既存のcompiler・検査・最適化設定は変えない。

|Bの同一Shader世代|Cook秒|memory／disk／miss／超過|compiler|CPU sample %／lock|
|---|---:|---|---|---|
|既定予算cold|55.983|0／0／14／1|20起動|8.0–49.2／owned、server活動の可能性|
|既定予算warm|26.208|0／13／1／1|1起動、21.788秒|13.0–35.6／owned、server活動の可能性|
|2 MiB cold|42.892|0／0／14／0|20起動|3.8–26.8／owned、server活動の可能性|
|2 MiB warm|4.235|0／14／0／0|0起動|12.8–15.5／owned|

4 packageは同じSHA-256。両予算それぞれのcold／warmの画像は同byte。変更後も既定／2 MiBのpackageと画像が一致し、別の空2 MiB cacheからのcold 43.775秒／warm 4.135秒のpackage・画像も一致した。変更後warm Cookは既定38.176秒、2 MiB 9.024秒。既定はdisk 12 hit／2 miss、2 MiBは13／1で、変更対象以外の上限超過productの再compileを回避した。各条件のcompiler数と時間はログ参照。

標準SDK入口 `-ShaderCacheFileBytes 2097152` は10.495秒、同じ作者入力の通常世代と27 file全byte一致。新規予算用cacheは互換予算のcacheと分離されるためnativeは初回5 miss／15 compiler starts、Webは7 hit。無効予算の拒否と旧世代hash保持、native cache破損の `AUTHORING_PERSISTENT_CACHE_HASH` 拒否・再生成も確認した。直接工具cold／warmは23.745／1.995秒で27 file一致。Bの結果APIは既定13 hit／1 miss／超過1、2 MiB 14／0／0を返すことを実Cookで確認。上限超過の後に別のcache書込エラーを起こすfixtureでも超過診断の保持を確認した。B固有の予算拒否時のHistory保持は未検証。

`eng/verify-sdk-iteration-reuse.ps1` は一致時の再利用、Scene不一致・破損の拒否、旧世代保持に成功。固定toolのlocked Buildも成功した。SDKの全Target・正式配布・新規cloneの受入は行っていない。

## 変更→絵の時間

単独process時間を合算し、編集時間とlock待ちを含まない。SDK／cacheや先行順、負荷に差があり因果効果の確定値ではない。※は別系統のBuildがsample上重なった値を含む。

|対象・操作|区切り1|項目1後|内訳と制約|
|---|---:|---:|---|
|B logic|16.177秒|18.668秒|restore 0.695＋Build 7.957＋撮影10.016、既存packageを明示。logic高速化は未実装|
|B Shader|50.733秒|18.818秒※|restore 0.821＋Build 6.087※＋明示2 MiB Cook 9.024＋撮影2.886。Buildは他Buildと重複。Bのcache予算明示以外の変更なし|
|新規 logic|35.040秒|38.569秒|Build 35.560＋撮影3.009。Scene識別子差で世代再利用miss、native 5／5・Web 7／7 hit|
|新規 Shader|37.578秒|42.844秒|Build 39.996＋撮影2.848。native 3 hit／2 miss・7起動、Web 6 hit／1 miss|

Bの18.818秒は10秒より8.818秒長く、Build／restore 6.908秒、Cook 9.024秒、撮影2.886秒を含む。新規logicは目安5秒まで33.569秒、新規Shaderは10秒まで32.844秒残る。これらは単回で並行負荷を含み、性能保証や他項目の効果ではない。

## Slang内部：項目3の原因調査

Bの大きな `post.comp.spv` は1,173,236 byte。既定warmの1回の `authoredMain`／compute／SPIR-V compilerは21.788秒。固定Slangの `-report-detailed-perf-benchmark -report-downstream-time` を同じ生成sourceに使った別診断では、通常 `-O2` process 21.469秒、Slang内部compileInner 21.221秒、front end 0.122秒、linkAndOptimizeIR 0.119秒、downstream 20.96秒。Slang内部のspecializeModuleは0.079秒。入れ子のため単純加算しない。これらは下流処理が支配的な証拠だが、下流内部の個々のSPIR-V最適化passまでは分離していない。

同一sourceの `-O0` 診断processは0.469秒、downstream表示0.00秒、SPIR-V 251,712 byteで、`-O2` の1,173,236 byteと異なる。前者は計測専用の孤立したcompiler出力であり、ゲームpackageに組み込んでいない。両設定のB／新規ゲーム画像差、runtimeの正常性と配布拒否は未検証。CPU sampleは `-O2` 0–26.2%、`-O0` 23.9%（短時間の最寄りsample）、両方lock owned。

## 未完了と理由

1. **SDK検査1回化は未実装。** `BinarySdkBinding.Load` はmanifestとpayloadをhashし、SDK内の余分なファイルも拒否する。既存payloadのread handle保持だけでは新しいファイルの一時追加を防げないことを、専用の空directoryで確認した（directory handleをshare制限付きで開いても子file作成が成功）。同一mtimeの改変やBuild中の入力の差替え・追加を含め、3回の検査と同じ保証を保つsession証明が未完成。未検証のskip flagは追加していない。
2. **iteration設定は未実装。** 現在のShader packageには最適化profileをReleaseと区別する十分な永続provenanceと、Bの独自package経路を含む配布拒否の保証がない。単に `-O2` を `-O0` に替えると既存cache／packageに混入するため公開していない。通常／iterationの画像比較・Release Build／verify／ZIPの拒否は未実施。
3. **作者export・Scene分離は未実装。** exporterは任意C#で、作者fileのhash一致だけでは外部入力や実行時依存が不変と証明できない。さらにSceneの `motionIdentity` は実行ごとのowner／再生成を区別し、scene hashはpacket／reloadに入る。識別子を固定・無視して旧Historyを継承させる近道は採用していない。同名instance削除／再生成・History保持の新方式テストも未実施。

初回工具restoreは既存lockのRID／AOT条件と合わず失敗し、既存の `packages.webgpu-cook.lock.json` を使うlocked Buildで再試行した。GPU待機後の最初の比較scriptはPowerShellの自動変数名と衝突し、処理前に失敗したため変数名を直した。診断保持fixtureの最初2回はPowerShell reflectionの引数変換に失敗し、3回目で成功した。失敗を成功に数えていない。

この報告は部分完了の証拠であり区切り2の完了宣言ではない。GPU lockを他者から奪わず、engine merge・push・SDK公開は行っていない。
