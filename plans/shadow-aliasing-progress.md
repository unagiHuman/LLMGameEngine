# 海SceneのShadow投影精度改善

2026-10-08、10.65。ユーザーの「影にジャギーが目立つ」への対応。既存エンジンProduct `artifacts/visible-sun/live-v4` を再利用し、ゲーム側の公開C#制作だけを変更した。エンジンDLL／Shader ABI／保存schemaの変更はない。

## 原因と変更

低いSun（高度9.2106°）に対し、2048のShadow Mapで110×100mを覆っていた。縦texelは4.8828cm、水平地面では低高度の投影により約30.5cm相当となり、長い影と岩の自己遮蔽に大きな段差が出た。現在の3×3 PCFも整数texelに固定され、fractional UVを補間しない。

`TidalCoveScene`の構築時に、全静的InstanceのWorld変換後の実頂点と、動く海の宣言済みGeometry BoundsをLight空間へ投影する。海は描画と同じ`CoastalBounds`を共用し、FFTの係数envelope、event、runup、ground／filmを含む。CastShadow=falseの水とTerrainも受光範囲へ含める。0.5mのpaddingを付け、中心をtexelへ丸めて一度だけfitする。Camera移動中の再fit／毎frameのSnapshot複製は追加しない。

OffCenter投影のVulkan Y反転はM22とM42の両方に適用。near／farは全caster・receiverを含み、公開`WithProjection`／`HasSameLayout`で既存mapのidentity・sizeを保つ。砂Materialのcaustic shadowも`WithShadows`／`SetMaterial`で同じ宣言へ差し替え、main／background lightingと共有する。更新した宣言とBindingをAsset hashへ含める。

範囲は79.2741×24.6176m、depth span78.3535m。縦texelは1.2020cmで約4.062倍、横は5.3711→3.8708cm。旧device bias .0006（depth179mでWorld約10.74cm）をWorld2.5cmの明示値へ調整し、新depth spanからdevice biasを計算する。Slope-scaled biasやcontact shadowの実装ではない。

公開C#の既存G-buffer／ShadowVisibilityを使う`run.ps1 -ShadowDiagnostic`を追加。反射・IBLを除外し、同じSurfaceの可視率を表示する。Windows TargetのBloom／Tone／FXAAは旧／新とも適用され、画面の色をraw数値として扱わない。影の段差と水面／反射の輪郭を分けて調べられる。通常は無効、Water光学診断との同時指定は拒否。Source inspectionにcoverage、world texel、bias、全envelopeのclip範囲を追加した。

## focused確認

- 実GPU確認の`source-v4`は14fileの制作Source snapshot。最終`source-v5`はPost説明と診断の同時指定拒否だけを追加した。CPU inspection passed。全envelopeの最大abs clip X=.9876693／Y=.9598070、device depth .0063813〜.9936187でpadding内。resource layout保持を構築時に検査。
- 同じRunup Camera・Time6の旧／新実GPU PNG、可視率だけの旧／新PNGを取得。岩の大きな段差が細かくなったことを確認した。[実GPUの3倍crop比較](../artifacts/shadow-aliasing/shadow-comparison.png)。旧diagnostic sourceは旧Sceneに同じ可視率表示を足した別snapshotで、旧記録を上書きしない。
- 最終Beachの180frame（animation step1/60、3秒）は1920×1080 producer／1440×810共有Present、Camera179変更。4Historyは世代1、各181frame。通常画像readback／CPU転送0、180Present完了／pending0、failure／cleanup failureなし。
- 最終producer native699／699、consumer23／23、NT9／9、live／allocation0・ALC0、正常回収。producer peak824,608,784bytesは旧通常Sceneと同じで、map容量・Pass／Resource／Historyは増えない。診断構成の数値とは区別する。
- エンジンBuildと旧成功GPU suiteを繰り返さず、既存ProductでC#候補をCompileした。初回`inspection-v1`の私有Frameへの誤ったproperty参照は`ToForwardFrameInput()`へ修正し、失敗原本を保持。最終Source／Product照合は[completion.json](../artifacts/shadow-aliasing/completion.json)。

最終[実画面](../artifacts/shadow-aliasing/fitted-beach-video-v1/consumer/aureole-180.png)／[3秒GIF](../artifacts/shadow-aliasing/fitted-beach-video-v1/preview.gif)。Captureを含む短い確認で、FPS改善や長期60の測定には使わない。

## 残る品質

整数3×3 PCFの細かい段差は残る。次の一般基盤は、旧Shader製品とSampling契約を区別したfractional-UVの比較結果補間、斜面向けbias、Camera距離に応じた安定したCascade選択。今回のfitはbounded Tidal Coveの制作で、一般Sceneの自動fit完成ではない。反射／水際のGeometryやSSRの輪郭aliasingは別の問題で、Shadow改善だけで解消した扱いにしない。
