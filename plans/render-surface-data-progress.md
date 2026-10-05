# 公開Normal / Roughnessと標準C#の画面効果

2026-10-04の「次よろしく」により、[標準C#制作ロードマップ](llm-rendering-authoring-roadmap.md)S3の最初の画面データを追加した。[限定契約とゲーム側の制作例](../spec/render-surface-data-v1.md)を参照する。状態は実装済み・Windows主要経路確認済み。S3全体、UE相当の照明、LLM制作評価の完了とは区別する。

## 実装した公開境界

ゲーム側の`Forward.Normal` / `Forward.Roughness`から、`RenderShaderBuilder.Normal` / `Roughness`と`SampleNormal` / `SampleRoughness`を使い、任意UVで現在frameのSurfaceを読む。Normalは照明が実際に使った正規化World Normal、Roughnessは作者値[0,1]でGGXの最小値clamp前。背景は0で、同じUVのDepthが[0,1)かを明示判定する。Nearest / Clamp / LOD0、単一Forward、Opaque、Color / 数値Computeに限定する。

必要なPlanだけがRGBA32_SFLOATの第三MRTを確保する。Material評価・Depth testと同じ描画からxyz / wを出力し、実GPU画像barrierとShader descriptorへ接続する。UIの追加attachmentへのwriteを禁止する。Device queryでは3色attachment・RGBA32F sampled/color/transfer・independentBlendを確認し、不足を`SURFACE_DATA_DEVICE_UNSUPPORTED`で拒否する。

Material schema2にsurface Shader製品を追加し、旧schema1の4製品、source、ABIを保持した。標準C#制作Jobはschema2を自動Cookする。旧製品を明示指定してSurfaceを要求すると`MATERIAL_SCREEN_DATA_REQUIRED`を返す。新しいColor / View+Color / Compute ABI、IR / Plan schema6、所有・型・sampler検査、Catalog13契約、CLI能力情報、Inspect、現在値の保存へ接続した。SceneのMaterial Uniform変更は再Cook・GPU資源再作成を必要としない。

## 主要確認

最終結果は[排他実行レポート](../artifacts/surface-data/integration-v1/report.json)。Windows CoreCLR / NativeAOTの各65検査と、関連する既存制作APIの各128検査が成功。Surface各8 Renderer、既存制作各7 Rendererを正常終了し、全てlive / allocation0。各試験の別PID復元Rendererも終了時0を確認した。Catalog / capabilities CLIは両Runtimeで限定契約1件・schema6を返した。

実GPUで、作者Normal(0,3,4)が(0,.6,.8)になること、Roughness .02がGGX floor .045へ置換されないこと、背景、標準Materialの幾何Normal、重なったMeshのDepth勝者、描画順を逆転した同値を確認。40×26全成分と13×7の別UV / 別extentを独立参照に照合した。View入力と新Surface ABIの組合せ、Roughness .23への値変更、通常Drawの画像copy0、失敗候補の旧Revision / warm History保持を確認した。

現在値を持つDPV3は66,821 bytes。元Cook / 固定製品フォルダを外した別Renderer・別PIDで同じ画像を復元した。DPV1 / 小さなDPV2も新Material製品を所有し、DPV2は実GPU画像同値を確認。3つの診断Shaderを含む大きな非圧縮DPV2は512KiB予算を超えるため明示拒否し、既存予算を保持した。DPV3のBrotli展開8MiB / 保存512KiBも変更していない。保存対象はPipeline宣言 / 製品 / Uniformで、Scene / SimulationとGPU History pixelsは別契約。

通常確認:

```powershell
pwsh -NoProfile -File eng/verify-render-surface-data.ps1 `
  -OutputDirectory artifacts/surface-data/<new-run> -Gpu
pwsh -NoProfile -File eng/shader.ps1 catalog --id pipeline.surface-data
```

## 修正した問題と残る工程

初期buildのProbeによるinternal Binding参照とSample署名の誤用を修正。CPU拒否fixtureの16MiB宣言を、目的のSurface能力不足だけを検査できる128MiBへ修正。GPU比較の初回不一致は参照の画素境界がVulkanのtop-left coverageを含んでいなかったため、境界を固定した。初期結果は`artifacts/surface-data-build-initial.log`、`surface-data-build-v1.log`、`artifacts/surface-data/run-v2`〜`run-v5`へ保持した。

実装レビューで、Shader生成の返却tail置換がVertexにも入る問題を検出し、Fragment本体だけの変換へ修正した。Surface capabilityのfalseを保存・復元で保持し、追加出力製品のSource Mapも元Materialの行対応を維持した。

Console / SDKへの今回の新schema6実行、1080p Present、他Target Runtime、長期60FPS、Motion / 再投影 / 複数View / 一般Image、AO / SSR / GI、LLM制作成功率、全旧回帰 / fresh clone / CI / 正式保存点は追加認証していない。次の制作候補はTangent / Normal mapと必要な照明Resource。Motionや一般Imageは、それを必要とする制作課題の依存として個別に進める。
