# Exact terrain heightだけを制作する入口 v1

`WorldTerrainHeightBinding.SampleHeightOnly(point)`と`WorldTerrainHeightAuthoring.SampleHeightOnly(...)`は、gradientが不要な制作で明示的に選ぶ公開入口である。旧`Sample`と`SampleWithGradient`は旧Native宣言・IR・生成順序を保持する。新入口は同じ共有実装からheightを取得し、不要なgradientの宣言と式を作らない。新しいShader schema、Capability、Backend分岐はない。

4個のexact f32-byte knot、三角形の選択、cell fraction、texel中心、signed height、Clamp／Rejectとowned atlasの全byte照合は従来と同じ。位置全XYZ・UV・weights・全4knotのfinite検査、knotの絶対値100000以内とdomainの拒否を維持する。未使用weightのknotも検査する。無効位置の採取UVは安全なtexel中心へ退避し、高さにはNaN sentinelを返す。owner・WorldPosition型・対応Stageの条件も維持する。

旧`Sample`はgradientの演算・sentinelもGPUで監視する。新入口はgradientを計算しないため、その余分な演算の監視は行わない。これは不正なterrainを許可する変更ではない。immutable terrainは2〜129 knot、extentは各軸.001以上、全heightは絶対値100000以内でCPU検査済みである。隣接height差は最大200000、derivative scaleは最大128000で、未要求gradientの絶対値は2.56×10¹⁰以内となりfloat32で有限である。UV／weights／全knotの同じ検査が通ったとき、この不要なgradientのoverflowを隠す余地はない。gradientが必要な照明・normal制作は`SampleWithGradient`を使う。

同じShaderでheight-onlyだけを使うとterrain Nativeは従来5個から4個になる。別の制作でgradientを要求すれば同じNative群を共有し、gradient Nativeを追加する。Shader Native32／Resource8／Node4096、asset・保存・GPU資源の上限は変えない。GPU binaryの容量削減は実Cookの結果で確認し、IR node数だけでは認証しない。

Tidal Coveではrich refraction boundaryの海底高さだけが新入口を明示選択する。近景・広域field、4回の屈折補正、causticの4 march／6 refinementを保持する。Legacy boundaryは旧`Sample`、radiance gradientは`SampleWithGradient`のままである。解像度・補正回数・field精度を暗黙に減らさない。

[focused fixture](../artifacts/ocean-quality-stability/height-only-focused/README.md)は旧Productとの旧入口Canonical／生成比較、4tap・gradient非生成、tiny GPUのexact旧height／CPU oracle、Clamp／Reject・invalid／owner・候補失敗保持と回収を扱う。Source準備と実行結果を区別し、一般品質・性能・他Target・60FPSの認証へ合算しない。
