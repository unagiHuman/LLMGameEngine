# 水際全体への泡生成

2026-10-15。ユーザーから「海の波打ち際全部に泡が必要。Capture に映るところだけで判断しない」という訂正を受けた。[前工程](shore-foam-detail-performance-progress.md)の近景改善とは別に、対象領域の欠落を修正した。[全域の制作・受理契約](../spec/shore-foam-fullshore-v1.md)。

## 原因と修正

旧 Scene は水面が x=-8〜+8m、泡が中央約 2m のみ。Model の `1.01-abs(x+...)` と Mesh の ±1.1m grid が原因だった。実 indexed Geometry の旧検査でも、16m の約 12% にしか泡がなく、左右は 0%、片側約 7m の連続欠落があった。Camera を動かしても出現しない構造的な欠落であり、近景の白さや材質の問題ではなかった。

- Model／Mesh／Water の沿岸範囲を **同じ 16m 全幅**へ接続した。Camera／Capture は生成範囲を決めない。
- 全 x の現在の `Front(x,clock)` に、幅と肩が不均等な低い fresh 泡を供給する。born／Life が後方を退役させても、現在の水際の供給は残す。0／9.9 秒でも全消去しない。
- 有限写真 Guide は連続した mirror／warp で後方の孔・枝へ接続。写真の外だから泡が無いという制約を外した。水面全体を白く塗る方法は使わない。
- 泡は全幅一律の 320×24 front-relative 格子、沿岸間隔 5cm、先端付近 6 行・後方 18 行。水も同じ 321 沿岸列×13 行へ変更し、左右だけ粗い Water front と泡がずれる問題を避けた。
- 一つの Premultiplied Water＋Foam owner、最大 65,536 頂点／196,608 indices を保持。初期の 384×48／384×24 は予算を超えたため不採用。後端 grid と SDF が一致して浮動小数点の閉鎖漏れを作った試作も修正し、外側へ明示的な余裕を設けた。
- 既定を全幅の `Overview` へ変更。`Top` も全幅、`Left`／`Right` は x=±5.4m。従来の Close／Side／Neck と Free Camera も使える。

全幅へ同じ予算を配分するため、旧 2m 局所の格子密度は維持していない。微細な孔縁・泡群の近景品質は引き続き残務で、全域の存在確認を参考画質の完成へ置き換えない。

## 画像に依存しない検査

[独立 CPU 比較](../artifacts/shore-foam-fullshore-20261015/cpu-coverage/comparison.json)は、旧／新の実 Scene の三角形と UV を対象とした。Model の密度や Inspector の自己申告だけを検査していない。

| 検査 | 結果 |
| --- | --- |
| 対象 | 水際全幅 x=-7.99〜+7.99m、801 沿岸地点（約 2cm 間隔） |
| 時刻 | 0／0.2／0.8／1.5／2.5／3.8／4.1／4.5／5.5／6.5／8／9／9.9 秒 |
| 実 Water front | 最大 Z の端点列から補間、321 点、x=-8〜+8m |
| 実泡の支持 | 13×801＝**10,413／10,413 地点**。左右・中央とも 100%、検出した最長欠落 0m |
| Camera 依存 | 3 clock×3 離れた Camera 変更で vertex byte／UV／向き付き triangle 集合が同じ。変化は透明 sort 順序と View |
| 合成容量 | 標本最大 **31,355 頂点／184,344 indices**、既存上限内 |
| indexed 閉鎖 | 0.8／3.8／6.5／9 秒、不正な辺 0。極小 triangle 最大 14 件は残る |

各沿岸地点の前線 -12〜+4cm を 4mm 刻みで走査し、実 top triangle の交差、実 Water／Sand の高さ、補間 H／rho の `1-exp(-1050*H*rho²*.18)>=.10` を調べた。これは canonical micro 係数下限による光学支持であり、画面の facing／照明を含む正確な pixel opacity ではない。孔の全面充填も要求しない。有限の標本時刻・地点での検査であり、全連続時間の数学的な証明とは区別する。[検査の詳細](../artifacts/shore-foam-fullshore-20261015/cpu-coverage/README.md)。

[別の Mesh 単体検査](../artifacts/shore-foam-full-coverage-20261015/cpu-fullshore-mesh/result-320x24.json)でも 8 clock の閉鎖・有限／単位 Normal・再生成 hash 一致を確認。泡単体最大 27,182 頂点／161,304 indices。Water は 4,173 頂点／23,040 indices。丸い wall は Scene 端から約 2mm 外へ膨らむため、生成範囲の比較はその許容差を含む。

## 製品・実動作

作者入力 candidate-v1 は 7 file SHA256 `2b00c0929cb37404b3387c158307afa3052b278219c1b3c11c4a721f3b89eace`。[凍結 receipt](../artifacts/shore-foam-fullshore-20261015/candidate-v1/receipt.json)。前工程の Live Release 対応済み runtime 23 file を同 byte で再利用、今回 Engine Build は 0。別セッションのエンジン変更を混入させていない。

全幅 Overview は 90 Present、左・右各 20、全幅 Top 12。producer Capture 1920×1080／共有 Present 1440×810。通常画像転送 0、failure／cleanup failure なし、終了後 native object／allocation 0・共有 handle 回収。[閉鎖照合](../artifacts/shore-foam-fullshore-20261015/completion-v1.json)。

[全幅の実 GPU GIF](../artifacts/shore-foam-fullshore-20261015/overview-v1/recording/wave.gif)。実 Capture の縮小であり、作者 clock に沿う再生。GPU ms／測定 FPS の認証ではない。前工程の局所 Scene の性能値を新しい全幅 Scene の値へ付け替えない。

`artifacts/shore-foam-fullshore-20261015/run.ps1 -Name <新しい名前> -Stage candidate-v1 -View Overview -Frames 0 -CaptureEvery 0 -AnimationStep 0 -Optimization release` で全幅の wall-clock デモを起動する。WASD／右マウス、Q/E／Shift、F で全幅 Camera へ戻る、Space 停止。左右へ移動しても全域の泡は生成されたまま。

## 今後の判断

画面内の一部だけで完成を判断しない。この条件は本海 Scene へ統合するときも維持する。残る白 body の滑らかさ、丸斑点、湿った孔縁と反射水路の自然さは、全域の供給を保ちながら改善する。現在の 16m 比較 Scene の修正であり、無限海面や別 Scene への統合の完了ではない。
