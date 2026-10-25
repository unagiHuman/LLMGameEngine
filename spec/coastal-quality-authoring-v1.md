# 沿岸画質から再利用・画像修正へ進む制作契約 v1

2026-10-13。ユーザーが指定した順序は、**波打ち際を参考品質まで仕上げる → 再利用できる沿岸部品 → 画像比較と自動修正**である。現行の海の機能数、CPU fixture、有限値、Present成功は参考画質の合格を意味しない。

## 1. 波打ち際の完成条件

まず沿岸中央の約7mを制作範囲とする。同じ Camera・Sun・露出と波時計で旧版と候補を撮影し、近景と全景を確認する。

- freshの先端に丸い厚みと連結した白い密部がある。
- 後方は大小の開口・短い枝・残片へ移り、灰色の反射性の板が画面を支配しない。
- 等間隔の粒、同径の反復、浮いた泡、角ばった孔を目立たせない。
- 遡上、輸送、孔の成長、残留、消散が同じ波の時間軸でつながる。
- 周期端を含む連続した実描画で、出現の跳ねと固定模様を確認する。

実画像を見て不足があれば候補を修正する。白mask面積や連結数が増えたことだけで画質を受理しない。5FPS等のCapture動画を表示FPSや高速移動時Temporalの認証に使わない。

残留泡は現在の波phaseと出生年齢を分ける。固定頂点IDを再利用するときは、旧世代の実形状が地形下へ退役していることを各出生epochの前後で確かめる。branchのID再利用epochと遅い出生clockは区別する。global周期境界でlive残留が続くことは別検査であり、その確認だけでID再利用時の安全を認定しない。実動画での泡→孔縁／枝→残片の変化を併せて判断する。

参照はユーザーの[X動画](https://x.com/hajimetwi3/status/2104381179151753464)、既存仕様の[Pexels寄せ波](https://www.pexels.com/video/sea-waves-crashing-the-shore-leaving-spume-4107141/)、[水際写真](https://www.pexels.com/photo/close-up-of-foam-on-sea-shore-19487606/)、[NOAA写真](https://oceanservice.noaa.gov/facts/seafoam.html)。取得できなかった参考の画素を今回観察したとは記載しない。参考とエンジンの Camera・波時計が異なる場合は、厳密な画素差ではなく形・光学・時間の比較として扱う。

## 2. 受理した沿岸部品

完成した制作例から、波前線・地形接触・出生・消散・密集・分岐・Mesh予算を明示入力にした標準C#部品を抽出する。呼出側が Scene、Material、Shader、Pass、Resource、History、MotionとCameraを組み立てる。

Tidalの固有Scene、固定Pass列、隠れたengine分岐を必須にしない。公開部品の出力と式は差し替え可能にする。CPU作者推定の接触と同frame GPU rasterの接触を区別する。未対応の水没やTopologyは具体的に拒否する。

別の沿岸幅・seed・地形評価器を持つ小さな制作例で再利用を確認する。現在のLive source16件制限とGPU資源上限を維持し、抽出のためだけに隠れた大きなBuildやPassを追加しない。

## 3. 実画像による修正反復

実装済みのLive Session、accepted revision、cold Captureと画像レビュー入口を使う。候補C# → 受理Source/revision確認 → 同条件Capture → A/Bと参考を表示 → 画質判定 → 修正、を記録する。

1回の探索は最大3候補とし、失敗したCompileや画質候補は成功へ数えない。Compile失敗では旧GPU ownerを保ち、画質不受理では最後に受理したSourceへ戻して実画像で復旧を確認する。Timeoutを取消完了と解釈しない。

画像指標は修正の手掛かりであり総合画質点ではない。実画像を確認するLLMが原因と次の変更を記録する。限定したパラメータ探索を行う場合も、描画方式を自由に作り替えるLLM評価と区別する。APIキーや外部AIサービスを必須にしない。

## 証拠と費用

候補ごとにSource・runtime product・画像のSHA、Camera、時計、Capture条件、資源回収、失敗と判断を残す。通常Game Viewの共有画像と診断Captureのreadbackを分ける。CPU fixture時間、Cook、GPU owner初期化、通常GPU/Draw時間を別記し、過去の性能値を新候補の値へ付け替えない。
