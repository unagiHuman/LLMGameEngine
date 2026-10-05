# Vulkan Pipeline Cache v1

2026-10-05のRenderer初期化短縮で追加した、driver依存の任意Cache。[実測・確認範囲](../plans/build-startup-performance-investigation.md)を参照する。[Shader Cook Cache](shader-cook-cache-v1.md)のowned製品を読み込んだ後、Graphics／Compute Pipeline生成を短縮する。Shader／Passの検査、制作構成、GPU出力の契約は維持する。

## APIと寿命

```csharp
using var renderer = new ForwardRenderer(
    paths, settings, pipelinePaths,
    gpuPresentation: true,
    profileInitialization: true,
    pipelineCacheDirectory: localDriverCacheDirectory);
```

`pipelineCacheDirectory`を省略、または`null`にした従来の呼出しはCacheを使わない。指定時はRendererが所有する一つの`VkPipelineCache`をGraphics／Compute生成へ渡す。成功したconstructorの最後にdriverデータを保存し、Disposeまたはconstructor失敗時はDevice破棄前にCacheを回収する。所有threadの契約を維持し、GPU画像readbackを追加しない。後続Reloadで増えたdriverデータの再保存は今回の範囲に含めない。

Showcaseは`.cache/vulkan-pipeline-v1`を既定とし、`--pipeline-cache off`／`--pipeline-cache <directory>`で指定する。Shippingの実行にCache directoryは必須ではなく、Cook済み製品から通常のPipeline生成を行える。

## 保存形式と互換性

driverが`vkGetPipelineCacheData`で返したopaque bytesを、変形せず次の`vkCreatePipelineCache`へ渡す。keyにはProcess Architecture、Vendor／Device ID、Driver／API版、Pipeline Cache UUID、Device UUID／Driver UUIDを含める。互換性の基準になるPipeline Cache UUIDとheaderの構造は[VulkanのHeader契約](https://docs.vulkan.org/refpages/latest/refpages/source/VkPipelineCacheHeaderVersionOne.html)に従う。

保存fileは`<key>.vpc`。40 byteの`VPC1` envelope（magic4／little-endian payload長4／SHA-256 32）の後ろにpayloadを置く。読込時に実file長、SHA-256、現在Deviceの32 byte header（長32／版1／Vendor／Device／Pipeline Cache UUID）との完全一致を検査する。単にfileが存在するだけでは受理しない。これはローカルな高速化データで、owned Shader製品や他GPUへ配布する製品ではない。

1 payloadは32 byte以上64MiB以下、directoryは最大8個の`.vpc` file。全体の最大は約512MiB＋envelopeで、自動evictionはない。writerをfile lockで直列化し、GUID一時fileへ書込・Flush後に置換する。Reparse pathを拒否する。容量、権限、競合等で保存できなくても、生成済みPipelineを使い続ける。

## 失敗と観測

欠落・破損・非互換なfileは空Cacheで再生成する。読込データ付きのnative Cache作成が失敗した場合は空データで1回再試行し、それも失敗した場合はCacheなしの通常Pipeline生成へ戻る。[Vulkanのruntime error契約](https://docs.vulkan.org/spec/latest/chapters/fundamentals.html)では失敗時の出力handleは未定義なので、破棄せず初期値へ戻し、成功したhandleだけ回収する。Cache I/O・作成・保存の診断を残す。元のShader／Package検査を省略せず、独自Passの削除や画質の代替は行わない。

`DriverPipelineCacheObservation()`はEnabled／Path／LoadedBytes／SavedBytes／Rejected／Diagnosticを返す。LoadedBytesは検査してnative APIへ渡した量で、各Pipelineのhit率を示さない。保存payload上限はdriverの全host memory／VRAM上限ではない。[VulkanのCache API](https://docs.vulkan.org/refpages/latest/refpages/source/vkCreatePipelineCache.html)も内部のCache再利用と更新をdriverへ委ねる。

`profileInitialization: true`では`InitializationTimings()`から初期化工程と個別Graphics／Compute生成時間・Shader hashを取得する。子のPipeline生成時間は親工程に含まれ、二重に加算しない。Showcaseは両観測を`scene.json`へ保存する。

5 caseはCache無効／初回／warm／破損／修復後の別プロセスを比較し、同一PNG、8実Present、通常画像転送0と正常回収を確認した。その後のnative作成失敗handleの防御修正は、通常既定Cacheの再起動で同じ出力と回収を確認し、5 caseの全再実行やnative作成エラーの実誘発は行っていない。入口はGPU専用の`eng/verify-renderer-startup.ps1 -OutputDirectory <new> [-CompareUncached]`。Windows x64／CoreCLR／RTX 4070 Laptop GPUに限定し、NativeAOT・他Device／Target・長期性能は追加認証していない。
