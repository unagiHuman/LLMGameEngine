# 局所白波の前傾・落下・着水

2026-10-11、10.99後の局所白波試作。前工程の「滑らかな高さの波と平らな泡片」という画質差に対し、[公開C#制作契約](../spec/ocean-breaking-crest-v1.md)の前傾・落下形状を追加した。最終stage-v7／coastsun-v7で実表示したが、硬い分節が残るため白波工程全体の画質は未受理。参考品質の完了ではない。

ゲーム側 `Scene.cs` の `BreakingCrestRecipe` を `-SurfPacket Breaking` で選ぶ。32個の固定curl断面と48個のfragmentを、同じCurved packetのpath・7.5秒phaseから公開Instance変換で動かす。前傾→落下→薄く広い着水を作り、海面CameraLodと保存泡のHistoryは維持する。Opaqueの同Sun／Sky／Shadow／Depth／Normal／rigid Motionへ接続した。GPU FFTの実高さと厳密なcontactを読み戻す方式ではなく、mean water／packet／groundの作者anchorである。

第2GPU Geometry bindingは現在Graph weight31から34へ増えるため、この単位は固定Meshと既存Instance契約を利用する。上限を緩めず、新Compute／binding／History／Backendを追加しない。3D流体の砕波・体積保存・自然破断・多孔質volume・細かいsprayは残る。

## 変更に対応する確認

- `stage-v1` のCPU Source Inspect：Compile1261.8387ms、Error0。GPU表示前の確認でありCook／画像品質の認証ではない。
- 最終共有頂点の `stage-v2` に対する限定CPU5群：実curl762頂点／1008三角、fragment384頂点／128三角。有限・非退化・外向き、151phase×80姿勢の正非ゼロscale／可逆World／全頂点AABB、周期端の地表下退避、同packet pathを確認。Build8.62秒／警告0・Error0。Engine Buildは実行しない。
- 初回 `look-v1`：可視雲Shaderの再Cookで既存60秒制限を超え、表示0で終了した。失敗原本を保持し、discovery76資源の回収とconsumer終了を確認。該当post.slang／IRは前回10.99の受理済み製品と同一だった。新形状の描画成功や失敗へ置き換えない。
- 固定curl表面のPosition／Normal／UV／三角を変えず、共有indexで2016→762頂点へ削減した。通常FrameのWorld値検査に使う頂点数を減らし、Meshの毎Frame生成／uploadを避ける。
- 共有Cook cacheは256件の既存上限に達していた。既存cacheを保持し、専用cacheへ前回受理済み21 Post製品・13,663,632bytesを取り込んだ。通常のEngine cache readerでhash／IR／生成Source／Reflection／SPIR-Vを検査して再利用する。timeoutや容量上限を引き上げない。wrapperへ任意 `-CookCacheDirectory` を追加した。

CPU確認のScene／CoastalRecipeは `stage-v3` と同じ。stage-v3の追加差分はcache選択のwrapperだけである。今回のSource24入力／16 C#、受理済みEngine／Live19製品を凍結し、後発root Source・全root Build・SDK／NativeAOT／他Targetと区別する。証拠は `artifacts/ocean-breaking-crest` へ保存する。

`look-v3` の実一周期は前傾・落下があるが、硬い青い分節、浮いた大粒、着水後の白い薄板が目立つため画質未受理とした。stage-v4で断面の規則凹凸と高さ差を減らし、fragment半径を約半分、着水時のsection支持を12%へ減衰した。限定CPU5群を変更したMesh／Poseにだけ再確認しpassed、Build14.44秒／警告0・Error0。stage-v5はcasterを外しただけで、対象helperは同一。

`coastsun-v5` は専用foam Material programによって `AUTHORING_COOK_CACHE_CAPACITY` で表示0の拒否となった。stage-v6は既存plain MaterialへUniform `tidalFoamNormalWrap` を共用したが、泡以外のplain bindingに値0を明示しておらず `MATERIAL_UNIFORM_BINDING` で表示0の拒否となった。候補521資源とdiscovery76資源はそれぞれ全回収、失敗原本を保持する。最終stage-v7はBreakingのplain全件に0、泡だけ3を明示し、他programへ余分なUniformを渡さない。Emission0、Off/Curvedの旧Shader・2Uniform経路を保持する。専用foam programを除き、Cook32の上限を維持した。stage-v7のCPU Source InspectはCompile1223.6578ms／Error0。新GPU結果は次節へ記録する。

最終Mesh／PoseはCPU5群を確認したstage-v4と同一で、未使用定数1行の除去だけを専用lineageへ記録した。Material binding修正では旧CPU suiteを繰り返さない。通常FrameでMesh／Texture／terrain配列を生成しないが、80個のWorld更新と約42,816頂点の既存CPU変換・有限値検査は残り、新CPU費用0とはしない。

## 実GPUと画質判断

最終stage-v7／coastsun-v7は1080p producer、共有1440×810の900Present・15秒のengine clock・2周期、Camera899変更を完了。24作者Pass／4History・世代1、通常表示の画像readback／CPU画像転送0、producer822資源とdiscovery・consumer・共有handleをそれぞれ正常回収した。凍結24入力／16C#・19製品は今回の実行と照合済み。変更は5game入力、Engine Buildはない。

実画像144／216／288と第2周期594／666／738／882を目視した。白い波頭が前傾→落下→小片へ変わる形は従来height fieldと異なる。旧look-v3の硬い青色は解消したが、32断面の継ぎ目が硬い白い帯として読め、落下後も丸い小片と基底波の接触差がある。**初回Geometryの実表示であり、自然な砕波・着水泡の画質受理ではない。** Breakingは明示選択の試作とし、既定OffとCurvedを保持する。900Frameの実行枠内で早期画像を確認し、その同じrunの記録を完了した。別の品質認証runを追加しない。

[実録画](../artifacts/ocean-breaking-crest/recording-v7/preview.gif)は実1080p PNG150枚を960×540へ縮小し、engine clockの10fps・15秒で再生する。補間・再構成なし。wall clockの録画や実60FPSの証明と区別する。[最終1080p](../artifacts/ocean-breaking-crest/recording-v7/last-1080p.png)／[記録](../artifacts/ocean-breaking-crest/recording-v7/recording.json)／[completion](../artifacts/ocean-breaking-crest/completion.json)。

[性能記録](../artifacts/ocean-breaking-crest/performance-v7.json)：warmup30とCaptureを除く725件のGPU native stage中央値21.073696ms／p95 26.636192ms、Draw wall34.4686ms／p95 59.4587ms。Capture隣接の影響を含み、GPU spanは共有copy／Presentを含まない。10.99はStatic・Capture5fps、今回はMoving・10fpsのため速度改善率を作らない。native peak859,751,184bytesで旧859,700,048bytesより51,136bytes増。安定60FPSは未達。

実game Compile1.3229184秒・警告0／Error0。今回の新Cook0／compiler起動0、検査済みdisk hit31。seedした21 Post件数や過去Cook診断数と合算しない。今回のcook directoryに新IRはなく、全使用Shaderを新しく生成・検査したという認証ではない。初回Present239.9196秒のうちrenderer準備224.9197秒で、cache再利用でもGPU初期化の待ちが残る。

再現は凍結stage-v7と受理済みProduct-live-v2、専用cacheを使用する。`Name`は存在しない出力名を選ぶ。wrapperが凍結時から変わった場合はhelperが拒否するため、対象Sourceを確認して新しいstageを作る。

```powershell
pwsh -NoProfile -File artifacts/ocean-breaking-crest/run-candidate.ps1 `
  -Stage stage-v7 -Name coastsun-replay1 -Frames 900 -CaptureEvery 6 `
  -CameraMotion Moving -Profile
```

## 残る品質

次の主制作は、断面を連続した波頭Geometryへまとめ、同frameの実波面へ接続すること。80姿勢のCPU変換・検査を減らし、公開Passの共有／融合で既存予算内へ収める入口を先に検討する。固定分節の高さ・照明係数だけを繰り返して自然破断の完成としない。その後に不規則な破断・飛沫と保存泡への着水連続性を仕上げ、水の厚み・太陽反射、空・雲群へ進む。

厳密な基底波接触、支持閾値での完全C1切替、自然な破断と多孔質白波、細かい飛沫、薄い水膜の粗格子筋、空・雲・Sunの参考品質は残る。完全owned8MiB・長期60FPSとSDK／Native／他Targetの完成を認定しない。
