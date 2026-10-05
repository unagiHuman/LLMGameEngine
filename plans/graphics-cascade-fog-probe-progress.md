# Cascade → Volume Fog → Scene反射Probe／GIの進捗

2026-10-05の「その提案した順番に進んでいってください」。公開C#の制作・型付きShader／Pass／Resourceを基礎に、この順で能力を追加する。通常制作で内部固定ShaderやSample分岐を編集しない。

## 1. Cascade Shadow

[限定契約](../spec/cascaded-directional-shadow-v1.md)に従い、1 producer owner内に1〜4独立Depth Mapを持つ宣言、Camera距離split、対称境界blend、Camera sliceのFit／Light直交投影／texel snapを追加した。各Mapの208-byte Frame UBO・Descriptor・画像・Framebufferは独立。MaterialとDeferredの双方に新IR15／専用ABI／384-byte metadata／4画像slotを接続し、旧1Mapのsource／schema1／80-byte ABIは維持した。

Windows Directの最終`artifacts/cascaded-shadow/integration-v2`はCoreCLR／NativeAOT各143検査passed。実3MapのNearest／PCF、傾斜receiverの全split／blendとLight別GGX、全Mapの独立Depth、CastShadow／Caster移動、Camera不一致の描画前拒否、所有保存／cold再描画／別PID、通常画像転送0を確認。独立HDR参照の最大差はNearest約1.5945e-6、PCF／Deferred約7.1541e-7。Perspective／Orthographic Fitのslice＋blend被覆、1／4Map宣言、owned配列隔離、schema／Capability拒否も確認した。

各Runtimeの親7 RendererはCreated／Destroyed972／972・live／allocation0、別PID Rendererの回収も確認。Console用の3Map＋AO／SSR＋4 Historyのowned DPV5は494,121bytesで既存512KiB予算内。

`artifacts/cascaded-shadow/console-v1`はscript130検査、Sample CoreCLR／NativeAOT／SDK v2 CoreCLR各51検査passed。3Map＋公開AO／SSR＋4 Historyを実1920×1080 Game Viewへ接続し、各case実Present14回（1080p13回／consumer1280×720の1回）、通常画像readback／CPU転送0、保持診断のHistory／Motion非advance、完全Snapshot、別PID cold復元、Asset Reload／Runner再起動・共有再接続、consumer Resize、失敗候補の旧state／cache保持を確認した。Console metadataのnamedShadowsにsplit0／1／2と64／96／128サイズ、各距離0.1〜5／5〜15／15〜40、実allocationを取得した。実Present回数は60FPS性能の測定ではない。

親Runnerの正常Rendererは計31、producer／consumer各11でlive／allocation0。各producerのNT export9／9・process1／1の回収と全consumer回収を確認。実行中に並行物理作業のSourceが追加・更新され、NativeAOT／SDKは監視による追加交換を含む各2回のaccepted switch、Coreは1回だった。全交換のbefore／after完全Snapshot SHAは一致し、追加Build・各接続の回収もrawへ保存した。描画Sourceの不具合と混同せず、同一の不変Source全体の性能／正式保存点認証とは分ける。

現在Map投影の変更とCamera移動は明示再fit・候補交換を使う。Eye／前方軸の不一致は描画前に拒否する。VP／FOV／rollのみの変更は自動検出せず、作者が再fitする契約。per-frame投影値の無再確保更新、Point／Spot、skin／透明、一般品質／長期性能は後続。

初回`probe-core-v1`は傾斜Normalを固定Zとした検証参照の誤り、v2は明示readbackで増えるstaging allocationまで「非advance」として比較した検証条件の誤り。実装の問題と分けて修正し、原本を保持した。`integration-v1`は専用Probeに不要な旧`--gpu`引数を渡したscript入口失敗。v2集計のscope文にコピー元の旧「one-map／Cascade未確認」が残っていたため、script説明を事後訂正した。個別の143検査とraw結果を根拠とし、成功原本を上書きしない。

## 2. Volume Fog

[公開Fog契約](../spec/volume-fog-v1.md)の型付きray／sample callback／有限8・16 step積分と、公開Compute→Colorの2 Passを追加した。作者はWorld位置・方向・距離から密度と散乱光の式をC#で構成する。RGB散乱＋透過率を公開数値Bufferへ出し、`Color * T + L`で合成する。初回は影なしsingle scattering。

`artifacts/volume-fog/integration-v2`はWindows CoreCLR／NativeAOT各152検査passed。64×48のForward／Deferred × Perspective／Orthographic × 8／16 step、foreground／背景Depth、density0／微小／高密度・pure absorption・start plane、Height作者式、Parameter変更時のCook／native再確保なし、独立double Beer–Lambert参照との最大差約1.029e-6を確認。通常画像転送0、保持数値Bufferの要求時取得、無効density候補の旧Renderer／Revision／warm History保持、DPV owned cold／別PIDのColor・Record完全一致を確認した。各Runtimeのchildを含む15 RendererはCreated／Destroyed2,005／2,005・live／allocation0。

保存物は79,150bytes。作者に公開したRecordは各pixel16bytesで、現在のretained Buffer契約に従う。既存AO／SSR＋4 Historyの17 Pass＋History構成へそのまま2 Passを足す操作は`VOLUME_FOG_PASS_BUDGET`で拒否する。今回の工程では既存容量予算を広げていない。FogのConsole／1080p合成性能は今回個別に認証していない。froxel／時間蓄積／影付き散乱／多重散乱・一般動画品質は後続。

初回`integration-v1`はdistance guard追加でnode数が120／216になり、検証の旧固定119／215比較が失敗した。実契約のnode上限と実GPU結果で確認する条件へ修正し、原本を保持した。

## 3. Scene反射Probe／GI

既存の6方向実HDR Captureと環境prefilterを使う[Scene specular Probe](../spec/static-specular-probe-v1.md)、公開Material／Deferredの局所反射合成、静的Diffuse ProbeのDeferred利用を追加した。作者は反射・Diffuse／Direct／Emissionを同じtyped radianceで明示合成し、内部Shader文字列を編集しない。1〜2 donorのradius fade／overlap／outsideと任意AABB projectionは静的近似であり、visibility-aware reflectionではない。

`artifacts/static-specular-probe/integration-v2`はWindows CoreCLR／NativeAOT各81検査passed。16²の6方向×2位置HDR Captureを独立ray／room／Direct GGX／Emission参照と比較し、最大差4.769e-7。独立GGX／Hammersley prefilterは全mip差0。Forward／Deferred各3caseのroughness0.1／0.85と2 donor＋Diffuse、sphere fade／overlap正規化／outside／AABB projectionを独立Cube sampling・BRDF参照と比較し、最大差約0.001290（今回の参照許容0.004内）。旧1／2 donorのDiffuse生成sourceは対応する実装前保存物と完全一致した。

通常画像CPU転送0、Cube配列隔離、所有DPV3／DPV5のcold・各別PID Color完全一致、stale捕捉／capture不対応の具体拒否を確認した。各Runtimeの親14 RendererはCreated／Destroyed1,557／1,557・live／allocation0、Forward／Deferredの別PID2 Rendererの回収も別途確認。所有描画製品はForward64,215／Deferred60,671bytes。Probe構成のConsole／1080p性能は今回個別には再測定していない。

creation側のsource／capture依存は`RequireCurrentSource`で確認する。保存Pipelineは所有Cube全mipとShader IR／数値を含み、Compilerなしで再描画できる。独立Probe provenanceの保存codec、動的／多bounce GI・影／Deferredを含むcapture・BRDF LUT・一般parallax品質は後続。

初回`integration-v1`は検証側が旧1 donorのcook-0003と2 donorのowned保存物を比較した参照取り違え。対応する旧cook-0004の固定参照へ修正し、1 donor固定参照も維持した。エンジン実装と失敗原本は変更していない。

## API探索と現在地

`render-authoring-v12`／20契約に、Cascadeの再Fit境界、Fogの数値Recordと媒体式、specular Probeの宣言／制限／最小例を追加した。実CLI `artifacts/cascaded-shadow/cli-v1` の全JSON32,055bytes、全個別契約8KiB未満で既存32KiB予算を維持。owned Deferred Inspectは34,855bytesで64KiB予算内、全Cascade宣言とbindingを出力し、Device確認・Compiler実行とは区別した。

長期のM1実行基盤とM2／M3制作・効果領域を進めた現在地であり、UE全機能完成ではない。次は[制作ロードマップ10.12](llm-rendering-authoring-roadmap.md#1012-cascade--volume-fog--scene反射probegi)に従い、実用Sceneでの組合せ・容量／GPU時間、公開Light／Shadowを使う影付きFog、Shadow付きProbe Capture、投影の値更新・Probe provenanceと再Bakeを進める。

## 再現入口と残務

`eng/verify-cascaded-shadow.ps1 -OutputDirectory <new> -ShaderDirectory <fixed shaders> -Runtime Both`。Fogは`eng/verify-volume-fog.ps1`、反射は`eng/verify-static-specular-probe.ps1`に同じ引数を渡す。CascadeのConsole接続は`eng/verify-development-deferred-pipeline.ps1 -OutputDirectory <new> -Pipeline <console.dpv> -ShaderDirectory <fixed shaders> -DevelopmentShaderDirectory <fixed development shaders> -Runtime Both -SdkV2`。API探索は`eng/engine.ps1 shader catalog --id volume.fog`／`--id material.specular-probe`。全旧回帰・CI・fresh clone・正式保存点、一般動画品質・長期安定60・他Targetはこの限定工程の確認と分ける。Cascade／Fog／Probeの初回能力をUEの全Shadow／Volume／GIの完成と扱わない。
