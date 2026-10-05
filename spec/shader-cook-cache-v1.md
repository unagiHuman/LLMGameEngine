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

Job最初の工具利用で、固定toolchain manifest、archive bytes、archive内の対応exe／dllとinstalled bytesを検査する。検査したfileはWindowsのread-lockをDisposeまで保持し、Job中の書込／置換を許さない。各Slangプロセス開始前の固定exe hash検査も維持する。工具更新は旧JobをDisposeしてから、新Jobで再検査する。Cache hitだけのJobも工具の全bytes検査を1回行う。

## 保存上限と観測

Cache全体は最大256 entry／256MiB。各entryは最大64 file、1 file最大1MiB、payload最大32MiB、manifest最大64KiB。完成したentryを私有一時directoryから公開し、writerを直列化する。Reparse pathや未宣言fileは拒否する。上限到達時は新たな保存を断り、無制限に増やさない。Cache自動evictionは今回実装していない。

`CookCount`と`CompilerStarts`は実Cook／実Slang起動、`CacheHits`は従来のインスタンス内hit、`PersistentCacheHits`は検査済みdisk hitを示す。miss／reject／write failureと工具検証回数、各工程時間も取得できる。Showcaseは`scene.json`へ記録する。

ShippingはCook済みowned Packageを使用し、この開発Cache directoryやCompilerを実行時依存にしない。今回のCache確認はWindows x64／CoreCLRであり、NativeAOTや他Targetの追加受入ではない。
