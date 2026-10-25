# G7 Deferredへの透明合成

2026-10-22、通常SDKとSourceなしゲームで、opaque GBuffer照明の後・Toneの前に透明Forward queueを合成する限定経路を確認した。`SortedAlphaLayer` がAlphaBlend／AlphaAdditiveの明示ObjectId集合とStraight Alpha Surface IRを所有する。共通Planはschema11、Vulkan ColorPlanは34、配布DPVは既存4を使用する。[契約](../spec/deferred-sorted-alpha-v1.md)と[公開例](../assets/showcase/scene-deferred-transparency/README.md)を参照。

Opaque rasterから透明物を除き、同じCameraのopaque Depthをread-onlyで借り、Depth／ObjectId／destination alphaを書かずに合成する。共通C#のAABB中心深度順・ObjectId tie breakを使い、WebはC#が出した順序を消費する。VulkanはRGBA32FのGPU load／raster／copy、Webはblend可能なRGBA16F scratchとGPU内のstorage-buffer変換を使用する。通常の画像CPU転送は追加しない。Webにはhalf-float丸めがあり、Vulkanとの全画素一致は認証しない。

最終SDKは`artifacts/instant-game-deferred-alpha-20261021/EngineSdk`。33 profile／995 payload・879,080,721 byte、参照2291 file。manifest SHA256は`1621e5ac023317ae4180565855550a8afda1c12fcf761848da01777ee5a257a8`。旧33 templateの303 fileが同byteで、Web実行モジュール10 fileもSourceと同一。通常`browser-surface`のゲーム所有Cook adapterへ接続し、専用の検証SDKへの手編集は行っていない。

`consumer-v2/report.json`と`runtime-report.json`に最終生成・Build・実行を記録した。エンジンSourceをコピーせず、個別3空NuGet cache／空CLI homeと空EM_CACHEからCoreCLR／NativeAOT／実LLVM WASMを生成・Build・実行した。game9 source／engine7 DLL、ProjectReference0、依存packageは配布SDKのlocal feedのみ。各形式Host31＋Scene28条件が通過。40byte保存／8192byte PCMを含むHost JSONは3形式で全byte一致、CoreCLR／NativeAOT Scene JSONも全byte一致。WASM Scene数値差は0だが、0／-0等のJSON表記差を全byte一致とは呼ばない。配布JSに対するPlan／Sceneの拒否11条件も確認した。

両Windowsの最終製品は各180Present、Camera19／移動16 frame。透明／加算の実画素変化、復元／拒否時のPNG保持、opaque Depth／IDの全byte保持、近景・遠景・反対側・マウスによるcamera経路を確認。9 PNG組は両runtimeで全byte一致した。通常readback0、renderer257/257、presenter23/23、NT handle9/9。native1080pの画像と診断原本を保持した。

実Chromeの最終WASMは28条件。1208×680の実描画で透明／加算の画素変化とPNG復元、821,440 pixelのDepth完全一致、opaque ObjectId保持、反対側でqueue `7,5,6`、近遠・順序DOM mouse／WASDのcamera経路、保存復元・音声を確認。拒否前後のlinear HDR最大差も0。別のtrusted W継続入力でcameraを`(6,4,8)`から`(5.1637,4,6.6359606)`へ動かした。右drag回転の証拠は自己検証内のDOM pointer列で、物理mouse操作と区別する。終了記録はtrusted key3／pointer2、GPU resource／logical byte0、audio closed。

Windowsの先頭10 frameを除く170標本で、Deferred Geometry／Lightingと後段5 passを合わせたtimestamp中央値はCoreCLR 2.526784／NativeAOT 2.368384ms。透明load／raster／copyは1.355776／1.243392ms、main native allocationは283,282,016byte。実Chromeはwarmup4＋12標本、timestamp stage sum中央値0.458752ms／p95 0.524288ms。65.536µs刻みの個別0値をゼロコストと解釈しない。Web logical GPUは128,206,244byte／peak141,349,284byte。解像度と精度が異なるため、backend間の性能優劣をこの値で認定しない。queue gap／present／compositorを含む全frame60FPSも未認証。

初回のC#ゲームBuildは未使用helperをwarning-as-errorで拒否した。修正後に別の3空cacheから全形式を再確認した。初回Chromeでは古いForward用resize helperが容量に合わせた寸法を上書きし、256MiB上限で正しく拒否された。さらに確認用captureの非同期描画待ち不足を修正した。これらはゲーム側の修正で、最終SDK・エンジンDLL・コンパイル済みWASMは変更していない。SDKの通常publishコマンドでWeb内容を再配布し、原本の失敗記録も保持した。

対象はprimary StandardHalf GBuffer、単一のidentity-vertex／unbound Straight Alpha層、Shadow input・History・追加Deferred層・deformationなしの経路。透明物の照明は明示CameraのDirectional／Ambient設定を使い、opaque側のPoint／Spot tableを暗黙に継承しない。custom透明Material、屈折・OIT／交差面・透明影は残す。動く影光源／cascade、LOD遷移、watcher／EnC・全game保存・全templateのWeb接続等と49カテゴリも継続する。

試遊は`pwsh -File eng/play-deferred-alpha.ps1`（WASM、port8796）。`-Runtime CoreCLR`／`-Runtime NativeAOT`も使用できる。右drag＋WASD／QE、WindowsはT／G、Webは近遠／反対側／透明／加算button。私有Build・Cook cache・旧失敗配布物3,151 file／1,054,696,291論理byteと、消費側Temp14,964 file／4,641,393,208論理byteを削除し、計5,696,089,499論理byteを整理した。内訳は同artifact rootの`cleanup.json`へ記録した。最終SDK、SourceなしS/G/B、実画像、実行ログと失敗メタデータを保持する。
