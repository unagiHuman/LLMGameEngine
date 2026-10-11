# 共通Scene・Material・Textureの初回実行

後続の現在View／Depth・作者Materialは[専用進捗](render-authoring-view-material-progress.md)／[公開契約](../spec/render-authoring-view-material-v1.md)へ。後続の最終reportはhost27／Windows20／Browser23項目成功、Sampleは0History。以下の初回Scene工程の結果・失敗原本は凍結履歴として維持し、後続の確認へ合算しない。

2026-10-11、`codex/webgpu`、`artifacts/worktrees/webgpu`。既存のWindows CoreCLR／Vulkan制作APIを維持し、同じC# Sceneをチェック・保存してWebGPUへ渡す工程を実装した。未commit。操作と制限は [公開契約](../spec/render-authoring-scene-v1.md)、公開例は [SceneRecipe](../assets/showcase/render-authoring-scene/SceneRecipe.cs)。前工程のCompute／Geometry／History executorの凍結結果は [専用進捗](webgpu-render-authoring-progress.md) に保持する。

## 制作と人の入口

`RenderSceneBuilder`／`ForwardScene`／`Texture2DAsset`を再利用し、`RenderSceneDocument`へprivate copyを渡す。default PBR Material、Mesh／index、Instance／World、Camera／方向光、opaque sRGB textureとCPU生成Mipをtyped JSONへ保存する。Windowsへは`ToForwardScene()`、WebGPUへはpublisherが生成するhash付きpacketを渡す。52／40floatのABIはC# exporterが生成する。

人の操作は `render example-webgpu` → `render check --plan ... --scene ... --target webgpu --profile render-authoring-webgpu-v1` → `render publish --plan ... --scene ... --target webgpu` → local preview。PlanとSceneのgenerated vertex count／Worldを一緒に検査する。WebGPU未対応のShadow／jitter／cascade selection／透明blend／custom Material ProgramはCook前に明示拒否する。

Browserの`applyScene`はScene資源とPlanを一候補として検査・交換する。失敗時は旧所有者／Revision／Historyを保持し、成功時はHistoryを初期化する。MaterialごとのtextureとNearest／Linear、Clamp／Repeat、全Mip uploadを接続した。通常Camera／Instance更新は既存`draw(frame)`へ渡す。

## 対象確認

証拠は`artifacts/webgpu-scene`。固定.NET 10.0.401、Slang 2026.19、locked restore、serial MSBuild、CoreCLRを使用した。最終Tool buildは警告0／error0。Windows probeは型指定の修正後、既存依存製品を再利用したincremental buildで4.83秒、警告0／error0。以前の製品や他工程の成功件数へ合算しない。

| 原本 | 対象と結果 |
|---|---|
| `run-v5/site/build-report.json` | host26項目成功。そのうちSceneのownership／canonical JSON／pixel・Mip／ABI／Target制限／不正入力拒否が21項目。主Shaderはcache hit、追加Compiler process0 |
| `run-v5/browser-report.json` | Chrome WebGPU／Intel gen-12lp、121×81、24項目成功。2Material、sRGBとlinear factor、4Mip GPU byte一致、Repeat、private copy、失敗候補差し戻し、dynamic frame、回収 |
| `windows-run-v1/report.json` | RTX 4070 Laptop GPU／CoreCLR Vulkan、121×81、11項目成功。直接C#とJSON復元のRGBA完全一致、独立CPU texture・縮小Mipの5点byte誤差0、通常readback0、不正Sceneの旧版保持、native回収 |
| `target-check-v1.log`／`shadow-refusal.json` | 人の`render check --scene`が対応SceneへcanExecute=true。Shadow付きSceneはcheck／publishともexit2、出力directory未作成、Compiler cacheのfile／size／mtime全て同一 |

typed sourceのScene SHA256は`e10b8480a50ec1913669f3714db8ee352920157a1ae9cf5e6a0a9c6806bd9845`、Scene owned payload392byte。Browser報告の最後のScene hashはRepeat UVを1周期ずらした診断候補で、公開typed sourceのhashと区別する。source／製品／site照合と公開CLI結果は`completion.json`へ記録する。

Windowsはdefault Material Packageを4SPIR-V Compiler invocationでCookした。従来のhardware sRGB経路を使用し、Windows production renderer／shader ABIを変更しない。Browserは共通Material wrapperを利用し、unorm texelをShaderでsRGB decodeした後に明示float補間する。Backend間の全pixel bit一致を主張せず、それぞれ独立CPU oracleと比較する。

BrowserのMip確認は全level upload／readbackのbyte一致で、縮小時のMip選択・trilinear出力全体の認証ではない。Windowsだけは小さなminified fixtureでderivative LODを伴う一画素を独立CPUと比較した。既存Frameをdocumentへ渡す際はglobal Shadowの有無も明示し、省略時falseであることを公開手順に記載した。

## 短期費用と回収

両runとも4warm＋12sampleの短期測定。小さな異なるGPU／Plan／測定範囲であり、値をBackend速度比較や安定60、1080p性能へ読み替えない。

| run | GPU stage中央値／p95 | host中央値／p95 | memory |
|---|---|---|---|
| Chrome／Intel | .458752／.524288ms | draw wall19／102.1ms | logical live1,458,348byte／49資源、peak2,715,340byte |
| CoreCLR Vulkan／RTX | .025504／.025888ms | diagnostic capture1.4304／2.1066ms | native peak4,145,472byte |

Browser timestampはCompute／guard／Forward／extract／postで、commit copy／resolve／Present／queue gap／map／compositorを含まない。wallはGPU検査待ちを含む。WindowsはTone-only Sceneの非diagnostic stage合計でPresentなし、wallは明示Capture／mapを含む。

Browserは正常画像readback0、guard receipt752byte、明示tensor診断627,264byte／Mip診断2,560byte。終了後はresource0／logical0、uncaptured GPU error0、繰返しdisposeでも0。Windowsは作成100／回収100、live0／allocation0／poisoned=false。これらは今回所有者の限定確認。

## 失敗原本と修正

`run-v1/build.log`は旧example helperが未使用になった警告CS8321で失敗。obsolete helperを削除した。`windows-build.log`は最初の直接restore引数が既存lockと一致せずNU1004、既存cache build入口へ揃えた。`windows-build-v2/build.log`はprobe内のtarget-typed `new`がVector4.Transform overloadで曖昧になったCS0121。明示Vector4へ修正し、成功済み依存製品の再Buildを避けて最終probeを作った。

`run-v3/browser-report.json`はhardware sRGB texture decodeとHDR量子化による差でnearestの一項目が失敗した。許容値.0007を維持し、production samplingをWindows公開wrapperのtexel decode→float補間へ接続した。最終run-v5で同じoracleを通した。失敗report／site／Shaderと修正準備run-v4を保持する。

通常World／NormalはC# exporterがinverse transposeを生成し、Browserで異なる精度の逆行列を再計算しない。Browserはf32有限性とWorld可逆性を検査し、generated Geometryのrigid World／NormalとGPU guardは維持する。post-commit cleanupは例外時も旧所有者の各資源をfinallyで回収する。受入のために制限を緩めない。

## 次の工程と未認証範囲

共通View／Depthと作者Material Programの資源入力の実装・確認は[専用進捗](render-authoring-view-material-progress.md)へ移した。Scene差分交換、Motion／Temporal、Shadow／透明描画、Bloom等、EveryFrame以外の再利用は別工程。

今回の確認は代表Sceneへ限定した。NativeAOT GPU／ゲームWASM、SDK同梱、他Browser／GPU／Target、全海／VFX、全root Build／旧suite、HTTPS hosting、長期性能、病的な不正UTF-16文字列のlossless exportは未認証。再利用cacheは保持し、今回作成したpreview serverと空logだけを終了後に整理する。
