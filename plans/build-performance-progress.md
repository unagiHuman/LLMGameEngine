# エンジンBuild高速化の進捗

2026-10-06の「両方」と「改善に順次取り掛かってください。ブランチを分けて」の依頼。専用branch `codex/build-speed`、基点 `cdba8f3b09aec8a28ee9fc997b071376f875726c` の独立worktreeで実装した。元checkoutの未確定変更は取り込まず保持する。

続く「1を最優先でどうぞ」の成果物検証改善は、`codex/build-speed-validation`の[専用進捗](build-publication-performance-progress.md)を参照する。以下は前工程の実装・測定履歴。

入口は[計画索引](README.md)、関連は[既存の起動短縮](build-startup-performance-investigation.md)、長期計画の制作/Reload/CoreCLR・NativeAOT、週計画W23/W27/W73/W101。[今回の契約](../spec/build-product-cache-v2.md)では、日常変更、工具探索、固定Shader準備を分ける。

## 実装

1. CLI cacheをproject単位の内容依存判定へ拡張。C#だけの変更でRestoreを省き、変更projectと参照元だけを再Compileする。別hostが更新した依存版も保存し、mtimeに依存する抜け道を閉じる。未知MSBuild宣言はfull Buildへfallbackする。
2. NativeAOTの固定工具探索をprocess treeで共有。Native cache keyへ実工具Fingerprintを含め、子processだけにPATH/LIBを渡す。全verifyの工程は減らさない。
3. 一般engine CLI、Physics Console frontend/Game/Labへ製品再利用を接続。固定P6 Shaderの従来a/b検証済み製品も共有し、変更なしのSlang起動を省く。

成功製品は新世代へ公開し、失敗時は旧世代を保持する。GPU、Physics、Shader式・品質・baselineは変更していない。

## 計測

Windows x64、固定.NET SDK 10.0.401、Release、warm NuGet cache。最終`artifacts/build-speed/comparison-v6/report.json` は実Rendering/Vulkan/Showcaseのコピーした同一閉包で、同じhost-only comment編集をmtime保持で3回行った。旧full-on-miss実装と新版の順序を交互にし、元Source不変を確認した。

|準備工程|旧|新版|意味|
|---|---:|---:|---|
|host変更後の全準備・3回中央値|10.807秒|7.231秒|内容検査/Restore/Build/公開を含め約33%短縮|
|host変更後のMSBuild・3回中央値|7.598秒|2.313秒|全閉包CompileからhostだけのCompileへ|
|変更なし・単回|0.387秒|0.545秒|両方Restore/Build 0。検査拡張に約0.16秒の増加|
|初回全準備・単回|20.581秒|15.966秒|初回条件の影響があり一般倍率としない|

publicationには依然数秒を残す。初期comparison-v3/v4ではCompileだけ短縮しても公開費用が増え、全準備の改善が弱かった。root出力のコピーからcache内移動へ変更し、移動後bytes検査を保った。v5は中央値10.922→7.319秒で、続く参照版/適格性の補強後のv6を主結果とする。namespace拒否追加後のv7は単回11.530→7.173秒、通常Gameのinactive Target判定修正後の最終v8は15.170→6.629秒でpassed。v8の測定copyと最終helper bytesを一致確認した。後者は単回で変動が大きいため3回中央値と置き換えない。これらの原本もfailed harnessと共に保持する。Showcaseは引数拒否exit2を確認しただけで、実Scene描画の品質比較ではない。実際の変更内容による再実行結果は独立BCL fixtureで検証する。

Native工具の `native-environment-v4` は通常の変更なしPublish 3.167秒に対して、共有環境で照合込み1.449秒（child 1.260秒）、再Link 1.638秒。初回工具準備2.277秒は別に必要。BCL fixtureの通常/共有Native実行出力は一致した。v5でcold/reuse/子importのFingerprint一致も確認した。全SDK/library bytes認証や全suiteの総時間短縮の実測ではない。

固定Shader `shader-cache-v2/report.json` は11検査passed。cold全準備5.834秒（従来a/b build 4.017秒）、warm1.635秒・Slang0。工具全bytes検査を含む単回値であり、一般倍率を主張しない。

## 正しさと範囲

最終`product-cache-v10/report.json` は17検査passed。`eng/verify-build-product-cache.ps1 -Native` は独立3projectと別hostで、Source/製品/objのmtime保持変更、逆依存Compile、失敗時旧製品/receipt保持、修復retry、不完全Restore receipt、CoreCLR/Native実出力一致、別hostのlibrary更新と過去reference mtime、未知宣言/namespace fallbackを確認する。new runを使い、途中failureを上書きしない。

`entrypoints-v3/report.json` は12 case passed。通常engine CLIの実help、Console frontendの実help、Lab/Gameの既存引数拒否、各default cacheのcold/warm、固定Shader default cache、各launcher helpを確認した。Gameの無効な開発用Targetを適格性から除外し、Restore/Buildの参照が実際に違う時だけfallbackする。v1のLab期待exit誤り、v2のGame過剰fallbackはfailed原本を残し、最終では両方修正した。GPUを起動していない。

`eng/verify-shader-build-cache.ps1` は製品破損、malformed receipt、候補失敗、2process排他、junction拒否と全入力不変を確認した。`eng/verify-native-build-environment.ps1 -Publish` は工具照合/変更拒否、子import、親環境保持、実Publish/Link/実行を確認した。

再現入口:

```powershell
pwsh -NoProfile -File eng/verify-build-product-cache.ps1 -Native -OutputDirectory artifacts/build-speed/product-cache-new
pwsh -NoProfile -File eng/verify-native-build-environment.ps1 -Publish -OutputDirectory artifacts/build-speed/native-environment-new
pwsh -NoProfile -File eng/verify-shader-build-cache.ps1 -OutputDirectory artifacts/build-speed/shader-cache-new
pwsh -NoProfile -File eng/measure-build-speed.ps1 -BaselineRef cdba8f3b09aec8a28ee9fc997b071376f875726c -OutputDirectory artifacts/build-speed/comparison-new
```

全verify/GPU回帰、一般MSBuild入力解析、全Native engineのcold Compile時間、NuGet download cold、cache容量回収、Console内部のゲーム作者動的Buildの永続再利用は別工程。現段階はこのbranchのBuild準備改善であり、元checkoutへのmerge・pushは行わない。
