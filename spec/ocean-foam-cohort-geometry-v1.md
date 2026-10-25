# 輸送された後方泡の孔縁とGeometry

2026-10-11。Tidal CoveのContinuous構成を対象に、[後方の孔・裂け](ocean-foam-tail-fracture-v1.md)と[閉じた泡筋](ocean-foam-strand-geometry-v1.md)に追加するゲーム側C#契約。[実装・記録](../plans/ocean-foam-cohort-geometry-progress.md)。

## 同じ状態から制作する

`CoastalRecipe.ReadFoamCohort`は既存のRetained coast material atlasを4cell×meta/momentの8tapで読む。coverageでpremultiplyされたage・出生plane座標を双線形補間し、coverageで割った平均と空間商微分を求める。Clear外、cold、live閾値以下は空として扱う。4cellは同じ完了clockで現在Geometry clockに一致することを要求する。有限性・coverage範囲・valid bit・age/座標のmoment包絡を検査し、腐敗をcoldやClear外へ隠すfallbackは行わない。

これは同atlasから得るmean-cohortであり、泡粒子ごとの出生履歴や物理的な破裂を表さない。Native Slangの4helperと型付きC#演算で構成する。保存schema・一般Engine APIの追加はない。

`TailAppearanceMaterial`の`e=q*(1-S(1.5,8,age))`、`core=e²`をGeometryと見た目で共有する。B/2.6mの孔とR/.70mのbridgeは、同じ輸送出生座標、年齢.25～4.5秒、coverageに従う。Continuousでは追加のscalar strainによる閾値変更を外し、座標の変形によって孔を伸ばす。物質座標の実商微分を高さの微分へ使い、unsupported mapのfootprint用identityを実空間微分へ取り違えない。

## 解像する形と微分

`ShoreFoamPattern.RearGeometry`はB mip4、R mip6の固定texel中心4tapを使う。Geometry footprintは中央横2cellの約.42857m。固定mipの双線形微分、age/coverageで動く閾値、live支持の積微分をC#で明示する。

後方の島は最大2.5cm、孔縁は最大7cm、合計最大9.5cmの高さ。fresh Wash Leadingの下では二乗の逆支持で後方reliefを抑え、既存14cm fresh rimと役割を分ける。薄いwet residueは同じ三角地表とcoverageから地表上最大1.8cmを基準に持ち上げる。地表との差には3mm幅のC1 positive-partを使う。Boundsには追加relief包絡を含める。

Continuousのfold後の実worldXZでcohortと地表を読む。孔のworld-space gradientは実接線へ連鎖させ、wet residueの`target-currentY`は各parameter接線へ直接微分する。負のJacobianや垂直面を`Normal.y`の正値clampで逆変換しない。Geometryの細孔は解像しないため、view-filtered optical detailとの細部完全一致は保証しない。閉じた垂直壁・独立泡体積・自己衝突を作る方式ではない。

## Motionと部分水没

新しい孔縁は既存GPU海面の頂点へ入るので、前回成功した実頂点とCameraによる既存deformation Motionへ含まれる。離散Historyを根拠のない連続height rateとして扱わない。通常の水面遮蔽・屈折は維持する。

CPUの任意topologyを持つ閉じたlobe/strandは別経路で、正しい前成功頂点Motionが未対応。exact ObjectIdのappearance History拒否を維持する。部分水没の動く交差線・水面裏側・deformed exit/TIRは未対応で、平均平面の水中処理を完成へ読み替えない。

次の一般APIは、任意indexed meshの安定triangle/barycentric対応、前成功vertex所有と完了時commit、reset/reload/restart時の失効、浮沈する同波面のfront/back交差を必要とする。既存4History上限を増やして回避せず、共有packingまたはowner内部の前成功streamを設計する。未対応の形は具体的に拒否する。

## 固定topologyの負荷削減

`ShoreFoamClumpRecipe`はprivate不変unit/角度/UV templateを使い、法線scratchだけArrayPoolへ貸借する。返却頂点arrayは毎call新規、既存の不変index共有契約を保つ。保持済みMeshを後のframeで変更しない。CPU生成・hash・`SetGeometry`のコピー・頂点upload自体は残る。

Vulkan `EnsureMesh`の既定経路は、前Fence完了、記録中slotなし、pending GPU frameなし、同vertex/index容量、完全一致index bytesの場合に既存vertex bufferだけを更新する。CPUのprivate vertex bytesとflat SHA256(vertices followed by indices)は成功したwrite後に更新する。index uploadと両bufferの再確保を省く。宣言AssetShaやobject参照だけで再利用を決めない。

サイズ/topology変更、legacy比較、未完了slotは旧replacement経路を使う。全GPU1 Fence待ちの除去、GPU2 oceanの解禁、頂点転送ゼロを意味しない。`InspectCpuPreparation`の追加init property `MeshVertexOnlyUpdates`、`MeshVertexOnlyUploadBytes`、`MeshIndexUploadReuses`で実更新を数える。旧record constructorを維持する。

## 確認範囲

24作者Pass/4History、4096nodes/32Native/8resourcesの既存上限を保つ。Geometryは最終3914nodes/32Native/5resources。使わないSVD/footprint生成を外し、Smoothの値と微分を型付きC#で記述した。2D内積は現在の公開DotがFloat3限定のため、公開Native declarationから明示する。今後の拡張は共通式・不要宣言の整理や共有packingを先に行う。

CPU人工参照、実C# Meshのbyte同一性、実GPU buffer handle再利用/旧経路とのattachment bits、1080p共有表示をそれぞれ別の証拠として記録する。GPU1・Windows CoreCLRの限定確認を、全時刻の画質、参照映像の達成、60FPS、SDK/NativeAOT/他Target/全root Buildや完全owned8MiBへ拡張しない。
