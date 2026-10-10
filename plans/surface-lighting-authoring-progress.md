# 一般材質の照明成分とSSR／Probe交換

2026-10-06の後続で、影付き追加出力・一括値更新／Reload・G-buffer Image guide再利用を追加した。[最新の公開契約](../spec/surface-lighting-reload-and-memory-v1.md)／[後続の進捗](../plans/surface-lighting-residual-progress.md)を参照する。以下の未対応・残務は初回工程時点の記録として読む。

2026-10-06。ユーザーの「次は1の制作API整備を優先」に対応。[公開C#・保存・診断契約](../spec/surface-lighting-authoring-v1.md)。Windows CoreCLRの代表経路を確認した。

## 実装

`ShaderLightingTerms`／`SurfaceLightingComposition` からEmission、直接光全体、間接Diffuse、間接Specularを宣言する。base／total／Specularだけの交換を、owner／LinearColor／hidden非finite検査付きで組む。EnvironmentのDiffuse componentも公開した。

Composer.Deferredの任意追加出力と `RenderDeferredOutputs.Lighting` を公開し、同じG-bufferのlighting readerを通常Color／Computeへ接続した。出力は任意の作者式で最大4、main／Guideと計最大6。Geometryは1回、source batchへ照明出力を含め、GPU BufferをPostへaliasする。Light／Cubeは各producerが所有し、dedicated memory合計を検査する。専用固定Direct／Diffuse列やSample分岐を追加しない。

Deferred2／Color14とowned製品保存、Inspect／必要時Tensor、source GPU profile、通常Draw画像転送0、全宣言出力のcandidate／CPU／GPU finite検査へ接続した。Shadow付き追加出力は具体拒否。主照明setter／既存Probe ReloadとのBinding自動連動はない。関連変更は全出力を構成した候補でApplyする。

## 代表確認と原本

`artifacts/surface-lighting-authoring/gpu-core-v1/report.json`／`performance.json`／`lighting.dpv`／`probe-0.png`／`screen-0.png`／Camera1画像が原本。Buildは `artifacts/surface-lighting-authoring-build-v1.log`、0警告／0エラー。20主要確認passed。9instance Roomの混合metal材質（metallic .35／roughness .23）と非金属、直接光、間接Diffuse、発光を使い、2Cameraで比較した。保存済み単一donorを固定使用し、新材質Sceneの再Bake／Probe provenance再証明とは区別する。

- Base＋Probeはmain totalの全RGBと一致（最大差0）。
- SSRを選んでもBaseを保ち、receiver responseは一度、missはProbeへ戻る。全RGB独立計算との最大差はCamera0 1.1920929e-7、Camera1 5.9604645e-8。hit8,069／5,412、miss28,795／31,452。ObjectIdに基づく反射専用材質の分岐は使わない。
- 追加3producerとmain／GuideのSourceDrawRevisionが同じ。GraphのGeometry Rasterは1回。不要な追加Raster／画像copyはない。
- owned coldのRGBA一致。DPV211,310bytes、既存512KiB以内。未使用の4番目出力へ非finiteを作った候補を拒否し、旧Revision／RGBAを保持した。
- 通常Draw画像readback／mapped bytes0。観測4 Renderer Created=Destroyed=1,071、live0／allocation0。

4warm＋8frameの通常Draw wallは平均2.281988ms／中央値1.393200ms、max7.927600msを保持。Capture Post GPUは平均0.262696ms／中央値0.262960ms。Post値はGeometryと追加lighting producerを除外し、全GPU／Present性能と扱わない。native peak12,046,448bytes、dedicated論理5,046,176bytes。追加3出力のBufferは1,769,472bytes（16B×256×144×3）。追加Light／Cube／uniformの実資源と演算コストもあり、容量削減や高速化を実証した工程ではない。

## 次

次はroughness依存GGX screen filterの代表品質と費用、その後に更新予算付きProbe／動的GIへ進む。関連成分の一括値変更／Probe Asset Reload、追加出力のShadow共有、G-buffer raw plane公開／一般Light・Cube binding、必要なConsole制作操作も後続。新APIはWindows CoreCLRで限定受入し、既存NativeAOT／他Target／全旧回帰／SDKを再認証したとはしない。LLM制作評価、1080p全GPU／実Present／長期60、CI／正式保存点は別。2 Probe完全保存容量は後回しを維持する。

この代表構成の3追加出力＋Buffer Guideを1920×1080へ拡大すると、dedicated論理は計算上282,042,272bytes（約268.98MiB）となり、既存256MiB上限で拒否される。追加出力を減らす／packingや同Pass複数出力を整える容量工程は後続。1080p動作済みとはしない。



## 探索情報・最終確認

Catalog v32／21契約、Color Plan最新schema14。最終 `artifacts/surface-lighting-authoring/catalog-v32-v3.json` の実CLI出力は32,663bytesで既存32KiB以内。`api-core-v3.json` のCPU／Catalog 48確認passed、最終Build `artifacts/surface-lighting-authoring-build-v3.log` は0警告／0エラー。GPUの20確認はcore-v1凍結製品。後続変更はCatalog／CPU検査入口／CLI説明／資料で、core-v3の製品HashはGPU原本と異なる。GPU確認と最終Catalog／CPU確認の製品を区別する。容量調整前のCatalog実出力32,843bytesは `catalog-v32.json` に残し、最終受入と区別する。追加GPU matrixは繰り返していない。
