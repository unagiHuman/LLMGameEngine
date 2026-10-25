# SSGI Hi-Z対応の進捗

2026-10-23。選択levelの保守的Hi-Zでfine Depth読取を省く経路と、full seed／最初の縮小の融合を実装した。固定SDK-v3からソースなし・3空cache／空EM_CACHEの3Runtimeと実GPU／実Chromeの主要経路を確認済み。処理時間の改善は未達で、可変stepの階層traversalとgateの演算削減を残務として記録する。

## 固定SDKと再現

- manifest SHA256：`96cf32e402816856189f407bdd889a2127d6511fe0a01311c131c9be5401d8f9`。
- 33 profile／1035 payload／参照2327 file。
- Source-free SDK：`artifacts/instant-game-ssgi-hiz-20261023/consumer-v2/consumer-runtime-ws7-e34fc402/S`。同じ親の`G/{CoreCLR,NativeAOT,Wasm}`と`B/...`が生成source／製品。
- 参照source：`artifacts/instant-game-ssgi-hiz-20261023/accepted-source-audit`。Build入力には使わない。
- 起動：`pwsh -NoProfile -File eng/play-ssgi-hiz.ps1`。Wasm既定／8815、`-Runtime CoreCLR`／`NativeAOT`にも対応。右drag＋WASD／QE、G／TまたはSSGI／蓄積button。
- 新規生成：固定SDKの`new-ssgi-hiz-game.ps1 -Name SurfaceGame -OutputDirectory <new-path>`。通常の`build-game.ps1 -Runtime CoreCLR|NativeAOT|Wasm`を使う。固定.NET10.0.401／Slang2026.19／Emsdk3.1.56。
- `consumer-v2/report.json`の元Temp pathは、`eng/sdk-consumer-report.ps1`の`Read-SdkConsumerReport`で移動後`runtime-report.json`へ解決する。

[公開契約](../spec/scene-ssgi-hiz-v1.md)。[全体計画](ssgi-implementation-plan.md)のSG6のうち、Hi-Z資源／保守的gateとSG7・SG8の今回範囲。

## 実装

`ScreenGlobalIlluminationOptions.HiZLevel`は既定0、明示1〜6。既存のHi-Zなしgraphを保つ。`Compose`は現在opaque DepthからRender level1〜Nを宣言し、`Trace`の明示hierarchy overloadへ同じViewのlevelを渡す。`ScreenDepthHierarchy.SeedReducedView`が4子のseedと最初の縮小を融合する。min／max device depthとany／all surface、ceil除算・NPOT端の複製は従来のseed→reduceと一致する。

receiver／ray projectionが有効な位置だけでrangeを問い合わせる。面がないcell、またはView depthの単調性とmin depthからrayが手前と証明できる位置ではfine Depthを読まない。余白max(1e-4,abs(rayDepth)*1e-5)を使い、証明できなければfine Depthへ戻る。ray／refinement位置、厚み、ray数、PDF、seed、hit選択、全ray平均を維持する。`ssgiHiZ`は0で参照比較、1でgate有効。範囲外値はGPU数値検査で拒否する。

これは選択levelの深度読取culling。cell境界まで進む可変stepの階層traversalは残っている。IR／Plan／Web packetの新schema、SSGI専用のBackend描画列、通常のreadback／CPU階層生成は追加していない。opaque Depth／ID、2 half History、Motion／reactiveとGPU成功後commitを保つ。

## 配布・CPU

エンジンsourceを含まないSをコピーし、Runtimeごとの独立した3空NuGet／CLI cacheと空EM_CACHEから生成・Build・実行した。CoreCLR／NativeAOT／実LLVM WASMとも各159条件＝Host31＋Scene128。9game C#／7engine DLL、engine ProjectReference0、SDK local feedのみを確認した。Host JSON／40-byte保存／8192-byte PCMは3形式で同byte、122-byte LOD保存も維持。WASM Scene数値差0。Builder owner GUIDだけを全単射対応し、generation suffixと元JSON hashを検査する。

既存303templateとsingle-frame／静止temporal／Motionの全SSGI preset payloadは同byte。旧single-frame graph `c0fe429bc2fcc1991ee3048a8c753779567650ef61d4b9e57eaca83a75d8a38d`、静止temporal graph `ba7f50835f4be7b80e7c55bd2530acaeec268c49f1e0b81e64dca57ec0399d87`を最終SDK DLLでも維持した。関連15engine sourceのsnapshot一致と、既存Web Motion／uniform CPU39条件も確認した。

## 実GPUと見た目

両Windowsは各180Present、近遠／InputActionMapの右mouse sample・W移動16frame、Camera52／45。Hi-Z／参照比較6条件は、近景・遠景・回転・正射影・近平面のraw GI／HDR／Depth／IDの全値一致と、3階層の全recordのCPU一致。差最大0。通常画像転送0、renderer365/365・presenter23/23・handle9/9を全回収。

既存GI10、時間品質9、Motion／reactive11条件も両方で通過。時間二乗誤差比.1972559774、時間blend誤差7.450581e-9。動体10,058pixelの移動donor参照、CPU最大誤差3.7252903e-9、局所拒否236,705／影響外再利用60,488、違反0。LOD共通Depth11,692pixelのmask不一致0・ID穴0。

Windows29PNG組中28組同byte。戻りCamera補間途中の既存名`gpu-rejected.png`だけ2,298pixel／最大8階調差。実際のLight拒否等は一致する。原本と`pixel-comparison.json`を保持した。

実Chrome headless／Intel gen-12lp／fallback falseで80＋Scene128条件。実描画928×448、65×33→half33×17とHi-Z33×17／17×9／9×5を確認。近遠・回転・奇数extentでHi-Z有無のraw GI／HDR／Depth全値一致、3階層のCPU一致。時間誤差比.1940092044、動体1,700pixel／CPU誤差2.48352687e-9、局所拒否44,276／影響外13,731、違反0。GPU0／audio closed。近景・遠景・mouse移動の実PNGを目視確認し、重大な光漏れ・影の破綻を認めなかった。球のLOD途中のordered coverageは既存仕様。

追加の実Chrome trusted入力11条件も通過。keydown3／pointer2、近遠button・右drag＋WASD、S後退でLOD weight .203125、0／25／50／75／100%の5実画素、GI／蓄積切替・通常loop復帰・GPU0／audio closedを確認。Chrome DevTools Inputによるbrowser生成isTrusted経路で、DOM dispatchEventを使わない。OS物理deviceの確認ではない。

## 容量と処理時間

初期4階層は1080pで数値buffer77,241,600byteとなり、既存64MiB予算で拒否された。最終版はlevel0を保持せず、3階層10,886,400byte、全宣言数値buffer44,064,000byteへ削減した。64MiBとWeb二世代transaction256MiBの上限を維持する。Webの928×448は既存hostの二世代fitで選ばれた実extentで、上限を上げていない。Hi-Z部分2,182,656byte、奇数65×33では12,144byte。

同じWindows1920×1080の180frameから先頭10を除いた170標本。GPU stage合計中央値はCoreCLRで参照5.864112→Hi-Z15.109952ms、NativeAOTで6.462128→17.534816ms。Hi-Zのp95は30.309792／62.361184ms。allocationは447,389,600→458,276,784byte。追加range取得と投影・検査の費用があり、今回の構成の速度改善は未達。既存の既定HiZLevel=0を維持した。参照run中はSDK Buildも行われていたため、CPU wallを制御済みの速度比較とは呼ばない。

Chrome928×448の4warmup＋12標本の旧scope GPU stage合計中央値41.353216ms／p95 43.90912ms。query用64KiBを含む測定と通常の論理byteは`performance.json`に分離している。gate有無だけを比べる診断では両方とも階層生成・保持を行うため、階層なし全体への純増費用とは区別する。OS compositorを除くscopeで、両Backendの数値を同条件の速度比較にせず、全frame60FPSも認証しない。

次の性能残務は、保守的なcell境界移動／可変step、query頻度と再構成・guard演算の削減、同条件のframe全体評価。変形／画面外GI補完・per-ray reactiveと49カテゴリ全体の受入も継続する。

## 失敗原本と整理

初回Compileの局所変数名衝突、初期SDK-v2のWindows数値予算拒否、先行Chromeの旧120条件assertを保持。先行ChromeではHi-Z全値一致を確認したが、最終受入へ混ぜていない。修正後の固定SDK-v3で3空cache／空EM_CACHE、両Windows、実Chromeとtrusted入力を再確認した。検証の許容値は緩めていない。

専用中間SDK／Cook／export stage／Chrome profileとTempの論理10,120,243,309.0byteを整理。最終S／G／B、参照source、画像・品質・失敗原本を保持した。Tempのcopy後削除を含む論理量で、物理空き容量の増加量ではない。以前の試遊や共有工具／cacheは整理対象にしない。

集計：`node eng/verify-ssgi-hiz-results.cjs artifacts/instant-game-ssgi-hiz-20261023`。個別入口は`eng/verify-ssgi-hiz-sdk.ps1`／`-window.ps1`／`-browser.ps1`／`-input.ps1`。固定結果は`completion.json`、`performance.json`、`cleanup.json`。
