# N2 GPU草の配置・選別・compaction／Indirect

2026-10-24の依頼で、[GPU頂点風・一括描画](nature-gpu-grass-progress.md)に続き、草の配置・距離／視錐台選別・安定compaction・indexed-indirect描画を実装した。[公開契約](../spec/nature-gpu-grass-indirect-v1.md)と配布`new-nature-gpu-grass-indirect-game.ps1`を追加した。

## 実装

- `RenderGrassPopulation`にseed・整数地形・格子／草丈・作者の道の中心線・4batchを所有する。通常frameに草の配置済みmatrixや可視ID表をCPUから送らない。
- 配置Computeは整数mmの高さ／負のfloor・傾斜／道の除外を計算。64laneの安定prefix scanでcameraとlightの独立リストを作り、160byte instanceと20byteのIndirect引数をGPU上へ書く。firstInstanceは0で、0件も安全に実行する。
- GPU風を包むindexed Meshの半径を検証し、距離fadeの終了後と保守的な視錐台判定で除去。画面外のcasterをcamera選別で捨てず、色・影に同じ風と主observerの距離基準を使う。
- owned Scene9／Web13、固定Compute入りGBuffer package2と配布Cookへ接続。通常frameの草件数readbackは0。定義変更はowner交換、camera／clockは384byte parameter更新とし、不正候補は受理画像を保持する。
- VulkanのCompute／VertexInput／DrawIndirect同期と、WebGPUのStorage／Vertex／Indirect bufferを接続。GPU bufferと単一mapの影を回収する。樹木のCPU風／選別は既存方式を維持した。

## 確認

対象Buildは警告0・error0。CPU66条件に保存・所有／ID予約域・算術範囲、従来の地形／接地歩行を含む。SPIR-V／WGSLの2Computeをコンパイルし、SDK出力前にVulkanと実Chromeの小規模描画も確認した。

最終SDKは33profile／1192payload・参照source2374file。manifest SHA256は`5d156357ef65082357857bb7cc6829497153d84e53fcc702378f592c884b80ae`。

Sourceなし・3空NuGet/CLI cache／空EM_CACHEからCoreCLR／NativeAOT／LLVM WASMを生成・Buildし、各97条件（Host31＋Scene66）成功。9game C#・Engine ProjectReference0・配布7DLL限定。Host保存／PCMを含む結果と、配置参照を含むScene結果は3形式で同byte。

両Windows各180Present、近遠／マウス視点移動・接地歩行61frameとpatch越えを確認。renderer442/442・presenter23/23・handle9/9回収、通常画像readback0、8PNG組同byte。256候補→227株の全rootが独立CPU参照と一致。検査時の色用instanceは選別なし414→110、影用は414を保持し、各4回のIndirect callとなる。選別有無でColor・Depth・ID・影が完全一致。clockだけでID14907pixel／影874texelが変化し、root／圧縮matrix／引数は不変。遠景0件と定義変更拒否後の旧画像保持も成功した。

実Chrome／Intel gen-12lp・fallback falseで23＋Scene66条件成功。検査時の色用418→120、影用418を保持し、各4Indirect call。rootのCPU参照一致、安定順序／引数範囲、選別前後の画像・影一致、遠景0件、風で影818texelの変化、不正ID衝突時の画像保持、終了GPU0／audio closedを確認した。

独立した実Chromeのtrusted入力12条件で、右drag、W/S歩行とpatch往復、Near／Far、自由移動Q/E、接地時のE拒否、保存復元・Pause・終了を確認。trusted key7／pointer9はブラウザー生成入力で、OS物理deviceの確認とは区別する。

配布SDKだけを使うCoreCLRの追加GPU確認5条件も成功。端数289候補・最大1024候補・1候補・全除外・負の高さを検査し、全root一致と引数範囲／安定順序、各owner終了GPU0を確認した。

GPU queryはwarmup4／近遠各12sampleのstage合計。NativeはRTX4070 Laptop／driverRaw2559803392・1920×1080、ChromeはIntel・1088×520（CSS1207×579から既存transaction上限内へ縮小）。

| Runtime | 近景中央値／p95 ms | 遠景中央値／p95 ms |
|---|---:|---:|
| CoreCLR | 3.270816／4.949184 | 2.760704／5.096832 |
| NativeAOT | 2.522784／3.772064 | 2.892800／3.767456 |
| Chrome WASM | 24.707072／37.158912 | 24.379392／28.377088 |

Chrome近景の追加Computeは配置0.065536ms、compaction0.131072msの中央値。Nativeではgeometry区間へ含める。別runの旧sampleとの時間差を同条件の速度比と扱わず、GPU／extent間も直接比較しない。全frame・compositor・安定60FPSの達成は未認証で、Chromeのstage全体も16.67msを超える。

Cook SPIR-Vは各38file・最大34016byte。shader1MiB／数値64MiB／Web transaction256MiBと、配置bufferの明示診断4MiBを維持。Web peak論理GPUは151791216byte。近遠・移動画像を確認し、選別による地形の穴や草・影の欠落は見られない。試作の疎な植生・形状／材質・細い葉のaliasingは継続課題とする。

旧template／SSGI／N1／N2等481payloadを同byteで保持。結果は`artifacts/instant-game-nature-gpu-grass-indirect-20261024/completion.json`。Source-free SDK・3ゲーム・3製品は同rootの`consumer/consumer-runtime-ws7-79bbafcd/S`、`G`、`B`、export時点sourceは`accepted-source-audit`へ保持。変更22source/spec・14preset・wrapperと配布物の一致も確認した。

不要中間物1118910846byte＋消費側Temp3463210768byte、計4582121614byte論理を整理した。型／小規模probe・最初のshadow所有経路の不一致・Web metadata読取の失敗原本は保持。Chrome事前確認は描画成功後に専用helperの終了処理が失敗したため、対象の隔離serverを回収し、記録を保持した。最終のSDK／Chrome／入力確認は正常に終了している。

試遊は`pwsh -NoProfile -File eng/play-nature-gpu-grass-indirect.ps1`、Webは`http://127.0.0.1:8851/`。右dragで視点、WASDで歩行、Nearで接地／Farで自由移動。Windowsは`-Runtime CoreCLR`／`NativeAOT`、N/Fで近遠を切り替える。

## 制限と次

opaque StandardHalf、identity vertex／固定Mesh、4batch、単一directional mapの限定対応。配置は16方向yawと作者のpolyline道で、旧連続yaw／解析sin道と同一の方式とはしない。遮蔽／Hi-Z・cascade population・動的地形、GPU風のMotion／Temporal AA、接触・押し分け、密度拡大／streaming、実植生素材・impostorとN3以後は継続する。

次はN2の密度・形状／材質と時間品質を改善し、必要なGPU遮蔽選別を計測から選ぶ。N2全体、49カテゴリ、参考作品相当の画質／全frame60FPSの完成とは区別する。
