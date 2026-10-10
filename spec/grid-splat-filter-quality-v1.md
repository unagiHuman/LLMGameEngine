# 公開Grid splatの有限filter

10.77の探索入口。契約・最小C#例・制限は[前方Grid causticsの「明示の有限鮮鋭filter」](forward-grid-caustics-v1.md)を参照する。

`new GridSplatOptions { Filter = GridSplatFilter.NormalizedQuadratic }`で有限の再構成filterを選ぶ。公開既定は`LinearTent`。旧入口の生成経路を維持し、同じ有限mass／残差検査を使う。非負・sum1は一次momentや格子未解像の波の再現を保証しない。実画面・時間品質とGPU費用で採用を判断する。実Scene結果は[進捗10.77](../plans/ocean-quality-stability-progress.md)へ記録する。
