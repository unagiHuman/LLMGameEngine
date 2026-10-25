# 開発Shader Cook Cache v1

2026-10-05のCoreCLR起動短縮で追加した、Windows開発Jobの任意Cache。公開C#のShader／Material／Pass制作とowned Packageの検査契約を維持する。[実装・実測](../plans/build-startup-performance-investigation.md)を参照する。

このCacheはCook済みSPIR-V等のowned製品を保存する。SPIR-VからdriverのGPU Pipelineを生成する待ち時間には、別契約の[Vulkan Pipeline Cache](vulkan-pipeline-cache-v1.md)を使う。両Cacheは独立した任意機能で、検査・破損時の復旧・観測も分ける。

## 制作APIと寿命

```csharp
// 従来動作。永続CacheとJob工具pinを使わない。
using var legacy = new ShaderDevelopmentCooker(engineRoot, newOutputDirectory);

// 任意の開発Cacheを明示する。Job完了時に工具read-lockを解放する。
using var cooker = new ShaderDevelopmentCooker(
    engineRoot, anotherNewOutputDirectory, persistentCacheDirectory);
var product = cooker.Cook(shaderDefinition);
```

従来の2引数呼出し、または第3引数`null`は従来動作を維持する。第3引数にCache directoryを指定すると永続Cacheと工具検証共有を有効にする。`ShaderDevelopmentCooker`は`IDisposable`で、所有threadから使い、Job終了時に`using`／`Dispose`で解放する。Dispose後のCookは拒否する。返却Packageは独立したownedデータを保持し、Cache fileや公開Exportの変更が採用済みPackageを変更しない。

## 依存とhitの検査

対象は`post`（Post／Color／Compute）、`material`、`gbuffer`、`gbuffer-lighting`の4 family。keyにはIR、生成Source／wrapper、Binding ABI、必要なVertex／G-buffer Layout、固定Slang・archive hash、Target／Profile、`-O2`、Cook recipe版を含める。Uniform／Transformの現在値はShader製品のkeyに含めない。

hitはfileの存在だけで受理しない。manifest、bounded file長、全file hash、要求の依存一致を検査し、通常のPackage読込でIR・再生成Source・Reflection・型／layout・SPIR-Vを再検査する。欠落・破損・契約違いはmissとして再Cookする。新しくCookしたPackageが正しくてもCacheの保存に失敗した場合は、Packageを使い続け、失敗診断を残す。

2026-10-12以降、disk hitのowned製品検査・要求照合を先に行い、Cache miss／破損拒否で新Cookが必要になった時点で工具を検証する。検査済みdisk hitだけのJobはCompilerを実行せず、installed工具の全bytes検査・read-lockを開始しない。hitのmanifestでは固定Compiler identityを照合し、全file hash、IR・再生成Source・Reflection・型／layout・SPIR-Vの通常検査は維持する。

Job最初の実Cook前には、固定toolchain manifest、archive bytes、archive内の対応exe／dllとinstalled bytesを従来どおり検査する。検査したfileはWindowsのread-lockをDisposeまで保持し、Job中の書込／置換を許さない。各Slangプロセス開始前の固定exe hash検査も維持する。工具更新は旧JobをDisposeしてから、新Jobで再検査する。必要な工具が欠落・不正なら新Cookを拒否し、破損Cacheを検査なしで受理しない。

任意の先行準備には、owner thread上で`PrepareCompilerForDevelopment()`を明示的に呼べる。例えば開発用背景workerのidle中に工具確認を進め、後の初回新Cookの前に完了させる。同じ全bytes検査・計測counterを使用し、Slangプロセスは起動しない。永続Cache付きownerは確認済み工具のread-lockを`BeginJob`をまたいで`Dispose`まで保持する。欠落・不正は通常の例外として呼出し側へ返す。先行準備の失敗を任意機能として記録する場合も、後の新Cookでは通常の工具検査を再試行する。2引数／Cacheなしのownerは工具snapshotを保持しない従来契約である。

## 保存上限と観測

Cache全体は最大256 entry／256MiB。各entryは最大64 file、1 file最大1MiB、payload最大32MiB、manifest最大64KiB。完成したentryを私有一時directoryから公開し、writerを直列化する。Reparse pathや未宣言fileは拒否する。上限到達時は新たな保存を断り、無制限に増やさない。Cache自動evictionは今回実装していない。

`CookCount`と`CompilerStarts`は実Cook／実Slang起動、`CacheHits`は従来のインスタンス内hit、`PersistentCacheHits`は検査済みdisk hitを示す。miss／reject／write failureと工具検証回数、各工程時間も取得できる。Showcaseは`scene.json`へ記録する。

ShippingはCook済みowned Packageを使用し、この開発Cache directoryやCompilerを実行時依存にしない。今回のCache確認はWindows x64／CoreCLRであり、NativeAOTや他Targetの追加受入ではない。
