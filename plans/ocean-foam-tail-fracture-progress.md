# 後方泡の孔・破断の制作進捗

2026-10-11、最終 `stage-v16 / rear-v1`。[実装契約](../spec/ocean-foam-tail-fracture-v1.md)。後方の灰白い全面膜状泡を、輸送済み座標とmean ageで広がる大小の孔・細い白い橋へ変更した。前工程の厚い閉Mesh先端と実水Filmは維持する。実録画は得たが、参考画質と自然な個別気泡の破裂は未達。

## 今回の実装と凍結

変更は `Pipeline.cs`、`AppearanceAssets.cs`、`CoastalRecipe.cs`、`Module.cs` の4game入力。既存atlasのR/G生成式を保持し、Bへ大孔9＋小孔25の固定level setを収めた。Continuous後方のq²/ageと支持付きstrainで孔を拡幅、Rで白い橋を侵食する。水際edgeも同じ尾部の孔を再利用し、fresh Washだけで濃い中心を作る。砂は既存sandWeight、同じmean age・孔、strain=0を使う。

ゲーム所有頂点fieldのzは冗長なrelief heightから同frameのWash Leadingへ変更。x/y/wと最大14cmの水面relief・積微分は保持する。新しいresourceを足さず、既存atlasと公開C#だけを使う。水Filmの反射、前方閉Mesh、既存Sun/Sky/Shadow・History拒否は前工程から継続した。

[rear-completion.json](../artifacts/ocean-waterline-volume/rear-completion.json)はverified。現24game入力/16C#が[stage-v16凍結](../artifacts/ocean-waterline-volume/stage-v16/freeze.json)と全一致し、stage-v15から上記4入力が変わった。今回のruntime19製品は全て同一hashの再利用、Engine Buildなし。記録に含まれる旧Engine v2導入時の「Vulkan2再Build/17再利用」は今回の実績へ合算しない。

成功済み旧focused CPU29・旧suiteは再実行していない。[孔atlas CPU記録](../artifacts/ocean-waterline-volume/tail-hole-atlas-cpu-v1.json)はR/Gのsource不変確認と独立NumPy f32 mirror。数学的周期性・threshold包含と表示応答の補助資料であり、実CompileしたC#のMathFによる画素byte一致やGPU全frame有限性を証明しない。

## 実行・Cook・費用

[Live Compile](../artifacts/ocean-waterline-volume/rear-v1/live-compile.json)は成功、Compile1652.485ms、instantiation946.8198ms。対象はWindows CoreCLR/GPU1、Reference、Continuous、CoastalParametric、Virtual、Material、Gradient、CoastSun Moving、CoastalDay、clumps Auto有効。実条件は[run-conditions.json](../artifacts/ocean-waterline-volume/rear-v1/run-conditions.json)に保存した。

[性能原本](../artifacts/ocean-waterline-volume/performance-rear-v1.json)の実1080p producer/1440×810共有表示は900GPU frame・900Present、Camera899変更。通常表示のimage readback/CPU image transferは0。Captureを通常表示へ合算せず、終了時はproducer/consumer/共有handleを全回収し、retired context=0。

24作者Pass/4History、History世代は各1。実新Cook4、compiler starts9、validated disk hits27。書出された6IRのうち主要3経路は以下。再利用disk IR全件の一覧・全使用Shader予算認証ではない。

| 実書出entry | nodes | Native | resources |
|---|---:|---:|---:|
| oceanAuthoredVerticesWithField | 3612 | 30 | 4 |
| tidalSandMain fragment | 316 | 28 | 7 |
| waterSignalMain | 1722 | 29 | 8 |

既存上限nodes4096/Native32/resources8内。Signalのresource8は上限内で、追加texture resourceを意味しない。Sandの2packageには同規模fragmentと小さいvertexがあり、IR件数をCook数へ足さない。

先頭30frameと6frameごとのCaptureを除いた725sample、sequence31–899を集計した。Capture近傍は残るため、以下を純粋な表示費用や高速化の証明としない。

| 指標 | 中央値 | p95 nearest rank |
|---|---:|---:|
| GPU producer stage | 24.747104ms | 26.638624ms |
| Draw wall | 29.3238ms | 34.1023ms |

集計中native allocationは862,468,416bytes、producer peakは862,648,640bytes。初回Presentは81,613.3129ms。GPU stageは共有publication/copy/Presentを含まず、Drawはhost wall。前工程からの改善・安定60FPSは認証しない。既存論理buffer増分74,784bytesのmetadataは前工程の宣言値で、今回の実native増減測定ではない。

## 実録画と画質

[全景GIF](../artifacts/ocean-waterline-volume/recording-rear-v1/preview.gif)と[後方泡GIF](../artifacts/ocean-waterline-volume/recording-rear-v1/rear-foam.gif)は同runの実PNGから作成した。sequence240–900を6frame間隔、animation step .016666668秒で採取した111枚、GIFは100ms cadence/11.1秒、時間補間なし。全景960×540、後方960×383は原1080pのcrop(0,570,1280,510)を空間resizeしたもの。wall-clock録画、実display FPS、滑らかなloopの認証ではない。[録画原本](../artifacts/ocean-waterline-volume/recording-rear-v1/recording.json)とcompletionに媒体hash・入力PNGを保存した。

実300/360では厚い新しい先端を保持し、[実420画面](../artifacts/ocean-waterline-volume/rear-v1/consumer/aureole-420.png)では後方の大小の開口と細い白い連結筋を確認した。420はその先端が落ち着いて薄くなる時刻で、同画面に盛り上がった閉Meshが常にあるとはしない。孔が水・濡れた砂を露出する一方、白い枝は平坦で板状、粗いGeometry輪郭・大きなwave hump・局所の灰色Filmが残る。全面の泡fillを減らした結果であり、実水Filmを消した結果ではない。前方の閉Mesh厚みは前工程の制作として継続している。

[Pexels 4107141](https://www.pexels.com/video/sea-waves-crashing-the-shore-leaving-spume-4107141/)の実player観察7.82秒では大小孔間の太い白い橋、12.81秒では連結した開口と細枝を確認した。2.45秒の濃い先端と18.29秒の再充填も区別した。既観察2.60/8.43秒と同じく採取時刻で、孔identityの連続追跡は未完。[通常wash写真](https://www.pexels.com/photo/close-up-of-foam-on-sea-shore-19487606/)の厚い縁・後方孔・残留枝も制作条件にした。参照はリンクのみで、動画・写真は再配布していない。

次の対象は、同じ孔と連動した薄い橋のGeometry輪郭・局所の折れと消失、粗格子/wave hump、実時間の孔identityとfresh再充填の追跡。mean-cohortの表示level setを物理的破断、個別気泡solver、一般contact/temporalの完成へ読み替えない。参考画質・安定60・SDK/NativeAOT/他Target/full root/完全owned8MiBは未認証。
