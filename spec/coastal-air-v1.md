# 沿岸Sceneの空気輸送と公開C#制作

2026-10-08、10.66。既存公開Shader／Pass／Resourceの制作例であり、新しい固定描画方式を追加しない。制作Sourceは`assets/showcase/tidal-cove/AirRecipe.cs`、結果は[進捗](../plans/coastal-air-progress.md)へ記録する。

本資料の .0045/m・近景からのmistは10.66時点の履歴。現在の低解像度／LUTと、.0015/m・距離20〜60mで近景を保つ制作仕様は[沿岸Airの現在契約](coastal-air-performance-v1.md#近景を保つ沿岸haze)を参照する。物理RGB大気の係数は維持する。

## 構成とSource

同じSkyの`AtmosphereModel`から`AtmosphereAerialReference`を作り、最前面の同View Depth→`VolumeFogShader.Ray`→`AtmosphereShader.Integrate`→`CompositeGeometry`でRGBの遠景減衰・散乱を合成する。水を除外したLayerのDepthは使わず、空気を水面の奥まで積分しない。World1m=1m、海抜0の固定referenceを使い、動くEyeは公開Viewから取得する。通常Frameで大気Source／Cube／IBLを再作成しない。

沿岸の追加湿気は明示の別mediumとして定義する。海抜0でextinction .0045/m、scale height5m、height8〜14mで滑らかに0へ減衰、最大ray96m。海抜以下は最大densityへclampして指数増加を防ぐ。これは海上Viewのmediumで、水中は既存の別制作構成を使う。

Scatteringは同Sourceの直接Sun×Henyey–Greenstein phase（g=.55）と、上向きDiffuse Cubeの.65倍という明示ambient近似を使う。Diffuse Cubeは球平均Sky radianceの真値ではない。各mist midpointで公開ShadowVisibilityを読む。主大気はRGBのsingle scattering、mistはscalar extinctionのsingle scatteringで、二つを順に合成する局所近似。完全な混合medium同時積分ではない。

1つのHDR Color Shader／Passへ両輸送を構成する。8stepずつの有限積分、physical rayは最大180m、mistは最大96m。clear Skyに主大気を重ねず、低層mistだけをclear rayにも合成する。入力alphaを保つ。水Colorの後、既存のappearance confidence付きTemporalとTarget Bloom／Tone／FXAAの前へ接続する。追加History／render-extent数値recordは使わない。

## 制作・探索

`run.ps1 -AirMode Off|Physical|Coastal`で明示選択できる。既定Coastal、OffはAir Pass無し、Physicalは主大気のみ。影／水光学の診断はAir前で出力し、水中では使わない。環境値`TIDAL_AIR_MODE`も同じ名前のみ受理し、非対応値を拒否する。

`IRenderLiveSourceInspection`からモード、係数、scale height、top、積分step、距離、phase、ambient係数と近似の範囲を取得する。Source変更は通常の完全候補Compile／検査へ、失敗時は既存の旧候補保持契約へ接続する。今回のSceneでは係数をC#で変更する。新しいBackend分岐、Shader文字列のエンジン内部編集、低水準Bindingの手作業は制作条件にしない。

## Shadow資源の所有

公開Color／Computeで読むShadowは既存Deferred Lightingの実mapを借りる。LightingがMaterial-owned Shadowを借りている場合も、exact Scene／ID／hashの照合を通し、実producerのGraph resource名へ正規化する。Resourceと全Pass Accessを同時に揃え、実depth writerを保持する。異なる宣言を名前だけで統合しない。96Resource／48Passの上限、Shader ABI／保存schema／SPVは変えない。

## 品質と費用の境界

短いSceneでは通常の大気だけの減衰は小さい。濃い大気の演出を地球全体の係数へ混ぜず、沿岸mediumとして区別する。薄層を上向きに横切るrayの8step精度、雲との同時輸送、反射／屈折の続く光路、風で動くmist、multiple scattering、広いScene／水中境界は別工程。実画面の画質、GPU時間、全Native peak、通常画像転送・回収を測り、Shader式の存在だけで完成扱いしない。
