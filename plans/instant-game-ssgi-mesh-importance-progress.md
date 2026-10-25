# SSGI Mesh発光面の重点samplingと混合

2026-10-24。一般Mesh／Probe補完の低ray斑点を減らす追加経路を実装。
公開契約は [scene-ssgi-mesh-importance-v1](../spec/scene-ssgi-mesh-importance-v1.md)。SDK／3Runtimeと実ブラウザーの主要確認を完了。

`CreateImportanceFallback` は発光面の面積比例samplingとProbeのcosine samplingを分け、各PDFとray数で積分する。
8rayの例では4rayずつ。両座標の画素・phase scrambleで固定した半径の配列を外す。
既にscreen外だけを積分した値にconfidenceの残りを再度掛けないよう、明示DisjointVisibility混合を追加。
既存constructor／CreateFallbackは以前の混合・Shaderを維持する。重点経路は32三角形／発光16三角形、4〜32ray。

## SDK前の数値・画像比較

同じ24三角形／8rayのSceneを同一viewで比較。独立fixtureは発光quad＋開口壁、受信点world0／法線+Y。
512×512面積quadratureとdouble精度の最近接triangle oracleで赤のirradiance/piを0.0389446608と求めた。
64×64の実GPU出力に対する二乗誤差は次のとおり。

| Device | 従来MSE | 新MSE | 旧比 |
|---|---:|---:|---:|
| Native Vulkan | 0.1834351981 | 0.0002961498 | 0.16145% |
| Chrome Intel | 0.1791547625 | 0.0002965584 | 0.16553% |

新方式の平均赤はNative0.03870645／Chrome0.03914571。独立積分からの差は約0.61%／0.52%。
このfixtureの比較であり、任意Scene／全画面の画質誤差を示さない。GPUごとのRender texel hash入力も異なる。

実Chromeのfocused15条件で、近景／遠景／mouseのexact screen rawとDepth保持、16phaseのfinite蓄積、世代回収を確認。
完全に重なる高輝度の発光面を追加したNative／Chrome fixtureでも、最近接三角形IDの所有を確認。
640×360／Intel Gen12LP、4warm＋12sampleの補完pass中央値は旧4.784→新3.998ms、計測GPU stage21.823→21.955ms。
clock／背景負荷は固定せず、順序・cache影響を含む短時間比較。presenter／compositor込みの60FPSを示さない。

実画像で近景の暖色の斑点が減った。遠景の細い水平帯は残る。
GI strength0では帯が消えるため、Mesh補完だけでなくscreen GI本体のsampling／self-hitも次の調査対象。
画面内traceは今回変更せず、帯の原因を影と断定しない。

`quality-browser-v1` の失敗はfixtureがScene documentをWeb frameとして読んだため。
FrameJsonへ修正してv2以降で再確認。失敗原本を保持。v2はsampler単独、v3以降はDisjointVisibilityも含む。
`quality-final-ownership/` が三角形ID判定を含む最終focused結果。新例のC# Compileは警告0／error0、Host31＋Scene170を確認。
最初のSDK exportは、この所有判定を追加するため完了前に中止し、別の新規出力へ再exportした。

## SDK・完成ゲームの確認

最終SDKは33profile／1,105payload、参照2,351file。
manifest SHA256は `5a545609319b5240aa20777f7a996f14127ba6c70cce574e495ae8069dcb6ed4`。
Sourceを含まないSDKを `artifacts/instant-game-ssgi-mesh-importance-20261024/consumer/consumer-runtime-ws7-c672a0a2/S` に保持。
同じ親のGに3ゲームsource、Bに3製品を置き、対応するengine sourceは `accepted-source-audit/` へ分離した。

- 独立3空NuGet／CLI cacheと空EM_CACHEから生成・Build。CoreCLR／NativeAOT／実LLVM WASMの各 **Host31＋Scene170＝201条件**。
  C#9file、engine ProjectReference0／SDK DLL7参照。保存・8,192byte PCMを含むHost JSONは3形式で同byte、Scene数値差0。
- 両Windowsは各180Present。Camera52／45、移動16。renderer各456/456、presenter23/23／24/24、handle各9/9、通常画像readback0。
  補完15＋Mesh／Probe4条件、加算のCPU参照誤差0、energy倍率誤差0。不正GPU候補の拒否／元HDR保持と候補回収を確認。
- 実Chromeは109＋Scene170条件。Intel Gen12LP／fallback false、880×424。近遠／mouseの実画像、Probe・GI・蓄積の切替と復帰、終了GPU0／audio closed。
- 別のtrusted CDP Input 15条件。右drag／W・S、近遠、LOD途中weight0.28125と5段階、paused画像の切替復帰。
  keys2／pointers2、エラー0、終了GPU0／audio closed。ブラウザー生成のisTrusted入力で、OS物理deviceの確認とは分ける。
- 旧template／全SSGI presetの401payloadが同byte。旧Mesh／Probeの完全Planも新DLLで同SHA256。
  3 Runtime各34SPIR-V、最大862,968byteで1MiB上限内。64MiB numeric／Web256MiB transaction枠も変更していない。
- Windows37PNG組中36同byte。`gpu-rejected.png` は戻り途中のcamera uniformが最大5e-6異なる画像として保持。
  固定条件での不正補完候補のHDR保持は各Runtime内で別に確認している。

完成ゲームの凍結Scene／camera、phase0／reuse0設定、4warm＋12sampleの中央値は次のとおり。
内部履歴は成功描画に伴ってcommitが進み得る。clock／cache／背景負荷は固定しない。

| Runtime | extent | 補完pass | 計測GPU stage |
|---|---|---:|---:|
| CoreCLR／RTX4070 Laptop | 1920×1080 | 1.388ms | 8.210ms |
| NativeAOT／同GPU | 1920×1080 | 1.351ms | 8.238ms |
| Chrome／Intel | 880×424 | 7.012ms | 35.127ms |

異なるdevice／extent間の速度比や全frame 60FPSの認証ではない。Nativeはpresenter、Webはcompositor／画面表示を含まない。
今回の目的は少数rayの品質改善であり、全体の速度改善を主張しない。

実画像：[近景](../artifacts/instant-game-ssgi-mesh-importance-20261024/accepted-browser/browser/003-offscreen-near-on.png)、
[遠景](../artifacts/instant-game-ssgi-mesh-importance-20261024/accepted-browser/browser/005-offscreen-far-on.png)、
[mouse移動後](../artifacts/instant-game-ssgi-mesh-importance-20261024/accepted-browser/browser/007-offscreen-mouse-on.png)。

[試遊](http://127.0.0.1:8837/) ／ [機械集計](../artifacts/instant-game-ssgi-mesh-importance-20261024/completion.json)。
起動は `eng/play-ssgi-mesh-importance.ps1`。近遠button／右drag／WASD・QE、G／F／I／TでGI・画面外・Probe・蓄積を操作できる。

## 整理と次の範囲

作業内のSDK重複・Cook work・試験profile等1,818,855,284byteと、専用Tempの3,523,602,536byte、
計 **5,342,457,820byte論理**を整理。最終SDK／G／B、対応source、GPU・画像・失敗原本を保持した。
作業フォルダー外のSDK export領域2件の削除は、自動承認レビューが共有データとの区別不足を理由に拒否。
その2領域は削除せず保持し、安全な作業内の整理へ限定した。[整理記録](../artifacts/instant-game-ssgi-mesh-importance-20261024/cleanup-total.json)。

次は画面内SSGIの固定したray半径・confidence／self-hitを可視化し、遠景の帯と画面内発光面の低ray斑点を改善する。
大規模BVH／自動capture／変形・per-ray reactive、frustum境界品質、Cornell評価と全49カテゴリは継続項目。
今回の主要経路確認を全Target・写実品質の正式受入とは扱わない。
