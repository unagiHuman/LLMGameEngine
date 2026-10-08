# 水面屈折・吸収色・泡・GPU FFT — 進捗

最新は[10.53の1080p容量削減・Console統合](water-1080p-console-progress.md)。既存256MiB内の半精度G-buffer、実1080p共有Present、完全光学値Reloadとexact Restartまで確認した。以下の容量／Console未着手と「次」は10.52時点の履歴として読む。

2026-10-08、ユーザーの「屈折・水深による色・泡・FFT」に対応した制作ロードマップ10.52／R27の初回範囲。[公開C#・所有と保存契約](../spec/water-surface-and-fft-v1.md)を参照する。一般の同視点Layerと数値Computeを公開し、水専用の固定Backend分岐を通常制作へ要求しない。

## 実装

- 明示ObjectId Include／Excludeの同Scene／View Deferred Layer。最大1、Windowsのfused実行。全instance table／baseInstance順序と生成頂点を共用し、描画maskだけを変更する。Colorと名前付きDepthを実GPU資源へ接続する。
- GPUスペクトル時間発展→行／列radix-2逆FFT→height／spectral normal→公開GeometryVertices。seeded Phillipsの所有signed16 Data texture、N8／16、周期端、保守的全Time Bounds。CPU double DFTは独立診断だけ。
- 公開Compute／Colorでair-side屈折、深度補正、Beer-Lambert吸収＋指定散乱色、Schlick Fresnel、浅瀬／傾斜の瞬間泡。UV／光路／coverage信号を公開Bufferへ残す。
- Time／光学値／背景Lighting値を同IRから変更する。候補失敗時の旧画面・Revision・保存bytes保持、現在値を含むowned保存とcompiler-free cold再実行。
- Layerも専用budget、生成頂点のShadow／Point・Spot headroom、公開Shadow所有、appearance署名、全HDR候補finite検査へ含める。Layer Shadow／Point・Spotの独立GPU品質、History消費者の全組合せを今回認証したとはしない。

## 最終の代表確認

Windows CoreCLR、Product `artifacts/water-surface/product-v7`。固定Shaderは`artifacts/compute-ocean/shaders-v1/a`。focused PipelineProbe build成功、警告0／エラー0。原本は[CPU API](../artifacts/water-surface/api-v7.json)／[GPU run](../artifacts/water-surface/gpu-v3/report.json)、helperは`eng/verify-water-surface.ps1`。

- CPU API85、代表run69（CPU22を含む）passed。Catalog v51／21契約／32,702bytesで既存32KiB未満を維持する。名前付きDepth／Layer使用時のみColorPlan21／Deferred JSON4、LayerなしFFTはPlan20。既存IR／Binding ABI・容量上限を維持する。
- 実N16 FFTの全頂点8成分対double DFT最大誤差、Time0は2.9318035e-6、Time.75は2.0638108e-6。height虚部最大2.3136023e-8。実geometryと画像がTimeで変化する。
- 192×128の同Sceneで、水面3,692画素、背景UVが.002超移動2,888画素、光路.00343427〜30、泡最大.6、同Depthの不透明／非水面4,642画素。Layerから水ObjectId1が除外され、底2／岩3が残る。別native Depthと同frame Geometry／Lighting／完了Submitを確認する。
- 光学値offで画像と泡信号が変化する。値更新で追加Cook／native objectなし。背景だけの照明値変更も同様。Camera変更で画像が変わり信号はfiniteを保つ。
- FFT単体owned107,360bytes、水面＋Layer＋FFT＋現在値owned131,234bytes。cold別GPU ownerで頂点／水面信号全f32 bytesとRGBAが完全一致。compiler fallbackなし。同じ明示Sceneを渡したowned Pipeline再実行であり、Scene自体の全面保存証明とは区別する。
- 不在ObjectId、負の吸収係数候補を拒否し、旧Revision／保存bytes／画面を保持する。未消費Layer HDRへfinite入力からNaNを作る候補も`DEFERRED_LAYER_NONFINITE_RESULT: background`で拒否する。
- 3warm後の24通常Drawは各1 Submit、通常画像／tensor転送0、生成Geometry guard16B／Frame、追加Cook／native object0。短いDraw wall中央値1.5075ms、p95 2.7682ms、最大3.6125ms。最後の全native allocation7,736,496bytesは診断staging等を含むowner観測で、Deferred専用budget値とは異なる。空／未保存のGPU時間を全GPU計測済みとして扱わない。
- 8回収観測でCreated=Destroyed=1,891、live0／allocation0。拒否・cold ownerも含む。3関連projectの395 source／csprojは最終GPU run前後変更0（`source-before-v3.json`／`source-after-v3.json`）。全repo・toolchain依存閉包の証明とは区別する。

検査画像は[水面＋FFT](../artifacts/water-surface/gpu-v3/water-full-time-075.png)／[光学値off](../artifacts/water-surface/gpu-v3/water-no-absorption-foam-refraction.png)／[Camera変更](../artifacts/water-surface/gpu-v3/water-camera-moved.png)。格子底を使う小型の診断Sceneであり、海の一般映像品質や実Present／1080p／長期60FPSの認証ではない。

## 失敗原本

`build-v1.log`はhelperのShaderExpr→ShaderValue変換不足によるcompile失敗。Catalog容量超過／ちょうど32KiBの拒否を`api-v2.json`〜`api-v4.json`に保持し、意味を保ったmetadata短縮で既存strict上限内へ収めた。

`gpu-v1`は実FFT／水面が通った後、named Depthの`resource`をschema21のsample事前field検査へ含めていないSaveCurrentの漏れでfailed。parserを修正した。`gpu-v2`は保存通過後、検査helperがTexture参照を持つPlanへ参照resolverなしの単体JSON writerを使ったためfailed。owned Loadのroundtripを検査するようhelperを修正した。閾値を緩めず、どちらも正常回収し、最終`gpu-v3`でcold／旧版保持／通常Drawを通した。

## 残務と次工程

1. **1080p向け容量削減**。Primary＋LayerのStandard G-buffer／HDRだけで約284.77MiB、今回の反射追加HDR込みで約316.41MiBになり、現在256MiBの専用上限を超える。軽量背景、packed G-buffer、Layer解像度、不要出力の共有／省略を公開契約として整える。上限を黙って広げない。
2. Console／Reload／共有Game Viewの水面制作とTime／光学値更新、実Present、動画Camera・薄形状・画面外fallbackの品質と費用。現行の2Pass光学値設定はDraw前に両方を更新し、atomic setterとは区別する。
3. FFTのchoppy水平変位、Jacobianによる砕け泡、蓄積／移流History、複数cascade／LOD、より大きいResolution、正確な前変形Motion。水中、複数水面／透明層、川／湖編集は別の拡張。

NativeAOT実GPU／SDK／他Target、長期60、LLM制作評価、全旧回帰／CI／正式保存点は後続。権威ある浮力・流れのSimulation境界、GI更新の同期予算、2 Probe完全保存容量の延期を維持する。
