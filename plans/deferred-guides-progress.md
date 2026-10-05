# Deferred G-bufferと公開画面効果の接続

2026-10-05の後続依頼で[Console／Reload統合](development-deferred-pipeline-progress.md)を追加した。完全G-buffer診断／保持Capture、owned保存・cold復元、共有表示／consumer Resize、Asset Reload／Runner再接続の現在地はそちらを参照する。以下のConsole診断拒否・次工程はDirect guide接続時点の履歴。

2026-10-05の継続「よろしく」。DF3／DF4の後続として、同じG-bufferのDepth／World Normal／作者Roughness／exact ObjectId／rigid Motionを既存のAO・SSR・空間filter・Temporalへ接続する。契約とC#制作例は[Deferred Pipeline v1](../spec/deferred-pipeline-v1.md)の追加節。

## 実装範囲

- `RenderDeferredOutputs`から型付きDepth／Normal／Roughness／Motionを取得。`IRenderScreenOutputs`により既存`ScreenSpaceEffectsAuthoring.Build`をForward／Deferred双方から利用する。`ScreenSpaceEffectsComposition.Source`は実producerを返す。旧Forward型の`Scene`はDeferredで具体的に拒否する。
- DepthとR32_UINT ObjectIdは実G-buffer画像を直接参照する。旧Forwardの常設attachmentへ代替しない。Postのslot0、Shader Sampling、Graph、native barrierは同じ画像を使う。
- Normal／Roughnessは`RenderDeferredGuidesAuthoring.Definition(layout)`の型付きCurrentPixel readerでFloat4／Noneへ復号し、GPU buffer→RGBA32F sampled imageへcopyする。作者の任意channel配置を維持し、標準配置だけの特例を設けない。負のNormalと作者Roughnessのalphaを照明の非負／alpha1規約で拒否しない。
- 数値readerは有限出力・背景0を明示する。通常lightingのLinearColor／非負RGB／alpha1は維持し、Deferredのlightingに数値readerを渡すことは拒否する。Guide packageは正規recipeのIR一致を検査し、任意の作者照明値をSurface guideへ偽装しない。
- Motionは実G-buffer頂点製品・同frame Camera／World／登録世代を参照する。前frame poseはPost成功後のみcommitし、ROI／Inspect／tensor readbackは進めない。既存cut／Epoch／後退Tick等のResetを保持する。
- ComposerはGuide製品を自動Cookし、Plan10／DPV5へ所有保存する。旧GuideなしDPV5を読めるoptional memberとし、旧Color-only宣言は維持する。現在値を保存し、GPU Historyは別Rendererでcold再蓄積する。
- Guideの論理GPU量は32bytes／pixel＋496bytes（出力buffer16＋sampled image16、View176＋params320）をDedicated MemoryBudgetへ加算する。実行は必要な場合だけ。Post／History／旧互換資源は別予算で、全VRAM上限を意味しない。

## 確認

最終結果は`artifacts/deferred-guides/integration-v6/report.json`の`passed`。Windows x64／RTX 4070 Laptop／Vulkan 1.4.341で、CoreCLR・NativeAOTの各128検査、共有Present probe各40検査、owned CLI各2ケースを確認した。主fixtureは64×48、表示は実1920×1080。通常の画像readback／CPU画像転送は0。

| 確認対象 | 両Runtimeの結果 |
| --- | --- |
| Hi-Z min／max／any／allの独立footprint参照 | 各3level、全値差0 |
| 同producerのSurface／Depth／exact Identity | 保持G-bufferから照合、HDR emission差0、IDのlow16／high16差0 |
| rigid Motionとpixel jitter | 3frameの独立参照、最大差1.1920929e-7 |
| AO／SSR空間filter | 独立参照、最大差1.1920929e-7 |
| AO／SSR Temporal | 同Nearest donorの独立参照、最大差2.9802322e-8 |
| 実画面信号 | fixtureのAO遮蔽638pixel、SSR hit160pixel |
| 登録世代変更・cut・current SSR miss | 旧pose／不正Historyを使わず、4 StoreとMotionを整合してReset |
| 負のNormal・Roughness .08 | 数値guideを保持。値変更の再Cook／native新規なし |
| 任意packing変更 | 標準と再配置のcold画素一致、独立Surface／Hi-Z照合 |
| 候補失敗・現在値保存 | NaN lighting候補の旧Renderer／Revision／warm History／Motion保持、現在weightをDPV5へ保存 |
| 所有保存・別PID | 標準497,973bytes／再配置497,927bytes、両Runtimeで各保存全bytes一致、別PID cold画素一致 |
| 1080p | 実`vkQueuePresentKHR`各12回、通常画像readback／CPU画像転送0 |

Float abs .003／RGBA8 channel2の許容は維持し、基準を実装に合わせて緩めていない。主制作構成は元のHi-Z3→AO16／SSR16・4→空間filter→4 History→合成を維持し、明示した`windows-deferred-screen` ProfileのToneと合わせて17ステップの上限内に収めた。raw Motion／Normal／Roughnessの検査は同Scene入力の小さな別構成で実行し、主構成へ余分なPassを足していない。

正常回収は各Runtimeの主観測8 RendererでCreated／Destroyed各1,786／1,786、別PID restore302／302、Present producer314／314・consumer25／25でlive／allocation0。共有NT export9／close9、consumer adoption9／close9、process handle1／close1も確認した。1080p producerのpeak native allocationは1,057,599,480bytes、consumerは34,836,480bytes。これをDedicated MemoryBudgetや全VRAMの値と混同しない。容量削減と全Deferred時間の計測は後続。

Catalog v10／Plan10は18項目・32,321 UTF-8 bytesで32KiBの全件取得予算を維持した。`integration-v5/catalog.json`と既存DPV5の`legacy-pipeline.json`／`legacy-named.json`はCoreCLRのread-only CLI確認で、旧Guideなし保存物も読めた。旧保存物の全GPU再検証とは扱わない。GPU validation layer、全Source固定／全旧回帰・正式保存点の認証は追加していない。

```powershell
eng/verify-deferred-guides.ps1 -OutputDirectory <new> -ShaderDirectory <fixed-shaders> -Runtime Both -Present
eng/engine.ps1 render pipeline inspect-deferred --payload <guides.dpv>
eng/engine.ps1 shader catalog
```

## 初期失敗と残る工程

`integration-v1`はfixtureの作者Uniform名`roughness`がMaterial固定入力名と衝突し、GPU候補作成前に拒否した。`sourceRoughness`へ修正。`integration-v2`は診断用2PassとBloom／FXAAを制作helperへ追加し、既存`COLOR_HISTORY_GRAPH_BUDGET`で拒否した。上限を増やさず、診断用の小構成を分け、作者が明示するProfileで制作構成を確認した。

`integration-v3`は実装の`COLOR_PLAN_INPUT`を検出した。数値Compute ABIの16bytes dummy descriptor領域が旧Forward extractの作成に依存していたため、Deferredでは不足した。数値Computeだけに必要な領域を明示作成・0初期化し、Forward extractなしで実行できるよう修正した。`integration-v4`はraw Normal診断のFloat3／WorldNormalをそのままFloat4へComposeしたfixtureの型違反`SHADER_SEMANTIC_TYPE`で拒否。明示した型付きnumeric変換へ修正した。主制作候補はv4時点で成功しており、fixture修正とnative経路修正を区別する。

`integration-v5`は各128検査を通過したが、NaN候補の検査が`Build`後の式追加による`SHADER_GRAPH_FROZEN`で止まり、GPUでの候補失敗を証明していなかった。式を`Build`前に構築し、検査で`DEFERRED_LIGHTING_NONFINITE_RESULT`と候補資源の正常回収を必須にした。最終`integration-v6`で両Runtimeの実GPU拒否、旧warm History／Motion／Revision保持、候補live／allocation0を確認した。v5の残る検査と補助CLI結果は保持し、最終結果や全失敗runを上書きしていない。

Guide付き実行はGeometry→Lighting→numeric Guide→Postの4serial submission。GPU timestamp／executed-barrier記録はPostとGuide image copyのみで、全Deferred GPU時間ではない。通常表示でGPU内のGuide copyはあるが、画像readback／CPU転送は加えない。完全Console診断は引き続き`DEFERRED_DIAGNOSTICS_UNSUPPORTED`。

次はConsole／SDK／Resize／Reload／Runner再接続と、必要時Captureの統合。全Deferred性能・長期安定60FPS、skin／deformer／透明／MSAA／複数View、一般Raster／Image形式、compact packing、Clustered／Hybrid、他Target、DF5／品質・LLM制作pilot、全旧回帰／Clone／CI／正式保存点は今回の範囲と分ける。
