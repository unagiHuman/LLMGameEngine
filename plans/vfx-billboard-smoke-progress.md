# GPU billboard・煙 V3 進捗

2026-10-09。現在checkoutはrepository root。rootの描画10.70／RenderThread／物理／Build・SDK統合を保持し、V2 `7f33b71`のfinite Emitterとnumeric input roleを差分移植した。元VFX checkoutのBuild／GPU結果は[V2記録](vfx-gpu-emitters-progress.md)の履歴であり、今回のroot確認へ合算しない。

## 追加範囲

- 最大128（既定64）のCamera-facing quad、runtime Viewによるroll、GPUのstable depth rank／inverse permutation。
- 公開Premultiplied Surface、HDR One／OneMinusSrcAlpha、同View opaque Depth snapshotを使うsoft intersection。
- ゲーム側C#の16frame煙atlas、finite controller、移動／停止／再開／Kill／pause、Camera移動・rollのLive例。
- 3 NumericHistory／6 Compute、旧32byte頂点・既存24Pass／4History・容量／保存上限を維持。

## 検証台帳

Windows CoreCLR／NVIDIA GeForce RTX 4070 Laptop GPU。`artifacts/vfx-v3/`へBuild／Cook／report／PNG／Profile原本を保存した。最後のProbe／Liveはともに警告0／error0。両製品のEngine.Rendering／Vulkan DLL hashは一致する。Build開始後に対象6projectのC# source更新がないことを確認した。Source／Product対応と編集前snapshotは同folderのmanifestに保存する。

|対象|rootの確認|原本|
|---|---|---|
|限定V3|38 passed／failed0|`focused-v6/report.json`|
|移植V2|34 passed／failed0。V3 sortの最終容量修正前。共通Emitter／role sourceはその後変更なし|`emitter-v1/report.json`|
|既存V1|33 passed／failed0。最終製品のAdditive／旧ABI回帰|`burst-v1/report.json`|
|既存公開API／Catalog|90 passed／failed0。overview31,570bytes、上限32,768bytes内|`api-v4.json`|
|1080p共有表示|720 frame／Camera719変更、3 History世代1／各721 frame、通常画像転送0|`live-smoke-v3/live.json`|
|完全owned保存|256×144設定、256,872bytes。64slotのfresh owner cold解析再構築はfocusedで確認|`live-smoke-v3/pipeline-revision1.dpv`／`focused-v6/smoke.dpv`|
|true NoProfile|600 frame／Camera599変更、3 History保持、通常画像転送0、Profile実際false|`noprofile-v1/live.json`|

GPU oracleはfinite eventの独立列挙とCamera行列から、birth／center／generation、全slotの一意rank／inverse permutation、Position／Normal／atlas UV／Boundsを照合する。64と128slot、同depth・dead、PerspectiveとOrthographic、90度roll、同clockのCamera変更を確認。通常DrawはCook／native資源の再作成と粒子・画像のCPU転送を行わない。

透明2quadの独立over計算は6,144画素で誤差0。opaque Depth／ID／alphaを保持した。同View device-depth差`.001`／soft range`.01`の既知fixtureはopacity`.049999356`で誤差0。Graphのopaque→snapshot→transparentと実barrier、GPU guard失敗時のrevision／保存input／旧pixel保持、cold owner再構築を確認した。GPU checkpoint、透明用MotionとHistoryの認証ではない。

最終720frameのproducer252／252・consumer25／25、consumer NT9／9、共有export NT9／9、ALC live0、failure／cleanupFailureなし。Profile180／baseline180／NoProfile600も正常終了・通常画像転送0・native live0／allocation0。回収台帳の観測を独立資源総数へ合算しない。

## 短時間の性能と容量

同Live製品・同Cameraの180frameを逐次比較。baselineはゲーム側Sourceから煙Mesh／Material／Instance／Computeだけを除き、floor／box／Cameraを維持した。各sequence31〜180の150 GPU記録で、全stage合計中央値はbaseline1.301200→煙1.399136ms（差`.097936ms`）。各中央値差を一般的な因果費用や長期FPSの証明とはしない。

煙の6 Compute＋guard／History合計中央値`.143216ms`、rank`.051200`／order`.040960`、opaque Depth copy`.023552`／transparent`.007168ms`。producer native peak257,272,160→266,226,944bytes（+8,954,784bytes、約8.54MiB）。全費用と分析方法は`metrics.json`／`analyze_runs.py`を参照する。

true NoProfileのwarm非Capture569返信は中央値11.8900／p9512.3155／最大14.2043ms、16.67ms超0。別の720frame動画runではp95が56.6584msとなり、Capture・共有Present／host cadenceによる変動がある。短い600frameを安定60の受入へ読み替えない。

## 修正と失敗原本

- 初回のCore参照不一致はlocked restoreで解消。CoreCLR Buildに必要な固定lockの工具依存はPublishAot=trueで復元し、Build自体はfalse。lockや工具versionは変更していない。
- 検証ShaderのWorldPosition→Float4 semanticと負例の例外型を訂正。`focused-v1`／`v2`を保持。
- root Catalogの既存group拡張と検査文字列の不一致を同期した。overviewを2 API名＋完全`--id`参照、長いscopeの省略開示へ整理し、全Unsupported／完全契約と旧容量を維持。`api-v1`／`v2`を保持。
- 統合後のLive保存でForwardへDeferred専用容量診断が呼ばれる不具合を訂正した。診断はDeferredだけへ適用し、共通owned Createは維持。`live-smoke-v1`失敗と`v2`の修正前sort成功を保持。
- 128slotの一般Sample展開はrank SPIR-V1,820,172bytesとなり、既存1MiBを超えて拒否された。検査関数化だけでは1,754,220bytesで未達。既存公開整数texel loadと関数化を併用し126,644bytesへ縮小、128slot実GPU確認を完了。`focused-v4`／`v5`失敗、`v6`成功を区別する。上限は変更していない。

実画像61枚から12.2秒の[GIF](../artifacts/vfx-v3/vfx-smoke.gif)を作成した。生成画像による再現ではない。作業はrootの既存未コミット統合と並行したため、branch／HEAD／indexを変更せず、編集前byte・現在Source・差分snapshotを保存した。snapshot差分には並行した文書更新も含み得るので、一括適用・commitの原本としない。描画10.71の他セッション結果を本VFX結果へ合算しない。

## 残務

限定V3の初回であり、V3全体の時間品質受入とは区別する。nearest atlas frame／size envelopeのため、frame補間とcoverage fadeは後続。透明Motion／reactive／TAA、Camera cut品質、複数Emitter sort、linear-depth soft range、Color History混在、大量粒子・indirect、GPU2、NativeAOT／SDK／他Target・安定60は未認証。

2026-10-09の後続では、この残務のうち2frame RGBA補間・coverage fade・metre soft range・原slotの透明Motion／reactive・独立透明層のTemporal・View-only resetを限定範囲で追加した。[後続の結果・Source／Productと残る範囲](vfx-temporal-appearance-progress.md)を参照する。本資料の38確認・3History・nearest atlas・性能は初回Productの履歴として保持する。
