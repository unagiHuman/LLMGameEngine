# 波打ち際の先端に沿う白い泡帯

2026-10-11。ユーザーの「波打ち際のエッジにある白い泡が再現されていない」という指摘を扱う。[前工程](ocean-shore-wash-v1.md)の砂上の残留泡は現在の水際の泡帯ではない。[今回の進捗](../plans/ocean-waterline-edge-progress.md)を参照する。

## 現在の水面と砂の交差へ接続する

明示Continuousで、実描画水面のworld heightから同じ地表heightを引いたdを使う。最終`WaterlineFoamBand`はd=.002→.004mで立ち上がり、.022→.026mで消える。地表高−.12→.02m、.35→.50mの有限shore支持を掛ける。全演算を標準C#の型付きShader式で組み立て、NativeやSamplerを追加しない。

水より低い砂や、過去のwetness境界、波頭から一定距離の曲線を先端の代わりに使わない。現在の薄い水面上に沿う帯であり、薄い内部水たまりも条件を満たせば含まれる。一般Sceneのconnected-front分類や流体front solverではない。

Signalでは厚い波頭のfresh coverageと先端のcoverageを分ける。先端は一定coverage `.65`、age0、同じsurface rest座標／footprintから、既存owned atlasをPatch1.2m／Bubble.8m、Breakup1／BubbleStrength.9／CoverageErosion.95で読む。detailを.65で正規化した後、Smooth(.08,.5)で密な部分の白さを保ち、`.98 × band`を最後に掛ける。bandの強さで孔の閾値を変えず、低いR密度には真の零の孔が残る。Gradientモードは既存と同じ`SampleDeformedMaterialCoverage`とidentity deformationを使い、新しいNative名を宣言しない。

先端は深い波頭用の.01→.07m depth gateを通さない。旧輸送泡の**表示**は`1-band`を掛け、先端の孔を旧泡で埋めない。既存のSun／Sky／geometry Shadowの泡radianceが白さと陰影を作る。stored coverage／輸送・年齢は保持し、新しい泡Historyを作らない。この瞬間的な光学表示をHistoryへの出生・実気泡量と呼ばない。遠景では既存footprint filterで孔が平均化され、自然なconnected frontや気泡の体積を保証しない。

## 薄いFilmで泡を消さない

Colorの`SurfaceCoverageFromPosition`で同じdepth／地表支持から同じbandを作り、`max(旧Film coverage, band)`を返す。Filmは水深3mmで約.104、5mmで約.259なので、ここを変更せずに泡だけ足すと先端の白さが薄まる。4〜22mmのfull bandではFilmによる再減衰を避ける。帯の孔では水の光学応答が見える。

既存opaque depth／facing／水面validの拒否は保持する。砂より下の水面を表示する変更ではなく、bandもd≤2mmとd≥26mmで零。広域洗い波のplateau d≈26.864mmも先端帯に含めない。plateauとの差は.864mmであり、一般Scene／大world座標でのf32誤差の保証ではない。

砂の広い残留泡は既存opacityの.25倍へ弱め、現在の水際の白い帯を主役にする。元の保存泡・wetnessと孔のatlasを削除せず、後退後の残留表示を続ける。

## 範囲と確認

Engine／Live19製品を再利用するゲーム側の制作。Geometry／水のheight・rate・Motion／History transportは変更しない。既存atlasのtexture fetchをSignalへ2回追加し、追加Pass／Buffer／History／resource／Nativeは0。24作者Pass／4History・Native32／nodes4096／resources8上限を維持する。初期stage-v1は読み取り追加0だったが均一な白い線が残った。stage-v2で先端細部を分けても薄い灰色の断片になったため、stage-v3でband拡幅と白さのcontrastを適用する。

確認対象は、前進・後退する実水際に白い狭い泡帯が付くこと、広い砂の白塗りと区別できること、移動Cameraで表示が続くこと、通常画像転送0と資源回収。Compile／数学的band確認を画質受理と区別する。細かい気泡体積・自然な分裂／spray、一般surface metricとfront分類、参考画質・安定60FPSは後続。
