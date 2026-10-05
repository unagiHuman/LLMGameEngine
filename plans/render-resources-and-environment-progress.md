# 座標一致・同品質Sampling・公開Imageと環境統合

後続の2026-10-05「残務」で[一時Bufferの実メモリ共有と外側計測](render-transient-and-profile-progress.md)を追加した。本資料のnative alias未実装／profile writer候補は直前時点の履歴として読む。影付きFog／Shadow Probe Capture等の残務は維持する。

2026-10-05。「では、これらの作業に取り掛かってください」による制作ロードマップ10.13の次工程。標準C#の公開Shader／Pass／Resourceを基礎にする。[資源契約](../spec/render-image-resources-v1.md)を参照する。

## 実装

- View逆行列は固定順のdouble partial-pivot消去、公開CPU復元／投影も積の丸め境界と加算順を固定した。BCLのSIMD／FMA差をGPU入力へ持ち込まない。元のBCL値は比較用診断として残す。
- 数値／色BufferのShader読み取りをfloat4単位にし、元の演算・補間・条件付きfetch・有限検査を維持した。旧scalar sourceのowned製品も読込可能。Cook Cacheは異なるsourceで分ける。
- 作者のfloat4 ComputeからR32／RG32／RGBA32 ImageをGPU内生成し、型付きTexture2Dへ接続する。独立extent／render-relative extent、数値／LinearColor、format／filter能力、所有者、出所を検査する。元channelのbitを保持し、欠けるchannelは0／alpha1。sRGB float Imageは具体拒否する。
- Bufferは既定Retained、FrameTransientを明示できる。公開Read／History sourceは拒否するが、内部候補検査は全値を確認する。**native allocationのalias／早期回収は未実装**。寿命指定自体を容量削減の実績と数えない。
- 明示Extended Profileは24 Pass／24 Buffer、Pass＋Image追加copy＋Historyの合計32、Graph96資源／48 Pass。旧Standard16／16／17／64／32とDPV512KiB／wire4MiBを維持する。Plan11／owned DPV／Sessionの現在値保存・cold復元へ接続し、失敗候補は旧版を保持する。
- 新資源のColor-only保存はlossless DPV6。全Color closure／固定packing製品を圧縮し、wire512KiB／展開8MiBを検査する。旧DPV2の表現を変更せず、logical Color version2とphysical encodingを区別する。
- 同Sceneの3 Cascade、静的specular／diffuse Probe、Hi-Z3／AO16／SSR16＋4／空間filter／4 History、Fog8／Toneを公開Jobから組み立てる例を追加した。Probeは16²×6面の実HDRからBakeし、source由来の製品を記録する。Fogは影なしsingle scattering、Probe captureはshadow-free。影付きFog／Shadowを含むCapture／動的GIとは区別する。

## 同品質比較と外側時間

`artifacts/render-resources/vector-performance-v1`はCoreCLRの同じ制作式をscalar／vectorで別Cookした4frameの比較。全Tensor／4 History／Color／Depth／exact IDの全bytes一致、NaN候補の旧版保持、旧owned読込を43検査で確認した。該当SPIR-V loadは6,720 scalar→1,695 vector、owned DPV498,171→464,845 bytes。

|2秒warmup＋3秒1080p実Present|scalar|vector|
|---|---:|---:|
|全GPU区間平均ms|11.205|10.979|
|Post GPU平均ms|10.817|10.589|
|実Present/秒|58.955|55.888|
|frame最大ms|21.847|165.023|

GPU平均の小幅減と、表示速度を分ける。安定60や全体速度の改善は確認していない。通常画像転送0、GPU／consumer／NT／process handle回収は確認した。

vector174frameの実Presenter内部平均0.370ms、consumer＋protocol平均2.820msで、差は平均2.450ms／p95 3.772ms。最大frame sequence285ではGPU12.655ms、producer計測内14.348ms、producer外側161.191ms。この差146.843msはGPU／共有copy完了後のmetadata生成・JSON化・同期profileログ書込等を含む区間にある。GC／ディスク／OS schedulingの単独原因は未確定。Profileはopt-inで、通常production固有の停止と断定しない。

固定pipelineのメモリ配置情報をRenderer内で再利用し、同じ全件receiptを出力しながら毎frameのDevice query／文字列化を除いた。1ms pipe polling、profile writerの保持／buffer化、frame metadata copy、submitの直列Fence待ちは次の外側改善候補として残す。

## 最終の主要経路

集計は`artifacts/render-resources/summary.json`。CoreCLR／NativeAOTの最終Buildは`build-core-v10`／`build-native-v10`で成功。以下はそれぞれの実行範囲であり、全Sourceのfreeze／CI／正式保存点ではない。

|対象|結果|
|---|---|
|CPU座標|`coordinate-core-final`／`coordinate-native-final`、各67検査。39receiptの全hash一致。decimal/cofactor参照・45点復元／投影・不正行列拒否を確認|
|同ownedの1080p出力|`coordinate-1080p-core-final`／`coordinate-1080p-native-final`、各31検査。1920×1080のcold1frame、CPU入力／16Tensor／4History／Color／Depth／exact ID等の37全raw hash一致。hash-onlyはGPU配列全量を読んでhashし、保存量だけを減らす。consumer／Presentの測定ではない|
|公開Image|`image-core-v5/image`／`integration-native-v1/image`、各88検査。形式別全bits／missing channels／同ID foreign owner拒否／transient拒否／全finite候補検査／有効候補交換／失敗保持／所有保存／別PID cold復元／Extended24実GPU。DPV6各42,699bytesでRuntime間全payload一致|
|環境統合|`combined-core-v2`／`integration-native-v1/environment`、各20検査。実6面HDR→Probe、3Mapの実Depth、4History、現在値DPV／失敗候補の旧warm保持、全Tensor／History／Colorの同Runtime内cold／別PID一致|
|探索／Inspect|Catalog21契約・32,272bytes、個別8KiB以内。新Image owned CLIは17,503bytes、Image4／transient1／Extended／alias未実装をGPU起動なしに取得|
|回収|Image各10＋環境各9、観測38 RendererのCreated＝Destroyed、live／allocation0。実Present probeがconsumer／NT／process handleを別途確認|

環境構成のDPV5はCore500,382／Native500,381bytes、15 authored＋Tone／4Store／Buffer9、実Graph34Pass／62資源。1080p数値Buffer論理量242,611,200bytes（約231.37MiB）、8本のnative History論理量265,420,800bytesは別枠で、全VRAM使用量とは分ける。Core／Nativeはそれぞれ独立BakeしておりCube hashが異なるため、環境構成の跨Runtime完全一致は認証しない。同じowned製品で確認した座標／GPU出力の一致と区別する。Bake／captureの浮動小数差は後続の調査対象に残す。

|環境構成・2秒warmup＋3秒実Present|CoreCLR|NativeAOT|
|---|---:|---:|
|測定frame|165|169|
|実Present/秒|54.976|56.014|
|全GPU区間平均ms|11.211|11.161|
|Post GPU平均ms|10.840|10.792|

通常画像readback／CPU画像転送0。追加Fog／Probeを含む限定構成の表示確認であり、60FPS達成とはしない。Sampling比較の外側停止を減らすために追加したメモリ配置receipt再利用は、この統合実行に含まれるが、単独の速度改善として比較認証していない。

初回coordinateの絶対残差判定失敗はnormwise backward errorと独立forward oracleへ修正。CPU復元／投影のRuntime差は積の丸め・加算順統一で修正した。Imageの初期runにはNumericHistory選択／transient例外全文の期待値という検査誤り、Catalogue容量超過、DPV2非圧縮容量超過があった。Catalogue短縮と新Color closureの可逆圧縮で解決した。Combined初回のLight選択はsorted配列indexから明示sun IDへ修正した。`coordinate-core-v1`／`image-core-v1`／`image-core-v2`／`integration-core-v3`／`image-core-v4`／`combined-core-v1`等の失敗原本を保持し、成功集計に混ぜない。

## 再現入口と残務

`eng/verify-render-resources.ps1 -OutputDirectory <new> -ProductDirectory <built-probe> -ShaderDirectory <fixed-shaders> -Runtime CoreCLR|NativeAOT [-Scope Image|Environment|Both] [-Present]`。Buildを暗黙に行わず、選択した製品で主要経路を確認する。失敗run／ログも新規directoryへ保持する。Shaderは`eng/build-pipeline-shaders.ps1`で`resource-pack.comp.spv`を含める。

公開最小例は[Image probe](../src/Engine.Rendering.PipelineProbe/ImageResourceChecks.cs)と[環境統合](../src/Engine.Rendering.PipelineProbe/CombinedEnvironmentChecks.cs)。探索は`eng/engine.ps1 shader catalog --id resource.image`、owned `render pipeline inspect`／`inspect-deferred`、Planの`InspectImages`／`InspectBuffers`。

次は、保持契約と候補finite検査を保ったtransientの実メモリ再利用、少channelの数値演算ABI／Guide copy削減、外側CPU／pipe／Present連携、その後に影付きFog／Shadow付きProbe Capture・投影値更新・Probe provenance単独保存を進める。一般Sceneの品質／LLM制作pilot／DF5、長期安定60、他Target、Consoleの新Image構成統合と正式保存点は別の完了判断とする。
