# Live 作者コードのコンパイル最適化

2026-10-15。対象は `Engine.Rendering.Live.RenderLiveCompiler` が標準 C# 作者 Module を CoreCLR 上で動的に生成する工程。GPU Shader compiler の最適化、Host のビルド構成、NativeAOT とは別の指定である。

`ENGINE_RENDER_LIVE_OPTIMIZATION=release` を **Live 起動前**に設定すると、作者 Assembly に Roslyn の `OptimizationLevel.Release` を使う。未設定・空白・`debug` は従来の Debug。大文字小文字と前後空白は許容し、他の値は `LIVE_OPTIMIZATION_MODE` と共に具体的に拒否する。最適化の指定は compiler の構築時に一度読み、その instance の途中で環境変数を変更しても適用しない。

Debug の Source hash の prefix と既存の cache identity は従来と同じ byte を維持する。Release は prefix 内の `Debug` を `Release` へ変え、同じ本文でも cache identity を区別する。ソースファイル path／byte、Module 契約など既存の hash 要素を外さない。同 mode・同入力の emission は再利用するが、候補の ALC／Module instance は毎回 fresh に生成する。

両 mode で portable PDB と C# ファイル／行／列の compiler 診断を生成する。Release でも syntax／型検査、契約検査、候補失敗時の旧 Module 保持を維持する。ただし optimized code の debugger の step／局所変数の観察は Debug と同じにはならない。デバッグ時は明示的に `debug` を使う。

これは更新後の作者コードの **実行速度**を改善する選択肢であり、すべてのビルド／Reload 待ち時間を短縮する保証ではない。Compiler の検査を省く指定でも、GPU 出力検査を無効化する指定でもない。測定 run は source、runtime、mode、Camera、clock、解像度を一緒に記録する。

ShoreFoamLab の適用・実測・対象製品・限定検査は [制作と性能の進捗](../plans/shore-foam-detail-performance-progress.md)を参照する。
