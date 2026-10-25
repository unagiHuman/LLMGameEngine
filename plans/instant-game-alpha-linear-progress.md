# G7 半透明材質のLinear sampler接続

2026-10-21。前回の[透明・加算合成](instant-game-transparency-progress.md)で残したNearest限定を拡張する。P1-38の継続で、全描画拡張・G7全体の完成とは区別する。

公開`MaterialShaderAuthoring.StraightAlphaFragment`／`StraightAlphaEntryPoint`と専用ABIを追加した。既存Surfaceの型付きC#式、所有IR／hash、固定Shader Cook／reflection、version2 sampler、GPU所有・失敗保持を通す。RGBはstraight、coverageはfactor×texture alpha。NativeはsRGB imageのdecoded texel、Webはraw texelを明示decodeしてからfloat補間し、線形HDR合成後のToneを一度だけ使う。旧opaque／masked／premultipliedとraw Nearest経路を維持する。

初回はidentity Vertex・追加bindingのないdefault HDR Forward。Deferred／GBuffer／Screen Data、名前付きlibrary、追加resource／user uniform／Temporal／独自LightingRadianceは具体的な診断で拒否する。Web packetの独立min／mag／U／V指定は従来どおり未対応。Object単位sortであり、自己重なり／交差・OIT／屈折・色付き透過影は後続。

実装と確認記録は`artifacts/instant-game-alpha-linear-20261021/`へ保存する。公開最小例は`assets/showcase/scene-transparency/`、GPU数値照合は`eng/verify-transparency-material.ps1`、試遊入口は`eng/play-alpha-linear.ps1`。

通常SDKの最終製品は`artifacts/instant-game-alpha-linear-20261021/EngineSdk-v2`。33 profile／993 payload、参照2286 file、manifest SHA256は`b7a70394896bb3951ed2e2013cfaad89fa1f226b1043c419f74d377f74553c93`。実行中のWebモジュールと配布側の一致を確認した。`consumer/runtime-report.json`で、短いTempから退避したSourceなしSDK／生成game／製品の場所を解決する。

Sourceなし・runtime別3空NuGet cacheと空EM_CACHEからCoreCLR／NativeAOT／実LLVM WASMを生成・Build・実行し、各Host31＋Scene20条件を確認した。Compileはgame8 source／engine7 DLL・ProjectReference0。Host結果は40byte保存／8192byte PCMを含め3形式で同byte、CoreCLR／NativeAOTのScene結果も同byte、WASMのScene数値差は0。WASM JSONの表記差を、全byte一致と呼ばない。

公開APIの材質診断34条件を最終SDKで確認。IRの保存復元・ABI取り違え・identity Vertex・未対応GBuffer／Screen Data／LDRの拒否、旧既定material packageの互換ロードを含む。実GPUのLinear Clamp／Nearest／Linear Repeat／Linear加算／独立samplerの5条件で、sRGB decode後のRGBと線形alphaから独立CPU式を作り、線形HDR Tensorを照合した。最大絶対差は0.000114262104（固定上限0.002）。不正frame後も受理済みTensorを保持し、全probe ownerのlive0を確認した。

両Windowsは各180 Present／Camera19／移動16 frame、通常readback0。renderer173/173、presenter23/23、NT handle9/9。近景・遠景・反対側／camera移動と透明・加算切替、Depth／ID保持、不正候補後のPNG保持を確認した。両runtimeの9 PNG組が全byte一致し、固定条件8比較も通過した。1920×1080の実画像を保持し、近遠／移動の見た目を確認した。

実Chromeは最終WASMの26条件とpacket境界9条件に通過。8 PNGで透明／加算の実画素変化・復元／拒否時のexact保持、反対側の共通C# queue反転、近遠・順序mouse移動、localStorage保存復元・PCM出力を確認した。最初の終了記録でtrusted key10／pointer2、GPU resource／logical byte0、audio closedを確認。別の再起動でも実trusted W継続入力によりCameraが`(8,6,12)`から`(7.58185,6,11.317981)`へ変化し、再終了時もGPU0／audio closed。右drag回転の証拠は自動検証内のDOM mouse列で、物理mouse操作と区別する。

初回ChromeでVertexのPerspectiveとSurface FragmentのFlatが不一致となる実エラーを検出し、同一Surface wrapperから専用Web VertexもCookする構成へ修正した。初回失敗情報・旧Shader製品・初回SDKのmanifestを保持し、修正SDKから3形式を再生成した。検証fixtureのAPI名／CanonicalState hash・期待診断の修正ログも保持した。初回成功していない候補を最終製品として扱わない。

代表GPU測定は先頭10 frameを除く170標本。既存7 pass合計の中央値はCoreCLR 1.353664／NativeAOT 1.326656ms、Forwardは0.172032／0.165888ms。main native allocationは257,309,696byte、同scene診断用rendererを併置した最大は521,254,912byte。Browser自動検証時のlogical GPUは32,141,372byte／peak38,667,068byte、7 draw。不透明ID attachmentとCanvas PNGの1行の丸め差は継続し、同じ寸法の全画素一致と呼ばない。Web GPU時間、queue gap／present／compositorを含む全frame60FPSは未認証。

不要な試作SDK／私有Build／Cook cache等4,708 file・1,051,312,992論理byte、消費側Temp12,100 file・3,341,006,480論理byteを削除した。最終SDK、SourceなしS/G/B、実PNG・小さいログ／JSON・失敗Shader原本とSourceを保持。既存の共有工具／engine cacheを一括削除しない。

試遊は`pwsh -File eng/play-alpha-linear.ps1`（WASM、port8794）。`-Runtime CoreCLR`／`-Runtime NativeAOT`も使用できる。Windowsは右drag＋WASD／QE、Tで透明・Gで加算。Webは右drag＋WASD／QEと近遠／反対側／透明／加算buttonを使う。

次は既存Deferredのopaque色／Depthを透明Forward queueへ接続し、Tone前に合成する工程。その後は動く影／cascade、LOD hysteresis／crossfade等。写実品質・全frame60FPS・全49カテゴリの受入は別工程とする。
