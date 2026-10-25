# 統合泡の時間品質：原因確認と不採用試作

2026-10-15。ユーザーの「止め絵として自然なタイミングはあるが、動き全体が非常に不自然」という指摘を受けた。**動きの品質は未受理。今回の時間状態付き試作も画質不採用とし、製品の作者入力を直前のrim-v2へ戻した。自然な動きを実装できたとは報告しない。**

[次方式と受理条件](../spec/tidal-foam-temporal-quality-v1.md)を、[前回の形態制作](tidal-foam-body-morphology-progress.md)より優先する。静止画の輪郭・白さの調整を続けても、泡全体が不自然に動く原因を解消できない。

## 確認できた原因

1. 現行版は3.8秒時点の成熟した孔・枝・厚みを固定し、全頂点を `REST Z = currentContactZ(x) - 保存behind` へ置く。後方まで現在の前線と一緒に移り、泡自身の出生・流送・排水・切断にはなっていない。これはSourceで確認した挙動。
2. 接触探索は毎frame・列ごとに最初の湿潤区間を選び、前回の枝を追跡しない。細かな二分探索は、別の区間を選んだことを修正しない。隣り合う異なる枝を一本のmeshで結ぶため、帯・長い三角形へ伸びる経路がある。
3. 前回の実GPU contactでは、固定3.8秒の隣接0.25mの列間に最大4.722158mのZ差がある。**これは空間差であり、時間jumpや流速の実測ではない。** 枝切替が時間品質へ与える寄与・頻度は未測定。
4. micro Normalがworld座標に固定され、動くbodyが細部を横切ることも副因となり得る。泡は水Temporalの後で合成されるので、全体の牽引を水Temporalの残像だけで説明しない。

既存実画像の観察は [motion監査](../artifacts/tidal-foam-body-morphology-20261015/motion-audit/motion-rim-v2-readonly.json)、接触とSourceは [contact監査](../artifacts/tidal-foam-body-morphology-20261015/contact-temporal-audit.md) に保存した。前回GIFは作者step .08秒・4frame間隔の3.125標本/秒で、細かな動きの滑らかさの受理には不足していた。

## 試したことと不採用理由

公開C#でfreshと2個の独立した残留cohortを分け、前成功Historyへ出生時刻・位置・流れ・世代を保存する試作を制作した。残留を新しい前線へ再配置せず、Pause／巻戻し／gap／世代不一致を明示する。Runtime23個は前回と同byte、今回Engine Build0。

| 候補 | 実行結果 | 判定 |
| --- | --- | --- |
| temporal-v1 | C#のusing不足、Shader引数型不一致でCompile拒否 | 失敗原本を保存 |
| temporal-v2 | 未対応Float2 DotでCompile拒否 | 失敗原本を保存 |
| temporal-v3 | Native関数32上限でPrepare拒否 | 新規pack関数を除去して次候補へ |
| temporal-v4 | 近景48frame終了、8frame毎Capture | 長い針・finがあり画質不採用 |
| temporal-v5 | 近景48frame終了、8frame毎Capture | 世代の端点照合・埋没廃止後もwireと後方欠落があり不採用 |
| temporal-v6 | 近景56frame終了、8frame毎Capture | 寿命を延長しても大きな三角帯・wire・後方欠落があり不採用 |

試作は各tileをfresh 9,446V／52,578I、残留各14,508V／67,995I、計38,462V／188,568Iへ分けた。異なるcohort間のtriangle共有はない。ただし**同じcohortの連結meshを列ごとに別のanchorで変形する問題は残った**。後方抽出を320×48へ下げた形態退行もあり、状態を追加しただけで自然な泡にはならなかった。

v4では、補間後の整数世代判定が異世代の中間値を誤受理し得ること、inactive頂点だけを地中へ沈めて連結triangleを引き伸ばす問題をSource監査で確認した。v5で端点の世代／mode一致と出生窓、埋没廃止を追加したが、最終v6でも実画像の破綻が残った。[試作Source監査](../artifacts/tidal-foam-temporal-quality-20261015/temporal-source-review/review-v4.json)参照。

[v6の2.56秒・実1080p](../artifacts/tidal-foam-temporal-quality-20261015/temporal-pilot-v6/consumer/aureole-32.png)と[3.84秒](../artifacts/tidal-foam-temporal-quality-20261015/temporal-pilot-v6/consumer/aureole-48.png)は**不採用の証拠**。近景固定Camera、step .08秒、FreeCameraなし。8frame毎の疎なCaptureでも明らかな欠陥を確認できたため、予定していた近景192／遠景193frameの追加検査は起動しなかった。新しい近遠の時間品質認証や、自然な動きのdemoはない。

## 証拠の範囲と保存点

- 全候補の32入力とRuntime23個を `artifacts/tidal-foam-temporal-quality-20261015/candidate-temporal-v1`〜`v6` に凍結。最終不採用v6 Source SHA-256は `636f89009d511e6a68d070a87c0d91d55afeb85d56b773418107ae650b34376c`。
- CPU状態fixtureは14case／46assertion passed。凍結v6の5個のNative式との照合、Pause／出生／退役／巻戻し等の限定確認で、GPU実行や画質の認証ではない。`contact-state-fixture/result.json` と `product-snapshot-v6.json` を参照。
- `gpu-temporal-check.py` は準備しただけで未実行。成功結果を作っていない。v4／v5／v6の実tensorは残したが、全活動状態の独立GPU照合を完了したとは扱わない。
- 製品の5作者fileだけを凍結rim-v2から戻し、全32入力と23runtimeの一致を [復元receipt](../artifacts/tidal-foam-temporal-quality-20261015/production-restoration.json) で確認した。復元Source SHA-256は `2b374783cd5056c44879c6f60282f5558730e6092133652d1021a7384ce7a00d`。他のセッションの編集は戻していない。
- 保存点は `artifacts/tidal-foam-temporal-quality-20261015/latest-checkpoint.json`。GPU時間・60FPS・参考品質は未認証。保存済み実写写真は静止形態の参考かつGuide入力で、今回の独立した動画比較ではない。新しい実写動画は観察していない。

## 次工程

固定の連結meshを前線へ貼り直す方式をやめ、**world上で泡の密度・厚み・年齢を流し、その時点の場から輪郭とGeometryを作る**。まず一本の進入→着水→引き波を近景で連続して成立させる。供給の全水際対応は保ち、近景だけの孤立patchへ縮小しない。

状態・接触枝・形状抽出を先に分離し、初回は白さや微細気泡を増やさない。自然な残留／排水／孔の切断を確認した後に、同じH／rhoへ光学・近景細部を接続する。この次方式は設計段階で、実装済みではない。
