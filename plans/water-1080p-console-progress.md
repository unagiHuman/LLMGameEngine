# 水面の1080p容量削減・Console統合 — 進捗

最新の後続は10.54の[World泡History・N256 GPU FFT](water-foam-and-large-fft-progress.md)。以下は10.53時点の実績と残務である。

2026-10-08、ユーザーの「1080p向けのメモリ削減→Console統合」に対応する制作ロードマップ10.53／R27。[公開C#と所有・表示契約](../spec/water-1080p-console-v1.md)を参照する。

## 実装

- 一般G-buffer Attachmentの明示`Rgba16Float`、`RenderGBufferLayout.StandardHalf`。Shader入出力はfloat32、実画像はRGBA16F、ObjectIdはuint32、Depthは従来形式を保つ。Mixed layoutも可能。Device形式を検査し、暗黙のfallbackを行わない。
- 実形式の論理容量・native allocation・Graph・Inspect・ROI decodeを接続した。Halfを含むLayoutだけJSON2／別hash、全部RGBA32Fの既存JSON1／hash／生成Shaderを維持する。
- Halfへ書く前に各対象Planeの±65504を検査する。範囲外は既存NaN拒否へ送り、未消費成分も全Plane Lighting検査と既存GPU finite候補検査で拒否する。追加のG-buffer画像転送は不要。
- HalfのLighting法線だけ精度を考慮した検査と正規化。直接GBufferImageのguideは量子化された値を返すため、水面の公開Compute／Color helperはSnell／Fresnelの前に正規化する。旧共通sample emitter／Binding ABIは変えない。
- Consoleは明示`--water`の固定FFT設定をScene／選択sourceへ接続する。保存DPVのGeometry Bounds・evolution IR・seed Texture・非Time Uniformと照合し、設定／topology／seedの変更をこの初回Reloadでは拒否する。公開`OceanFftDefinition.Settings`は元の作者値を保持し、`Build(recipe.Settings)`が同じSpectrum／Boundsを再現する。
- 波のTimeは保存Game.Tick×SecondsPerTickからDraw／Capture直前に派生する。光学値変更はSignal／Compositeを含む完全owned DPVの私有候補→検査→一括採用で行う。汎用Reload Pipeline UI、既存の共有producer／consumer世代交代と回収を使う。

## 1080pの代表確認

Windows CoreCLR、PipelineProbe Product `artifacts/water-1080p/product-v3`、固定Shader `artifacts/compute-ocean/shaders-v1/a`。[GPU v3](../artifacts/water-1080p/gpu-v3/report.json)は111確認passed、[容量／画素差／短期時間](../artifacts/water-1080p/gpu-v3/water-memory.json)と[1080p画像](../artifacts/water-1080p/gpu-v3/water-1080p.png)を保存した。Helperは`eng/verify-water-1080p.ps1`。

- Primary＋LayerのG-bufferと3つのHDR出力。専用論理331,777,696→232,244,896bytes（約316.41→221.49MiB、30%減）。専用実確保241,092,096bytes（約229.92MiB）で既存256MiB内。全native peak466,357,424bytes（約444.75MiB）はPost／FFT／診断等を含む別観測。
- 同Scene／Timeの192×128比較でDepth／ObjectId全値一致。RGBA8差は平均.0006510417／p99=0／最大1byte、Raw Normal最大成分差.00048810244。一般Scene／HDR反射品質全体の誤差認証とは区別する。
- owned Half Layout／Timeのcold復元はRGBA完全一致。未使用Emission65536の候補を`DEFERRED_LIGHTING_NONFINITE_RESULT`で拒否し、旧Revision／owned bytes／画面を保持する。
- 実1080pの3warm＋12計測Drawは各1 Submit、通常画像／tensor転送0、Geometry guard16B／Frame、native object増加0。短いoffscreen Draw wall中央値4.80615ms、最大7.6174ms。実Present／長期60FPSの測定とは区別する。
- 8回収観測Created=Destroyed=2,416、live0／allocation0。旧RGBA32Fの1080p専用容量超過を明示拒否し、診断のfull Half Planeも既存raw4MiB上限で拒否、32×32 ROIのfloat32 decodeを確認した。
- Catalog v52／21契約／32,704bytes、Plan21／既存DPV512KiB・予算上限を維持する。初回CPU APIは80確認passed。元の作者設定からのFFT再構成を追加した最終Product v4の[CPU API v4](../artifacts/water-1080p/api-v4/report.json)は81確認passed。

## Consoleの確認

CoreCLR Console Product `artifacts/water-1080p/console-product-v7`、[Console v5原本](../artifacts/water-1080p/console-v5/console/report.json)は19確認passed。[完了記録](../artifacts/water-1080p/console-v5/completion.json)、Helper `eng/verify-development-water.ps1`を参照する。Console／CLI Product v2のfocused Buildは警告0／error0。CLIの通常起動は構文・Build・配線を確認し、実機統合は同じConsole／Runner経路をhelperから起動して確認した。

- 実1920×1080の共有Present、波のGame.Tick由来Time、移動Cameraのrecipeを実行した。Primary／選択Layerの同DrawRevisionとSourceCompletedSubmissionを照合する。後続の診断copyを含む従来CompletedSubmissionとは区別する。
- 私有候補の準備・検査約2,635.64msの間に旧Play／Presentの進行を確認し、Signal／Composite両方の光学値を完全owned候補から一括採用した。背景経路も保存済みGeometry guardを保持する。malformed Assetは旧Snapshot／Frame／共有connectionを保持した。
- [共有connection切替](../artifacts/water-1080p/console-v5/console/gpu-connection-replacements.json)は52.0351ms（prepare38.5368／import5.1207／commit7.3485／retire.6329ms）。候補準備とは別の切替費用であり、編集・切替が常に16.67ms内という保証ではない。
- exact Restartで別PID／別connectionへ再接続し、同じSnapshot、現在Time、必要時Captureの画素hash完全一致を確認した。選択Objectの実作者source path／symbolも検査した。
- [2 consumerの回収](../artifacts/water-1080p/console-v5/console/gpu-consumer-retirements.json)はCreated=Destroyed=59、NT27／27、Submit／Complete／Present各185、pending0、live0／allocation0。通常表示の画像readback／CPU画像転送0。必要時Captureは別で、1回の1080p診断は8,294,400bytesを読む。
- producerの通常5回収観測と背景2回収は各Created=Destroyed／live0／allocation0／正常Device終了を確認した。回収台帳は重複し得るためunique owner数／合算native lifetimeは認証しない。背景の退役producer9／9＋終了時2台帳18／18でexport27／27、process3／3、outstanding0。
- [前](../artifacts/water-1080p/source-before-console-v5.json)／[後](../artifacts/water-1080p/source-after-console-v5.json)の担当Source24fileは変更0。全依存閉包／toolchain snapshotの証明とは区別する。短期統合検査であり長期60FPSの認証ではない。

Console Snapshotはowned DPVと固定Game.Tickを保存し、同じ署名付き`--water`設定から現在Timeを再構成する。各TickでDPVを再保存しない。固定recipeでの光学値Reloadが今回の範囲で、任意seed／topology変更、watcher再authoring、自動GI／大気との同時laneは後続。

## 失敗原本

- `product-v1`／`gpu-v1`は検証helperがcanonical形式名をnative InspectのVulkan enum名へ誤って比較しfailed。最大Normal差は範囲内で、native形式名へ検査を修正した。
- `gpu-v2`は有限65536のHalf変換が当該GPUで有限最大へ丸められ、候補が受理される漏れを検出してfailed。変換前の明示65504 guardを追加し、`gpu-v3`で旧版保持を確認した。閾値／容量を緩めていない。
- `console-product-v1`は別intermediate directoryにrestore assetsがなくbuild failed。既存の復元済みproject intermediateを使うfocused buildへ戻した。
- `console-v1`はDirect GBufferImage構成の診断が独立Guide producerを前提にして`DEFERRED_SURFACE_GUIDES_NOT_CONFIGURED`でfailed。実資源aliasとdecoded producerを区別する診断へ修正した。
- `console-v2`は同frame検査が後続の診断copyを含む完了serialとLayerのSource serialを比較しfailed。互換のSourceCompletedSubmissionを追加し、source Raster／Lightingの実Submitだけを照合する。
- `console-v3`は検証中の直接Tick通信が通常UIのReload pollと競合して`DEV_CONSOLE_BUSY`でfailed。検証は実UIのPlay／Reload経路だけを駆動するよう修正した。
- `console-v4`は背景生成の共通OwnedRuntimePathsが保存済みGeometry検証Shaderを引き継がず、Reloadで`ArgumentNullException`となりfailed。直接生成と同じ所有資源を渡すよう修正した。通常表示・旧ownerのPlay進行はこのrunでも確認した。
- 起動preflightのDPV1限定を現行loaderのDPV1〜6と一致させた。TPB1／2と容量上限は維持する。

## 残務と次工程

次はchoppy水平変位・Jacobian泡／泡History・移流、複数cascade／LOD、大きいFFT、前変形MotionとTemporal、画面外・薄形状・一般水面品質。水中／複数透明層／川・湖編集、実長期60FPS、NativeAOT実GPU／SDK／他Target、LLM制作評価・全旧回帰／CI／正式保存点は別工程。SimulationへGPU結果を直接戻さない境界と、2 Probe完全保存容量の延期を維持する。
