# 岸際一本の波：白塊・薄片・局所切断の改善

2026-10-15。[前回の根本再制作](shore-foam-rebuild-progress.md)を継続。旧 Tidal の全景へ統合せず、標準 C# の ShoreFoamLab だけを制作した。[今回の実写動画・候補比較](../spec/shore-foam-quality-followup-reference.md)。

## 変更と意図

前回 v5 の硬い白塊と薄片は、輪郭だけでなく、厚い先端から排水した後方まで同じ不透明白材質を使っていたことが大きい。今回は実形状の厚み／密度を光学へ渡し、幾何と透過を同じ場へ接続した。

| 対象 | 今回の変更 |
| --- | --- |
| 大きい白塊 | 同じ出生 chart へ C1 の不等な cm 尺度の隆起／凹部を入れ、密度だけの滑らかな押し出しを弱めた。Normal だけの追加ではない。 |
| 後方の薄片 | 全体 Life による一様な高さ潰しを廃止。終端は輪郭が収縮し、低密度の残片は現在の幅に応じた丸い断面へ。実 H／排水後 rho を頂点 UV へ渡した。 |
| 白さと透け方 | `A = 1 - exp(-1050*rho²*H*C)` の作者用光学近似。C は細胞の縁、厚い body の支持と footprint fade から生成。厚い先端は密、薄い後方は透明な孔と白い気泡網へ移る。粗さも同じ A で変わる。物性測定済みの海泡係数ではない。 |
| 微細な気泡 | 149／367 per m の不等 cell、seed ごとの半径／縁幅／強度、二帯域の密度を使う。最大 0.7 mm の bounded Normal proxy。world XZ−material travel で移流する光学 chart であり、写真の exact birth chart ではない。 |
| 接続と切断 | 同じ material chart を不均等に伸ばし、age／密度に応じた局所 neck 排水で輪郭を侵食。毎 frame の別模様生成や全域 alpha fade で切断を装わない。 |
| 水との合成 | 水と閉泡 Geometry を単一の Premultiplied mesh／instance へまとめ、実透過で砂・水が見えるようにした。泡の硬い CastShadow は付けない。砂の共通 Wetness は維持。 |

写真由来 256×128 の初期 density／edge は前回と同じデータである。写真の形を動かす作者モデルであり、二相流体、空気量保存、流れから生成する汎用海泡ではない。

## 公開 API と透明合成の範囲

現行の公開 Forward 契約は UV float2、Premultiplied は Identity World の 1 instance、CastShadow=false。Engine の制限を緩めず、水と泡を一つの作者 mesh へまとめた。水の UV.x は負の tag、泡は `(actual optical H metres, rho)`。三角形が両 tag の頂点を共有しない。

camera に対する centroid の投影深度で、index を安定した奥→手前順へ並べる。vertex は変更しない。閉泡の裏側で同じ光路を二重に足さないよう、元 Geometry Normal と View の dot による片面近似を使う。これは OIT や厳密な透明 volume 積分ではなく、交差／極端な視点では順序誤差が残る。

Live は Frame の後に最終 Free Camera を通知するため、sort は前回受理 Camera を使用し、急なカメラ移動では 1 frame の順序遅延がある。著者 Camera は別に保持し、F の復帰を壊さない。通常の公開 `Scene`／`Material`／`Pass` だけを使い、エンジンの Sample 専用分岐や新 GPU resource は追加していない。

## 実写と候補の比較

今回はブラウザー再生が復旧し、Everett Bumstead の Pexels 34568946 と Jordy Montesinos の 4107141 を直接再生・停止して観察した。厚い先端、白い橋と大小の孔、後方の細い残留筋、水路の反射を比較した。詳細は[新規閲覧台帳](../spec/shore-foam-quality-followup-reference.md)。撮影尺度・速度・光・Camera は一致しないため、RGB 差や物理速度の一致を認定しない。

| 候補 | 実描画 | 画質判断 |
| --- | --- | --- |
| v1 | 近景 150 Present | 不透明白板と暗い下面は弱まったが、後方が太い多角形の針金網へ見える。水 patch の矩形端も画面内に出た。 |
| v2 | 近景 150 Present | 細かい不等 cell を主体にし、seed で白線幅／強度を変えた。水の外縁を画面外へ伸長。太い網は弱まったが、一部の後方が霧状 grain に溶ける。 |
| v3 | 近景 150 Present | 水だけに二帯域の細波 Normal を試作。規則的な斜め縞と整列した輝点が目立ち、画質不採用。v4 では完全撤去した。 |
| v4 | 近景 150、Neck 100、低い横 90 Present | 同じ実形状を保ち、光学係数 650→1050 で低い白筋の contrast を戻した。旧白板へ戻らず、局所候補として受理。大 body の丸棒／白ゴム、一部霧状 grain、平滑な灰色水との分離と参考品質は未達。 |

水の高さ／細波 Geometry は前回モデルを維持する。v3 の見栄えの悪い水模様を最終へ残さない。

## 一箇所の実連結破断

[実 C# trace](../artifacts/shore-foam-quality-20261015/fracture-trace-v1/result.json)では、固定 material UV `(.8032005,.75012183)` を数値逆写像し、0.05 秒間隔で追跡した。逆写像 UV 誤差は約 2e−7 未満。

| 作者 clock | 同一 UV の World XZ | Signed distance |
| --- | --- | --- |
| 3.5 s | (.6717594, .6572290) | +3.949 mm |
| 4.0 s | (.6759248, .6688483) | −0.282 mm |
| 4.5 s | (.6798216, .6712759) | −4.651 mm |

実 indexed mesh の union-find では、3.5 秒の一つの親成分 948 頂点へ両代表点が含まれ、4 秒は 590／336 頂点の別成分になった。field の符号だけでなく実三角形の連結も分離している。現 Model／Mesh／Guide の source hash を照合し、Neck camera の実 Capture 3.5／3.8／4／4.5 秒へ対応付けた。

これは作者モデルの同 chart で一箇所が切れる証拠であり、すべての枝の自然さ、実写と同一の気泡 identity／破断速度、物理流体の認証ではない。拡大では cell 模様と滑らかな小 body がまだ見える。

## 最終入力・確認範囲

採用入力は `candidate-v4`、7 file SHA256 `75bcf5df60e07010de244376e971c89667f566b0daac80a8e224a7e919a9e493`。[凍結 receipt](../artifacts/shore-foam-quality-20261015/candidate-v4/receipt.json)。Engine Build は今回 0、前回 no-History guard を含む 23 runtime file を同 byte で再利用。Live の内部 compiler hash と recipe hash は別の算出法である。

- [最終 CPU Scene](../artifacts/shore-foam-quality-20261015/cpu-final-v4/result.json)：同 Source の 11 clock、Scene.Validate、1 Premultiplied instance、UV 光学値の範囲、camera のみ変更した index 順序、vertex 不変／著者 Camera 保持。CoreCLR Build 3.11 秒、警告 0／error 0。標本最大 26,979 頂点／160,512 indices。水は 3,185 頂点／18,432 indices。
- [Model／Mesh の CPU](../artifacts/shore-foam-rebuild-20261014/cpu-fracture-v1/result.json)：8 clock、活動中 6 clock の indexed 閉鎖、有限／単位 Normal、同 clock の再生成 hash。0／9.6 秒の非表示 placeholder は閉 volume から除外。極小 triangle は最大 15 件残る。Model／Mesh は最終と同本文であり、後段 Shader の画質検査とは分ける。
- 最終 GPU は同 source／runtime で Close 150＋Neck 100＋Side 90 Present。1920×1080 producer Capture／1440×810 consumer Present、通常画像転送 0、failure／cleanup failure なし、native object／allocation 0、共有 handle 全回収。[集約照合](../artifacts/shore-foam-quality-20261015/completion-v4.json)。
- NoProfile、GPU ms／60 FPS は未認証。CPU 再 meshing と三角形 sort の費用があり、本海 Scene と同等の performance は主張しない。History／Motion は 0、Topology 変化に誤った前頂点を再利用しない。

## 見る・操作する

[近景の実 GPU GIF](../artifacts/shore-foam-quality-20261015/close-v4/recording/wave.gif)／[同一接続部の実 GPU GIF](../artifacts/shore-foam-quality-20261015/neck-v4/recording/fracture.gif)／[実写・旧版・今回の比較表](../artifacts/shore-foam-quality-20261015/comparison-v4/comparison.png)。GIF は実 Capture の crop／縮小で、作者 clock に従う再生。測定 FPS ではない。

`artifacts/shore-foam-quality-20261015/run.ps1 -Name demo-v4 -Stage candidate-v4 -View Close -Frames 0 -CaptureEvery 0 -AnimationStep 0` で wall-clock のデモを起動。WASD／右マウス／Q/E／Shift、F で著者 Camera、Space 停止。Neck／Side／Top も選択できる。デモ用の書き換え可能な source copy を分け、凍結原本は維持する。

## 残る画質

三項目の実装を進め、硬い後方白板・暗い下面・太い網の減少と、一箇所の実連結破断は確認した。参考品質は未完で、次は大 body の丸棒感、近景で露出する気泡網と霧状 grain の中間密度、水路反射／濡れ接触を仕上げる。横視点では水際の硬い多角形境界と滑らかな枕感も残る。厚みを再び一律に下げたり、規則的な水模様を加えたりして、別の不自然さへ置き換えない。

全景統合・沿岸部品化・自動画像修正へ進む前に、この一波の画質判断を継続する。
