# Shadow付き静的Probe Captureの進捗

2026-10-05。「つぎよろ」で[制作ロードマップ10.16](llm-rendering-authoring-roadmap.md)の次工程へ進んだ。[公開契約・制作例](../spec/shadow-probe-capture-v1.md)に従い、宣言したDirectional Shadowを6面HDR Captureへ含め、静的Diffuse／Specular Probeを生成する。エンジン内部のProbe専用Lighting分岐ではなく、既存の公開Material／Shadow／Packageを使う。

## 実装した範囲

`StaticDiffuseProbeCaptureOptions`と`StaticSpecularProbeCaptureOptions`の`IncludeDeclaredShadows=true`で、typed Material producerの単一Map／1〜4 Cascadeを明示的に使用する。既定false、旧Shadow拒否、影なしSourceHashのbytes、旧Shader製品は維持した。producer不在・現在Bindingの宣言不一致・旧ShadowEnabled flag・Deferred Capture sourceは具体診断で拒否する。

一般Sceneへ`DirectionalShadowSelectionCamera`、所有Frameへ`WithDirectionalShadowSelectionCamera`を追加した。BakeはこのCamera、なければsourceのCameraを固定し、各面のRaster Cameraだけを交換する。通常のCascade宣言との照合を残し、Forward／DeferredとPreview／Reloadの入力・比較へ伝える。Map／slice外は従来通りlitであり、全方向を覆うprojection・splitは作者が指定する。

生成出所へShadow宣言／選択Cameraのhashを追加し、現在Material値・CastShadow変更を既存のstale検査へ接続した。CPU配列を所有copyし、1 Rendererの6面Captureとfinally Disposeを使う。生成済みCubeは公開Material式でForward／Deferredへ合成し、既存owned保存・cold復元を使う。Bakeのcreation provenanceを単独保存するcodecは次工程に残る。

API Catalogは`render-authoring-v16`。全体32KiB／局所8KiB、DPV512KiB、wire4MiB等の既存予算を維持する。今回のCatalog CPU確認はUTF-8 32,747bytesで通過した。nullの選択CameraはJSONへ出力せず、旧入力の既定を保つ。

## 主要結果

最終製品はCoreCLR `artifacts/render-shadow-probe/build-core-v7`、NativeAOT `artifacts/render-shadow-probe/build-native-v1`。RTX 4070 Laptop GPU／Windows x64で次を確認した。[集計原本](../artifacts/render-shadow-probe/summary.json)から各report／rawへ辿れる。

|確認|CoreCLR|NativeAOT|
|---|---:|---:|
|専用suite|173成功／0失敗|173成功／0失敗|
|親reportの正常Renderer回収|31|31|
|別PID復元の正常Renderer回収|2|2|
|Created／Destroyed不一致・live・allocation残留|0|0|

単一Map／3 Cascade × Nearest／3×3 PCFの4構成で、各16×16の6面を取得した。独立room／caster ray交差・Lambert／Emission・実Map depthのPCF／split／blendから計算したHDRとの差は最大1.1920929×10⁻⁷、事前許容2×10⁻⁴以内。影を受けるpixel数は42／44／16／38。geometryを変えずCastShadowだけを外すと、126／132／48／114 channelの直接光が変化した。

実HDRからの独立Diffuse積分、同Captureを使うSpecular全4 mipのGGX積分は参照値と一致した。生成済みProbeを受けるForward／Deferredの独立照明oracleは最大0.0007752307、既存許容0.004以内。所有DPVの同Runtime内cold復元・別PID復元はColor全bytes一致、通常描画は画像readback／CPU画像転送0。

両Runtime間はCapture24 rawファイルと別PID復元のColor2ファイル、計26ファイルのSHA-256が一致した。この限定構成の一致を、一般Sceneや全保存製品のRuntime間同値へ広げない。選択Cameraを固定した一般Deferredの異なるRaster CameraでもMapを実行し、同Tickでpinを外した不正入力をcacheで隠さず拒否し、旧Pixelsを保持した。

事前cancel、producer不在、Bindingの同ID別内容、Caster編集のstale、既定のShadow拒否を確認。Pipeline Previewは専用の`CapturePipelineDevelopmentPreview`へ接続した。旧Forward-only Preview APIの対応範囲は変えていない。

## 途中の失敗と修正

途中製品・runは削除せず保持した。最初のfixture引数型不一致を修正。`integration-core-v1`はCatalog32KiB超過、v2は旧Forward-only Preview APIの呼出し、v3は独立oracleがQuadの既定z／寸法を誤解、v4はreceiver fixtureのradius変更で既存outside検査を満たさなかった。説明を容量内へ収め、正規Preview API・明示Quad形状・従来radiusへ修正し、許容値は緩めていない。

独立レビューで発見したPreview／ReloadのCamera伝播と候補比較、同Tickの描画cache比較を修正した。最終レビューでは公開契約との具体的な不一致は見つからなかった。

## 再現

固定Shaderとビルド済み製品を指定し、新しい出力先で実行する。scriptは暗黙Buildを行わない。BuildとGPU実行は排他。

```powershell
./eng/verify-shadow-probe-capture.ps1 `
  -OutputDirectory artifacts/render-shadow-probe/<new-run> `
  -ProductDirectory artifacts/render-shadow-probe/build-core-v7 `
  -ShaderDirectory artifacts/render-resources/shaders-v1/a `
  -Runtime CoreCLR
```

NativeAOTはProductDirectoryを`build-native-v1`、Runtimeを`NativeAOT`へ変更する。最終runは`integration-core-v5`／`integration-native-v1`。

## 次の優先順と残務

次はProjectionの値更新／Camera移動、続いてProbe provenanceの単独保存・再Bake recipe。Captureは静的Forward direct／emission sourceであり、生成物のDeferred使用とは分ける。一般GI品質・遮蔽物漏れ・動的更新・多bounce、1080p性能・Console／SDK統合、新Resource Reload、通常metadata／逐次Fence、LLM制作pilot／DF5、他Target・全旧回帰・CI・正式保存点は今回追加認証していない。
