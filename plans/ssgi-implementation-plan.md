# SSGI 実装計画

2026-10-23。状態はsingle-frame初期版・静止Worldの時間蓄積とrigid Motion／局所reactiveの受入完了。[動体対応](instant-game-ssgi-motion-progress.md)を参照。[時間蓄積](instant-game-ssgi-temporal-progress.md)を参照。[実装進捗](instant-game-ssgi-progress.md)を参照。ユーザー確認済み：対象はSSGI（Screen Space Global Illumination、画面空間GI）。

既存のDeferred、画面空間レイ、Guide、History、Vulkan／WebGPUを使い、可視の壁や発光面から周囲へ移るDiffuseの間接光を追加する。まずopaqueの1 bounceを正しく表示し、空間フィルター、時間蓄積、G7 SDK配布へ順に接続する。

## 最初の完成範囲

- opaque DeferredのDiffuse間接光。Directional／Point／Spotの直接光とEmissionを光の供給元にする。
- 白い床への赤／緑の色移り、発光面の照り返し、遮蔽物と光源変更への応答を表示する。
- 近景／遠景、右ドラッグ＋WASD／QE、Camera cut、LOD切り替えを検証する。
- CoreCLR／NativeAOTのVulkanと、WASMの実WebGPUブラウザーを対象にする。
- エンジンソースなし・Runtime別の空NuGet／CLI cacheと空EM_CACHEから生成・ビルド・実行できるSDKを提供する。

画面外・手前の面の裏側の情報はSSGI単体では取得できない。初期版のmissは寄与0と明示したconfidenceを返し、後段で既存Probe／Environmentとの補完を選べるようにする。[EpicのSSGI資料](https://dev.epicgames.com/documentation/unreal-engine/screen-space-global-illumination?application_version=4.27)も、可視範囲への依存と他の間接照明方式による補完を説明している。

透明物体のGI受信／発光供給、透過光、鏡面GI、多bounce、画面外の完全な動的GI、Lumen相当のSurface Cache／HW rayは拡張項目とする。既存のProbe型動的GIは別方式として維持する。

## 利用できる基盤と必要な接続

|対象|現在利用できるもの|今回の作業|
|---|---|---|
|Surfaceと照明|[G-buffer](../spec/deferred-gbuffer-v1.md)のBaseColor／Metallic／Normal／Roughness／Emission、Depth／uint Object ID、[照明成分の合成](../spec/surface-lighting-authoring-v1.md)|Donor用のDirect DiffuseとEmissionを供給し、receiverのDiffuse応答を一度だけ適用する。現在の`MaterialLighting.Direct`はDiffuse＋GGX Specularなので、そのままDonorに使わない|
|投影と交差|[ViewDepth投影](../spec/render-projected-view-depth-v1.md)、[投影レイ](../src/Engine.Rendering/ScreenSpaceReflectionProjected.cs)、[Hi-Z](../src/Engine.Rendering/ScreenDepthHierarchy.cs)の実View extent対応|SSRの交差・投影の処理を再利用し、任意方向のDiffuse rayへ一般化する。反射方向をDiffuse samplingに流用しない|
|空間のノイズ除去|[Depth／Normal／exact ID付きフィルター](../src/Engine.Rendering/ScreenSpaceDenoise.cs)、[Guide直読](../spec/render-packed-buffers-and-guide-v1.md)|Diffuse信号のfilterと、半解像度からの境界を保つupsampleを追加する|
|時間蓄積|[Temporal](../src/Engine.Rendering/TemporalScreenSpaceEffects.cs)、[packed Surface履歴](../src/Engine.Rendering/PackedTemporalSurfaceHistory.cs)、GPUの完了後swap／Reset|GI信号の履歴、radiance変化、LOD・遮蔽変化による再利用拒否を追加する|
|History extent|[色HistoryはRender extent、NumericHistoryはextent指定可能](../src/Engine.Rendering/RenderAuthoringResources.cs)|半解像度GIの型・保存・Copy契約を決める。必要なら色Historyへextent指定を一般機能として追加する。数値Historyへ色の意味を無断で付け替えない|
|Web実行|[汎用WebGPU](../src/Engine.Rendering.WebGpu/webgpu-authoring.mjs)にはCompute／Guide／Motion／Historyの経路がある|SSGIで使う組合せをCook／Target検査／実GPUで照合する。Web全体を再実装しない|
|G7 SDK|[SurfaceGameCook](../src/Engine.Rendering.WebGpu.Tool/SurfaceGameCook.cs)はStandardHalfと限定Pass列を検査する|追加Lighting出力・数値Pass・Historyを含む一般のPlanを、配布Cookと独立Hostへ通す。SSGI専用の固定描画列をBackendへ埋め込まない|
|画面外の補完|[既存のProbe型動的GI](../spec/dynamic-gi-runtime-v1.md)|最初は寄与0を明示。Probe／Environmentを接続する段階では、同じ間接光を二重加算しない合成を選ぶ|

## 描画と数値の契約

```mermaid
flowchart LR
    G[G-bufferとDepthとID] --> D[直接DiffuseとEmissionのHDR]
    G --> T[半解像度のDiffuse ray]
    D --> T
    T --> S[空間フィルター]
    S --> R[時間再投影と履歴検査]
    H[前成功frameのGIとSurface履歴] --> R
    R --> U[境界を保つupsampleとDiffuse応答]
    U --> C[既存opaque HDRへ合成]
    C --> A[既存の透明合成]
    A --> O[Tone mapとPresent]
```

GIの信号は線形HDRの`irradiance / pi`を基準にし、最終合成で既存材質のDiffuse応答を一度だけ掛ける。Donorは現在frameのEmission＋影を含むDirect Diffuseとし、SSGI合成後の色を再入力しない。鏡面ハイライト、Tone map、sRGB値をDonorへ混ぜない。これにより意図しない多bounceと明るさの発散を防ぐ。

cosine-weighted hemisphere samplingを初期方式にし、PDFと推定量をSG0で明文化する。validity、rayのmiss、confidence、遮蔽は異なる値として扱う。hitしたray数だけで平均を取り直して明るさを持ち上げない。AOを暗さとして乗算しただけではGIの受入にしない。

交差判定のthickness／最大距離／self offsetはworldまたはlinear ViewDepthの単位で定義する。device depthへworld単位の厚みを直接足さない。幾何法線をoffsetと自己交差抑制に、shading normalを材質応答に使い、薄い面・裏面の扱いも明示する。

stochastic samplingのseedと表示frame列を固定できるようにし、Simulation Tickやゲームの権威ある乱数へ影響させない。通常描画で画像readback、CPU経由のGI転送、毎frame Cook／GPU資源作成を追加しない。

SSGI無効の構成には追加Pass／Historyを持たせず、既存の描画と保存契約を保つ。IR／Plan／Web packetの拡張が必要な場合は利用時だけ版を上げ、旧schemaと既存SDKの読込・失敗保持を回帰確認する。

## 実装する順序

single-frame版と静止Worldの時間蓄積は受入済み。残る範囲を含め、各段階で公開C# API、必要なIR／Plan保存、Target診断と小さいCPU／GPU検証を揃える。以下のAPI名・template名は実装時に確定する。

|工程|作業|完了条件|
|---|---|---|
|SG0 契約と評価Scene|SSGI方式を確定する。座標、HDR単位、sampling／PDF、miss、厚み、半解像度、History reset、fallbackを定義する。赤／緑の壁・白床・発光面・移動遮蔽物の評価SceneとGI無効のbaselineを保存する。SDKへのPass／Resource接続と全メモリの不足を一覧にする|仕様とCPU参照式、評価するpixel領域、変更対象、メモリ台帳が確定する|
|SG1 Lightingと資源の接続|Direct Diffuse／Specularを明示分離し、Donor HDRとreceiver応答を公開式で生成する。Guideと半解像度Historyの経路を整える。G7の配布Cookで追加出力・一般Passを扱える構成を作る|Directの旧結果を維持し、DonorにSpecularや既存GIが混入しない。必要な最小PlanをVulkan／WebGPUへCook・表示できる|
|SG2 単一frameのGI|bounded ray marchとrefinement、半球方向生成、自己交差・画面外・背景・裏面の処理を実装する。初回は時間蓄積を入れず、単純な走査を参照経路に残す|間接光だけの表示で色移りと発光の反応が出る。黒いDonorの寄与は0。小Sceneの交差／平均がCPU参照と合う|
|SG3 空間フィルターと合成|Depth／Normal／IDを使うDiffuse filterと半解像度upsampleを実装し、opaque HDRの後・透明合成の前へ入れる。GI無効／raw／filtered／confidenceを表示する|輪郭・薄い面を跨ぐ色漏れを抑え、Depth／IDはGI無効時と一致する。Intensity0と無効化の契約を区別して確認する|
|SG4 時間方向の安定化|GIとSurfaceの履歴、再投影、Depth／Normal／exact IDによるreject、近傍clamp、history age／weightを実装する。まず静止geometry＋移動Cameraで確認する|固定seed列の蓄積を数値照合し、camera移動とcut・resize・cold復元で残像を抑える。失敗frameで履歴を進めない|
|SG5 動くSceneとLOD|前成功frameのMotion／incarnationをG7 Hostから接続する。移動／消滅物体、Light・Emission更新、LOD切り替え／crossfadeをHistoryの失効・reactive判定へ接続する。画面外fallbackの合成を追加する|動く物体やLightの古い間接光を残さない。LODのIDが同じでも履歴を無条件に再利用しない。Motion不足時の動作を明示する|
|SG6 費用と品質の調整|既存Hi-Zの再利用、tile skip、bounded early exit、ray数・step数・解像度presetを比較する。全Pass／History／Copy／二世代Reloadの容量を計上し、必要な寿命共有を行う|単純走査との差を説明でき、budget超過を事前拒否する。品質・GPU時間・CPU wall・論理byte／allocationの対応が取れる|
|SG7 配布SDK統合|既存browser-surfaceを回帰保護し、SSGIを選べるpreset／templateを公開する。Cook tool／Shader／必要DLL／最小例・Toggle・debug表示を同梱する。SDKを固定後、3個の独立空cacheと空EM_CACHEで生成・Buildする|エンジンsource／ProjectReference／外部cacheへのfallbackなしにCoreCLR／NativeAOT／実LLVM WASMが実行できる|
|SG8 最終の見た目と受入|同じScene・Camera／seed列で両Windowsと実Chromeを操作する。近遠／マウス／遮蔽・Light・LOD遷移の画像と時間列を残す。保存再開・拒否保持・全回収・必要な性能を確認し、不要な専用cacheを整理する|下記の数値・実画面・配布・資源の受入を満たし、進捗／SDK pin／再現入口を記録する|

SG1では後の全機能を先に配布する必要はない。最小Planが独立Hostへ届くところまでを早く確認し、SG2以降もVulkanとWebGPUの小GPU確認を継続する。Web接続の調査を最終段階へ先送りしない。

## Historyと既存機能の組合せ

初期目標はGI signalとpacked Surface guideの2History以内とし、現在の最大4Historyに対してAO／SSR／TAAとの合計を検査する。追加momentsを使う方式は、費用と必要性を確認してから選ぶ。

静止geometryのcamera再投影は現在World位置から前Viewへ投影できる。動くgeometryにはその方法だけで正しいMotionが得られないため、前成功frameとの対応を渡す。対応を持たない物体のtemporal再利用は拒否し、現在frameの空間filterへ戻す。

Camera cut、teleport、resize、device／Renderer再起動、Simulation rewind、Scene交換はcold開始する。Light／Emission／材質変更、物体の生成削除、LODの段階・coverage変化も記録する。初期実装で安全な局所rejectが作れない変更は、明示したHistory resetへ送る。受信pixelだけでなくDonorが変わった場合の古いGIも失効させる。

LOD crossfadeは同一Object IDのまま可視のDepth／Normalが変化する。IDの一致を幾何の一致と扱わず、遷移中のreactive処理と終端のresetを検証する。影自体のLOD crossfadeはSSGI着手の前提にはしない。

現在のLOD crossfadeは、[VulkanのReadsMotion](../src/Engine.Rendering.Vulkan/MaterialProgramsGPU.cs)と[WebのmotionTableBinding](../src/Engine.Rendering.WebGpu/webgpu-lod-crossfade.mjs)の併用を拒否する。初期版は静止geometryのcamera再投影と履歴拒否で併用する。動く物体かつcrossfade中のtemporal再利用は、SG5で追加の互換契約と検証を用意する範囲として扱う。既存の拒否だけを外して対応済みにしない。

既存Probe／Environmentを使うときは、同じ単位とreceiver応答に揃えてscreen側とfallback側を合成する。初期方針はconfidenceを使う置換／混合で、Probeの寄与に同じscreen寄与を無条件加算しない。GI合成後に既存AOで全HDRを再度暗くする配線も避け、作用する照明成分を指定する。

## メモリと性能の計画

半解像度は幅・高さをそれぞれceilで半分にする。1920×1080で960×540のRGBA32fを使う場合、2Historyのread／write二重bufferだけで33,177,600byte、約31.64MiBになる。Donor、現在のGI、filter scratch、Guide、Hi-Z、upsample出力、guardと診断資源は別に足す。この値は採用案の計算例であり、実装済みの使用量ではない。

SG0／SG1で全解像度の色Historyをそのまま追加する案と、半解像度の保持を比較する。既存のHistory個数、Pass／binding数、owned保存、Web transaction budgetとdevice limitを先に照合する。現在のWeb標準profileの256MiBと、明示した別profileの予算は混同しない。Reloadは旧世代＋新候補＋検査scratchを数え、収まらない構成を無断で受理しない。

最初の品質presetは半解像度・固定少数rayを候補にする。ray数、march／refinement数、Hi-Z段数、filter回数の既定値はSG2の精度確認とSG6の実測で決める。解像度や他の描画機能を自動で下げて受入を通さない。

性能はGI無効baselineとの差と全frameを、同一device／解像度／Camera列で測る。TraceだけでなくGuide／Hi-Z／filter／History Copy／合成／Presentを含め、中央値・p95・最大停止時間を残す。ray traceとtemporal denoiseを分ける設計の参考には、階層深度、交差、空間・時間denoiseを分離する[AMDのSSSR資料](https://gpuopen.com/manuals/fidelityfx_sdk/techniques/stochastic-screen-space-reflections/)を使う。これは鏡面反射の資料であり、Diffuse GIの完成実装として採用するものではない。

60FPSを必要条件にする構成では全frame 16.67msとの比較を行う。合成Passの短いtimestampや少数frameの中央値を、安定60FPSの認証に使わない。性能予算の数値はbaseline採取後に固定する。

## 受入する検証

|対象|確認内容|
|---|---|
|数値とエネルギー|cosine sampling／PDF、全rayを含む平均、一定HDRの参照Scene、黒いDonor、GI無効、Intensity0、metallicのDiffuse応答、EmissionとDirectの二重加算防止。NaN／Infはfilterやmaskで隠さず拒否する|
|光の見た目|赤／緑壁から白床への色移り、発光面の点灯消灯、影側の照り返し。GI単独／Direct単独／合成を同Cameraで比較する|
|遮蔽|近接自己交差、薄壁、裏面、開閉する扉、画面端、画面外へ消える光源、背景、near planeを横切るray、NPOT extentで誤hitや光漏れを調べる|
|時間|静止と移動Camera、mouse回転／WASD、cut／teleport、動く物体／Light／Emission、生成削除、pause／resume、resize／復旧、保存後のcold再蓄積を比較する|
|LODと透明|近中遠、hysteresis境界往復、crossfadeの0／25／50／75／100%、反転、同一IDの形状変化。既存透明合成の順序とopaque Depth／IDを保つ|
|失敗と資源|不正設定／不正Shader候補・容量超過で受理済みHDR／History／ownerを保持する。通常画像転送0、bounded dispatch、完了後swap、終了時GPU全回収・audio closedを確認する|
|配布とRuntime|固定SDK・個別空cacheから3形式を生成／Buildし、同じCPU oracle／保存宣言／seed列を照合する。両Windowsと実Chromeで近遠・入力・GI実画素を確認する。GPU差は許容値と差分原本を残し、浮動小数点のbit一致を一律要求しない|
|性能と運用|同条件のbaseline／SSGI、全frame時間・容量・Reload peak、連続移動時の品質を記録する。採用SDK・game・画像・必要な失敗原本を残して専用cacheを整理する|

実装中の進捗では「ShaderがCompileできた」「実画素が出た」「時間品質が通った」「配布SDKで動いた」を分けて記録する。GPU Historyのpixel自体はゲームの権威ある保存へ入れず、既存のcold再蓄積契約を使う。

## 最初に取り掛かる作業

SG0とSG1の最小接続から始める。評価SceneとDonorの単位・照明分離を確定し、追加出力／一般Passを含む小さなPlanをSource-free Hostで表示する。次にSG2で時間蓄積なしの色移りを数値と画像で確認する。この段階で単一frameの漏れや配線の不備を解消してから、時間filterと高速化へ進む。

## 2026-10-23の実装状態

SG2／SG3のsingle-frame最小版と、SG1のDonor／一般Plan接続を実装。SG7の配布presetと3Runtime／実ブラウザー受入を完了した。SG0のCornell評価拡充、半解像度Color History、SG4／SG5のtemporal、SG6のHi-Z／全frame評価は継続する。現在frameへのfallbackで動くobject／LODを扱い、時間品質の完了とは区別する。

2026-10-23追記：SG1のhalf Color History／共通opaque identity接続とSG4の静止World Camera再投影を受入完了。Sourceなし・3空cache／空EM_CACHEの各137条件と実Chrome63＋Scene106、trusted入力11を確認した。SG5のMotion／局所reactive、SG6のHi-Z・全frame比較は継続する。詳細は[時間蓄積進捗](instant-game-ssgi-temporal-progress.md)。

2026-10-23追記：SG5のrigid Motion／incarnation・4領域の保守的reactiveとLODの拒否／復帰、SG7／SG8の固定SDK-v6・3Runtime各151条件／実Chrome74＋Scene120・trusted入力11を受入完了。half代表pixelの整数化と、Webのsemantic instanceをMotionへ渡す修正も含む。画面外補完、変形とper-ray依存のreactive、SG6のHi-Z／同条件全frame費用比較は継続する。[動体対応の進捗](instant-game-ssgi-motion-progress.md)を参照。

2026-10-23追記：SG6の保守的Hi-Z gate／seed縮小融合を実装し、固定SDK-v3・Sourceなし3空cache／空EM_CACHEで各159条件、両Windows180Present、実Chrome80＋Scene128・trusted11を確認。Hi-Z有無のGI／HDR／Depthは全値一致、奇数extentの3階層もCPU一致。1080pの数値buffer44,064,000byteで既存64MiB上限内。速度改善は未達で既定HiZLevel=0を維持し、可変step階層走査／query・guard演算削減を性能残務へ記録した。[Hi-Z進捗](instant-game-ssgi-hiz-progress.md)を参照。

2026-10-23追記：SG6の可変step階層走査を受入。元の格子と最初のbracketを保ち、空cellに収まる16／8／4候補を飛ばす。projection共有・背景の走査抑止・hit後終了と組み合わせ、同一frameのGPU stage中央値をCore 47.3%／Native 46.9%／Chrome 3.3%短縮した。3Runtime各163条件、両Windows180Present・実Chrome81＋Scene132とtrusted11、GI／HDR／Depth／IDの一致を確認。新presetはopt-inで、既存のgraph／presetは変更しない。占有cell内の深度区間step、画面外補完、変形とper-ray reactive、全frame評価を継続する。[階層走査の進捗](instant-game-ssgi-traversal-progress.md)を参照。

2026-10-23追記：SG6の占有セル深度区間skipを実装。正の同次分母と単調性を区間演算で証明し、手前／奥の候補を省く。奥側では直前点のdepthを含め最初のbracketを保持する。Sourceなし3Runtime各167条件・両Windows180Present・実Chrome86＋Scene136・trusted11、CPU参照267と画素一致を確認。GPU時間と未採用候補の回帰は[進捗](instant-game-ssgi-interval-progress.md)へ記録。Chromeの区間判定費用改善・画面外補完・変形／per-ray reactive・全frame費用／60FPSと49カテゴリは継続。

2026-10-23追記：SG6のChrome向け占有区間判定をView minmaxの事前計算へ変更。既存RGBA32／6階層を再利用し、同一frame内でquery変換とcached比較の画素・GPU時間を確認。Source-free3空cache／空EM_CACHEの3Runtime各171条件、両Windows180Present・実Chrome90＋Scene140・trusted11。数値と条件は[進捗](instant-game-ssgi-interval-web-progress.md)。画面外補完・変形／per-ray reactive・Cornell評価拡充・全frame費用／60FPSと49カテゴリを継続。

2026-10-23追記：SG7の初期画面外providerを実装。作者指定のworld発光球／AABBからirradiance/piを作り、confidence混合で既存空間・時間filterへ接続。Source-free3空cache／空EM_CACHEの3Runtime各179条件・Windows各180Present・実Chrome105＋Scene148・trusted13で受入。一般mesh／既存Probe captureのWeb公開や完全な動的GIは継続し、初期版の範囲と費用は[進捗](instant-game-ssgi-offscreen-progress.md)に記録。


2026-10-23：[画面外補完のノイズ低減・時間安定化](instant-game-ssgi-importance-progress.md)を実装。solid-angle重点サンプルとcos/PDF補正・4ray組で既存時間蓄積への入力雑音を低減。履歴形式・Motion規則・資源予算は保持。Sourceなし3空cacheの3Runtime各187、実Chrome113＋Scene156／trusted15とGPU費用まで主要確認済み。一般Mesh／Probe、画面境界・変形／per-ray reactive、Cornell参照と全frame費用を継続する。

2026-10-24：[受信面に沿うspatial／resolve](instant-game-ssgi-surface-filter-progress.md)を追加。一般Mesh／Probeと発光面重点samplingの後に残った遠景の横縞を、View Z guideによる全tap拒否まで切り分けた。SurfacePlaneFilteringは明示opt-in、旧Plan／ray走査を維持。32位相raw平均に対する半解像度GIの遠景MSEは旧比Vulkan0.54565／Chrome0.47464。Sourceなし3空cache／空EM_CACHEの3Runtime各204、Windows各180Present・Chrome109＋Scene173・trusted15を確認。残る少数ray斑点／画面内発光面sampling、深度／frustum境界・変形／per-ray reactive、BVH／自動capture、Cornell参照と全frame評価を継続する。
