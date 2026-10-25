# N2 GPU草の頂点風・一括描画

2026-10-24、「草はgpuで実装できるの？」に続く「それでよろしく」「続きを」で、[入れ子LOD・連続密度](nature-vegetation-transition-progress.md)の草をGPU頂点変形とinstanced drawへ接続した。公開契約は[仕様](../spec/nature-gpu-grass-v1.md)。配置・距離選別のCompute／Indirect化は次工程とする。

## 実装

- `RenderGrassWind`、`ForwardScene.GpuGrassWindTick`、`ForwardInstance.GpuGrassWind`を公開。根元のmatrixを固定し、64Hz整数時計から256秒周期の風を計算する。高さの二乗による曲げと逆Jacobian法線を、色・masked shadowの共通頂点処理へ接続した。
- `VegetationMeshBuilder.GrassBlades`でplaneごと5本・各4segmentの葉を生成。最大の曲げを包む境界頂点を持ち、草のmatrix／頂点を毎Tick更新しない。樹木は従来のCPU風を維持する。
- 既存208byte frame／160byte instanceの予約領域を明示opt-inで使う。owned Scene schema8／Web packet12、共通Web vertex ABIの版を追加し、材質・clock・flag・Meshの検査と失敗時保持を接続した。
- 材質／Meshを揃えた草を色・影とも最大4drawへまとめる。CPUは配置と距離による群の選択を行い、提出した草群の視錐台外の頂点はGPU clipへ任せる。Compute compactionやindirect drawを実装済みとはしない。
- 新presetと配布`new-nature-gpu-grass-game.ps1`を追加。元のN1・N2・SSGI等の466payloadを同byteで保持した。

## 確認

対象Buildは警告0・error0。CPU63条件は根元／matrix不変、法線の独立有限差分、bounds、長い時計、owned roundtripと既存地形／歩行を含む。SPIR-Vの色・影とWGSL共通頂点の事前compileも成功した。パケット12は659instance／710972byteの所有データとしてWeb検査を通る。

SDK33profile／1175payload、manifest SHA256は`f34dca2a5f70f11dde21369827d331fdde2132d9d85a5bfd80ba45d9e193e8a6`。export時点の参照source2368fileを保持した。

Sourceなし・3空NuGet/CLI cache／空EM_CACHEからCoreCLR／NativeAOT／LLVM WASMを生成・Buildし、各94条件（Host31＋Scene63）を確認。9game C#／Engine ProjectReference0／配布7DLL限定。Host保存／PCMを含む結果は3形式で同byte。

両Windows各180Present、近遠／マウス視点移動・接地歩行61frameとpatch越え、通常readback0。renderer422/422・presenter23/23・handle9/9を回収し、8組のPNGは同byte。草だけの414instanceは個別414drawから色4／影4drawとなり、Color・Depth・ID・Shadowが完全一致。matrixを変えず時計0→64でID18187pixel／影868texelが変化し、instance uploadの再利用を確認。不正材質の拒否後も受理画像を保持した。

実Chrome／Intel gen-12lp・fallback falseで23＋Scene63条件成功。草418instanceの個別描画と色4／影4drawの画像・影が完全一致し、時計だけで影821texelが変化した。flag不正時の画像保持、終了GPU0／audio closedを確認。既存の距離fadeと逆方向の復元も維持する。

実Chromeの独立trusted入力12条件で近遠、右drag、W/Sの地形歩行・patch往復、自由移動Q/E、接地時のE拒否、保存復元・Pause・終了を確認。trusted key7／pointer9はブラウザー生成入力であり、OS物理deviceの確認とは区別する。

GPU queryはwarmup4／近遠各12sampleのstage合計。NativeはRTX4070 Laptop、driverRaw2559803392、1920×1080。WebはIntel、1088×520（CSS1207×579から既存transaction上限内へ縮小）。

| Runtime | 近景中央値／p95 ms | 遠景中央値／p95 ms |
|---|---:|---:|
| CoreCLR | 1.918304／48.787968 | 1.790944／2.211008 |
| NativeAOT | 1.922496／49.250976 | 1.794912／2.218560 |
| Chrome WASM | 13.828096／15.990784 | 11.599872／21.299200 |

異なるGPU／extentを直接速度比較しない。今回の形状は旧cardと異なるため、旧サンプルとの時間差を同一画質の速度改善とは扱わない。近景Nativeの跳ねを含め、全frame／安定60FPSの認証は未達。

Cook SPIR-Vは各36file・最大34016byte。shader1MiB／数値64MiB／Web256MiB／診断1回4MiBを維持し、Web peak論理GPUは151560520byte。近遠の実画像を確認し、地形の破断や根元の浮きは見られない一方、低密度の試作植生・針状の葉・subpixelちらつきは継続課題とする。

結果は`artifacts/instant-game-nature-gpu-grass-20261024/completion.json`。Source-free SDK・9C#の3ゲーム・3製品は同rootの`consumer/consumer-runtime-ws7-dcb034ef/S`、`G`、`B`、export時点のsourceは`accepted-source-audit`へ保持。重複SDK／Cook中間物／停止済みprofile等1018290492byte、消費側Temp3460133152byte、計4478423644byte論理を整理。事前probeのsandbox build失敗と誤ったIDisposable指定の失敗logは保持する。

試遊は`pwsh -NoProfile -File eng/play-nature-gpu-grass.ps1`、Webは`http://127.0.0.1:8849/`。右dragで視点、WASDで歩行、Nearで接地／Farで自由移動。Windowsは`-Runtime CoreCLR`または`NativeAOT`、N/Fで近遠を切り替える。

## 次

次は配置・距離／視錐台選別のGPU Compute化とcompaction／Indirect接続を、所有・容量・失敗保持を伴う別工程として進める。現状はopaque StandardHalf／固定topology、Motion／追加layer／generated geometryを併用しない限定対応。風Motion／Temporal AA、coverage mip、実素材・両面透過、樹木の枝階層・impostor、密度拡大／streamingとN3以後、49カテゴリ・写実品質／全frame60FPSは継続する。
