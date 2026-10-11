# 共通PlanのWebGPU実行 — 2026-10-11

`codex/webgpu`、`artifacts/worktrees/webgpu`へ追加。Windows CoreCLR／Vulkanを維持し、既存GravityGate専用Browserとは別に、共通制作Planを読む初回WebGPU executorとSource用公開コマンドを実装した。未commit。操作と対応範囲は [契約](../spec/webgpu-render-authoring-v1.md)、公開C#例は [ResourceRecipe](../assets/showcase/render-authoring-resources/Recipe.cs)。

## 今回の結果

- 共通schema1／2→typed Shader authoring→Slang CLI WGSL、Compute／Pair／Copy／固定頂点Geometry／Color／Numeric History→Forward HDR→Tone→Presentを接続。
- profileを完全Planに対して事前チェックし、未対応機能を削除せずCook前に拒否。feature-only requestでは実行可を返さない。
- private candidate、二面Buffer／History、有限値／bounds／normal guard、commitのGPU error scope、単一operation、明示resizeと回収を実装。
- exact Plan／metadata／WGSL hashと8MiB manifestを検査。共通storage budgetの意味を維持し、Browserの候補用256MiBを別計上。
- 人の入口は `render example-webgpu`→`render check --profile render-authoring-webgpu-v1`→`render publish --target webgpu`。ゲームWASMを必要としない描画Planの静的サイト出力。

## 対象確認と実測

Buildは固定.NET 10.0.401、Slang 2026.19、CoreCLR、serial MSBuild、locked restore。新Toolの初回lockだけ意図的に生成した。最初はNuGet auditのネットワーク取得不能で復元失敗し、既存build運用と同じ `NuGetAudit=false` でローカル固定packageを使った。compile成功は警告0／error0。通常 `render publish` と `render check --profile` の人の入口を実行した。

証拠は `artifacts/webgpu-authoring`。Build-hostとBrowserを別receiptにした。BrowserはCua経由のChrome、Intel `gen-12lp`、localhost限定。root Vulkan受理済み製品、GPU1 RTX測定、NativeAOT／SDKの既存結果へ合算しない。

| 証拠 | 範囲・結果 |
|---|---|
| `run-v5/site/build-report.json` | 事前profile／Windows対応／profile無し拒否／feature-only拒否／未対応Bloomが旧manifestを保持、5確認成功。主サイトのcache再利用Compile0／process0 |
| `run-v5/browser-report.json` | 非2冪121×81、固定8×1、bit exact Copy、独立CPU頂点、RGBA History／clock／numeric入力、NaN Geometry差し戻し、hash異常、f32 overflow、同時apply、packed R32／Pair、101×69 resize、正常回収、27確認成功 |
| `run-v5/target-cli.log` | `render check --profile` CoreCLR CLIのBuildとcanExecute=true。静的チェックであり実GPU認証ではない |
| `run-v6/browser-report.json` | 最終2D guardの小Geometry／短期測定、1920×1080 Tone-only、最後cornerのNaN（element8,294,392）の拒否、旧owner継続、回収、6確認成功 |

run-v5の32byte／frame guard receiptは848byte、明示tensor診断790,196byte、通常画像readback0。最終run-v6はguard704byte、明示診断384byte、通常画像readback0。終了後はいずれもowned resource0／logical byte0、uncaptured GPU error0。

最終2D guardの小121×81、4warm＋12sampleではGPU stage合計中央値0.458752ms、draw wall中央値32.6ms／p9589.2ms。Compute／guard／Forward／extract／postのtimestampであり、commit copy／resolve／Present、queue gap／map／compositorはGPU合計外。draw wallは検査待ちを含む。量子化された短期値であり高速化／安定60／1080p性能の認証にしない。1080pは大きなguardの正否と回収のみを検証した。

小run-v5 logical live1,038,972byte／peak2,714,708byte。run-v6の1080p Tone-onlyはlive174,188,036byte、成功owner＋NaN候補の同時保持を含むpeak373,253,900byte。final primaryの共通declared storage544byteとBrowserの二面化費用を混同しない。値はBuffer要求量とTexture texelの費用見積りで、pipeline／driverの物理使用量ではない。

## 失敗原本と修正

`run-v1/publish.log` はNative Slang APIの0xC0000005。共通vertexが別vertex entryを呼ぶwrapperを処理中と推測されるが、native停止位置は未特定。同じSourceのCLI書き出しは成功した。新ToolはCLI固定にし、既存GravityGate／Windowsの経路は維持。Native APIの一般化は別工程。

run-v2は未対応fixtureに実際は対応済みのColor Recipeを使ったため検証器が失敗。fixtureを明示Bloomへ修正し、新run-v5で旧manifest保持を確認した。run-v4のBrowserはbuilt-in WGSLの予約語`target`で候補初期化を拒否。`outputImage`へ修正し、新run-v5でGPU確認した。原本を保持する。

レビューで1080pの有限guardが1D65,535 workgroup上限を超える問題を発見した。2Dへflattenしdimension limitを確認する形へ修正。成功済み27確認を全再実行せず、直接影響する小Geometryと1080pの最後corner異常をrun-v6で確認した。旧run-v5の時間を最終Shaderの時間として扱わない。

終了後は今回のlocalhost server3個を停止し、未参照の失敗一時generation1個と空Compiler log54個を削除した。再利用されるShader cacheとincremental Buildは保持。退避path誤りで失敗時の一時Sourceを先に削除してしまったため、同じcommonVertexMain requestを持つCLI generationから4,653byte／SHA256 `f1ea4fbf423f870db8128e71ec9664fb244058e0d788f97e0c9bd346032c71f7` を復元した。復元物の来歴は `cleanup.json.sourceRecovery`、異常終了logと失敗site原本は保持する。cleanupは実装／GPU確認の成功へ合算しない。

## 次の工程

この初回工程の「次」は [共通Scene／Material／Texture](render-authoring-scene-progress.md) へ進んだ。本文の件数と実測は初回executorの凍結結果として維持する。現在の操作と対応範囲は [共通Scene契約](../spec/render-authoring-scene-v1.md) を参照する。

EveryFrame以外の再利用、WorldGrid、Motion／Temporal reprojection、TransparentLayer appearance、Fold／outlined Shader、海全体、任意Gameplay NativeAOT、独立SDK同梱、他Browser／GPU、HTTPS hosting、長期性能・全root／全旧suiteは今回未認証。Windows向けの既存制作APIと通常ビルドを維持した。
