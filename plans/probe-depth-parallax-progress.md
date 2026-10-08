# 非AABB形状のDepth補正とfallback比較

2026-10-06の後続は[実SceneのSSR＋Probe合成とfallback比較](screen-probe-hybrid-progress.md)。公開材質応答・反射項交換を作者Passへ接続し、Windows代表で4方式×2Cameraを比較した。2 Probe完全保存容量はユーザー判断で後回し。以下の次工程はDepth比較時点の履歴として読む。

2026-10-06の「次は非AABB形状の補正とfallbackの比較よろしく」で実装・測定した。[公開契約・標準C#例](../spec/probe-depth-parallax-v1.md)、[前工程の色分解・配置](probe-colour-and-reflection-placement-progress.md)、[制作ロードマップ](llm-rendering-authoring-roadmap.md)を参照する。

保存済みSPVのfirst-hit Depthから補正方向を作り、作者がBox・未補正Cube方向・outside色を選ぶ公開APIを追加した。今回の不規則Workshopでは2Camera合算でnorth Probeの方向精度が改善し、east Probeは悪化した。northもCamera1では悪化するため、全Viewでの改善保証にはしない。全Probeへの既定適用はせず、donorごとの明示選択に保つ。補正のHitを実形状hitや反射先の可視性の保証にしない。

## 公開制作と実行

- `StaticProbeVisibilityBinding.TraceReflection/TraceRay`からtyped Position／Direction／Hit／Distance／BracketWidthを取得する。Forward MaterialとDeferred G-buffer照明builderに同じ式を生成する。
- `StaticSpecularProbeDirectionBuilder`がdonorごとの既存Box方向・未補正ray・Surfaceを受け、`MaterialSpecularProbe.Radiance(..., sampleDirection: ...)`の実Cube samplingへ接続する。coverage callbackは独立して残し、補正と遮蔽を作者が別々に組み立てる。
- 既存Factorのexact経路・SPV出所検査を維持する。新GPU資源、Shader ABI、低水準Binding、固定Sample分岐を追加しない。不正options・異なるGraphを具体的に拒否する。
- Catalog v28の`material.specular-probe`から新APIと制作例を発見する。21契約・全UTF-8 32,766bytesで既存32KiB以内。全4Texture／4096node／32Native／保存予算は維持する。

既定は16 step＋4 refine、MaxDistance8、OriginBias .05、幅上限 .04、AxisBias .02。現在のeager Graphでは17 coarse＋4 refine＝21回のDepth評価／donorで、hit後も式を評価する。性能向上としては扱わない。詳細・値域・有限性は公開契約に記載した。

## 同じ入力による比較

入力は前工程の`artifacts/probe-colour-and-placement/placement-integrated-core-v1`にあるeast／northのSPB＋SPV。C32、Specular8、Capture near .05／far12、同じCube全mip・BRDF・influence・receiver SPVを使い、新Bakeを行わない。入力hashをsummaryへ保存する。現在Sourceの最新性を自動認証しない。

斜め壁・柱・戸口を含む既知Workshopについて、2Camera、3receiver plane、48×32のForward描画を測定した。各Camera74重要query、計148queryは実triangle参照の117hit／31missを含む。donor単位は2×148＝296queryである。各Cameraにつき6診断＋4HDRの計20 raw（491,520bytes）と、4HDR×2Cameraの8PNGを保持する。通常Drawに画像readbackを追加せず、比較時だけCaptureする。

GPUの位置・view診断から再現したCPU探索は、Shaderとの演算契約の照合にだけ使用する。品質の参照は固定Sceneの実triangle first-hitで、保存Depthのhitをoracleにしない。Deferredは公開式生成を確認し、以下のGPU品質測定はForwardに限定する。

## 方向品質とfallback

両RuntimeでGPU rawとsummary角度が一致した実測。角度は各donorで同じ実hit117点を合算し、p95はnearest rank。outsideは方向を持たない点があるため、その有効部分集合を別表にする。

|donor／構成|平均角度°|p95°|最大角度°|
|---|---:|---:|---:|
|east：Box|3.597691|20.853970|126.033826|
|east：Depth＋Box|4.916588|20.917571|124.667773|
|east：Depth＋未補正ray|6.651491|33.941360|124.667774|
|north：Box|5.325032|45.617917|76.215028|
|north：Depth＋Box|3.526497|19.871344|76.215028|
|north：Depth＋未補正ray|12.860517|85.853099|143.492533|

|outsideの方向がある実hitだけ|有効点／117|平均角度°|p95°|最大角度°|方向を失う実hit|
|---|---:|---:|---:|---:|---:|
|east|111|4.822058|20.054508|124.667774|6|
|north|102|3.202951|18.177645|26.472410|15|

outsideの平均はfallback失敗点を除いた値であり、全117点での精度改善としない。未補正rayの値は保存GPU診断から同じ公開方向式を再構成した角度で、直接生成したBox／Depth＋Boxのsummary角度との再構成差も解析に残す（最大7e-6°未満）。northのCamera別平均はCamera0の64hitで8.942°→2.568°、Camera1の53hitで0.958°→4.684°。合算で有効な選択も各Viewを改善するとは限らない。

|Depth探索の観測|east|north|
|---|---:|---:|
|補正Hit／全148query|118|119|
|fallback query|30|29|
|実形状missなのに補正Hit|7|17|
|実形状hitなのに補正miss|6|15|

Hitは捕捉shellの可視→不可視区間である。silhouette／有限texelの不連続やProbeから隠れた形状を区別できず、誤hitと見落としが残る。今回の条件でBoxはeastに適し、northにはDepth＋Boxが平均・p95で有効だった。未補正ray fallbackを品質改善として推奨する結果は得ていない。Sceneごとの計測を前提にdonorごとに選ぶ。

## 遮蔽・HDRの切り分け

Box、Depth＋Box、Depth＋rayは同じreceiver coverageなので、隠れdonorの受理14、実hitでdonor無し6、平均隠れ重み0.041080395は変わらない。Depth＋outsideは補正miss donorを落とすが、隠れdonor14と平均隠れ重みは同じで、実hitのdonor無しは10に増える。59 fallbackはdonor単位であり、最終outside色だけになるpixel数ではない。

8HDR構成のGPU対公開式参照は両Runtimeで既存0.006以内。最大差はBox／Depth＋BoxでCoreCLR 0.005528138、NativeAOT 0.005528169、Depth＋ray／outsideは両方0.004979548である。同GPU rawに対するCPU参照のRuntime差約3.03e-8を残す。この差は今回の演算契約で、理想的な反射radianceとの画像品質を証明しない。前工程の低roughness AABB Box2条件のfailedと閾値0.006は変更しない。

## 保存容量と限定確認

2donorの補正Graphは4Texture、Depth＋Box／rayで1,712node・21Native、outsideで1,714node・21Native。pair DPVは398,721bytesで受理するが、SPB／SPVまで所有するTPB2は既存512KiBを超え、`PROBE_PIPELINE_SIZE`で明示拒否した。上限を増やして成功扱いしない。

単一east donorの同じDepth＋Box制作はowned TPB2 334,824bytesで、元入力fileや再Cookを使わないcold LoadのHDR／RGBA／再保存全bytes一致を確認した。2donorの所有保存・Console候補接続まで完了したとは扱わない。

CoreCLR `gpu-core-v4`とNativeAOT `gpu-native-v4`は各105検査passed、各23 RendererのCreated＝Destroyed＝2,186、live0／allocation0／poison0。GPU対CPUのHit差0、距離差0、方向差最大4.7126e-7（基準.0003以内）。通常Drawの画像readback0を確認した。両Runtimeの20 raw・8 PNG・pair DPV・single TPB2、全30file／1,228,265bytesが全bytes一致した。

## 原本・実行入口

実行入口は次の公開CLI。outputには新directoryを指定する。

```powershell
eng/engine.ps1 render probe depth-parallax --input artifacts/probe-colour-and-placement/placement-integrated-core-v1 --output artifacts/my-depth-cpu
eng/engine.ps1 render probe depth-parallax --input artifacts/probe-colour-and-placement/placement-integrated-core-v1 --output artifacts/my-depth-gpu --shaders artifacts/render-resources/shaders-v1/a --gpu
```

原本は`artifacts/probe-depth-parallax/gpu-core-v4`と`gpu-native-v4`の`report.json`／`summary.json`。Core製品は`products/core-v4`、Native製品は`products/native-v4`。解析scriptと集計は`design/aggregate-gpu-comparison.py`／`design/gpu-core-native-v4-aggregate-v2.json`。担当8 source／CLIをBuild・GPU前後でhash照合し変更0、全依存閉包のsnapshot認証とは分ける。入力pair・fixed Shaderと実行製品を最終`acceptance-v1.json`へ記録した。公開CPU CLIの59検査、実Catalog v28の新API出力、引数／Shader不足のBuild前拒否3条件を確認した。独立した読み取りレビューで実装・参照母数・測定表・保存制約の重大な矛盾は見つからなかった。

初回build-v1のstruct式誤り、CatalogのTPB1 unsupported記述不一致、gpu-core-v3の2donor TPB2予算超過を原本に残した。最終v4は比較を最後まで取得し、pair保存の拒否とsingle保存の成功を別に判定する。既存Cube、参照幾何、品質基準・保存上限を変更しない。

## 次の範囲

first-hit shellに無い情報が主な制約である。次は反射先を含むfull Sceneで、公開SSRとProbeの明示合成・confidence／fallbackを比較する。斜め法線・Box境界とdonor選択を併せ、未知領域の暗化だけを成功としない。2donor保存容量の削減は、一般Shader表現の共有化や保存形式の別工程として扱い、単純な上限拡大を前提にしない。

必要なConsole制作統合、全Deferred品質、動的GI／多bounce／streaming、一般Scene品質、1080p性能／長期60、他Target、LLM制作評価、全旧回帰／CI／正式保存点は本比較の受入外である。
