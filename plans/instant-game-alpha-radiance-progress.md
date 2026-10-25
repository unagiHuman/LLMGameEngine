# G7 透明材質のcustom照明・発光

2026-10-22。今回の限定範囲は実装・SDK統合・通常確認を完了。

公開 ShaderGraphBuilder.BuildStraightAlphaSurface(entry, surface) と、unbound な作者指定 LightingRadiance を追加した。同じ typed Surface IR から Vulkan／WebGPU を Cook し、作者の GGX方向光・色付きambient・発光を straight RGB に適用する。coverage は raster blend で一度だけ乗算する。既定 StraightAlphaFragment、binding ABI、plan schema11／ColorPlan34／DPV4 は維持する。[契約](../spec/straight-alpha-radiance-v1.md)。

記録と製品は artifacts/instant-game-alpha-radiance-20261022。通常 EngineSdk は33profile／995payload・879,081,121byte、参照2294file。manifest SHA256 は 0223f1c0f553b72f9f1870beee839f54924ccaffc2f4183123969a59d2452129。旧33templateの303fileは全byte同一。変更した2 engine sourceのhashがSDK参照snapshotと一致することも確認した。

consumer/report.json と runtime-report.json が Sourceなしの最終S/G/Bを指す。runtime別3空NuGet cache／CLI home、空EM_CACHEから browser-surface を生成し、ゲーム9C#／7engine DLL／engine ProjectReference0で CoreCLR／NativeAOT／実LLVM WASM をBuildした。各Host31＋Scene34＝65条件 passed。40byte保存／8192byte PCMを含むHost JSONは3形式同byte、Scene数値差0。WASM raw JSONのsigned-zero表記差は保持する。

両Windowsは各180Present、Camera19／移動16、renderer257/257・presenter23/23・handle9/9、通常image readback0。近景・遠景・反転・マウス回転移動を実Windowで確認し、9PNG組は両runtime全byte同一。透明／加算による実画素差、復元／拒否時PNG同一、opaque Depth／ID不変を確認した。同一256×144 Sceneの既定材質とのGPU比較では3,835pixelが変化、最大39階調差。実画像を目視確認した。

Chrome155は独立profileのheadless実ブラウザーで28条件、compiled Scene34条件を確認した。1207×579、Intel gen-12lp／fallback=false。近遠・反転・DOM右drag／WASDのCamera経路、保存復元、Web Audio nonzero PCM、HDR拒否前後最大差0・698,853 Depth pixel一致を確認。終了GPU resource／logical byte0・audio closed。CUAはWindows起動時にHRESULT 0x800705AAで3回失敗したため、ゲームのselfTest入口を実Chromeで実行した。物理device／trusted入力の追加確認は今回行っていない。音声は専用test profileだけ autoplay-policy=no-user-gesture-required を指定した。公開試遊時の通常gesture経路は保持する。

Windows170標本の全timestamp stage中央値はCoreCLR 2.566656／NativeAOT 2.494144ms、透明層1.339584／1.338752ms、main allocation各283,282,016byte。Web logical GPU109,082,672byte／peak120,264,320byte。Webのwarmup4＋12標本はstage sum中央値10.420224／p95 14.614528ms。performance.jsonに保存した。解像度・精度・adapterが異なるためbackendの優劣比較には使わず、queue gap／compositorを含む全frame60FPSは未認証。

追加の直接GPU検査では、許可されたroughness値で作者の照明式だけをゼロ除算にした。明示ValidatePipelineFiniteOutputsが PIPELINE_NONFINITE_RESULT: resource=user-color-alpha で拒否し、正常入力への復帰画像が同一、GPU live0を確認した。通常Drawへ自動全出力検査／rollbackを追加したものではない。検査コードの初回はroughness自体の範囲拒否、その次は明示検査の呼び出し不足だった。修正した検査と原ログをprototypeに保持する。

配布検査器で不正Plan／Scene11条件も拒否。adapter識別を追加したゲーム側JSだけを正規SDK publishで再配布し、コンパイル済みWASM同byteを確認した。最終製品と画像／JSON／ログを保持し、私有build／Cook cache・重複site・専用Chrome profileの2,787file／190,579,811論理byteと、Tempの3,417,966,472論理byteを削除し、計3,608,546,283論理byteを整理した。cleanup.jsonに内訳を保持する。

試遊は pwsh -File eng/play-alpha-radiance.ps1。-Runtime CoreCLR／NativeAOTも選択可能。右drag＋WASD／QE、近遠・反対側・透明／加算切替。

追加uniform／texture・Light table・Shadow resource、Temporal／屈折・OIT／透明影は継続する。次は透明材質の明示resource bindingとopaque Shadowの受け取り。動く光源／cascade、LOD遷移、watcher／EnC・全game保存・49カテゴリ、写実品質の受入も継続する。
