# DeferredのHistory初期化・診断staging再利用 v2

2026-10-05。ユーザーの再依頼「Deferred全体のGPU時間計測とメモリ削減」に対応する事前範囲。[v1](deferred-performance-and-memory-v1.md)の108MiB削減を維持し、最新の3 Cascade Shadow＋AO／SSR／4 History構成を計測する。実測・失敗結果は[進捗](../plans/deferred-performance-and-memory-progress.md)へ記録する。

## 維持する公開契約

同じowned DPV5／Shader製品、Scene／Camera、任意G-buffer packing、作者Uniform、16公開Tensor、8本のHistory read／write buffer、GPU出力の必要時取得を維持する。画質・解像度・効果・Pass順・Historyの保持期間を変更しない。通常Drawの画像readback／CPU画像転送は0。Forwardは既存経路を維持する。

## 変更範囲

- Deferredの非zero History初期化は、初期float4のraw16bytesをuploadし、GPU上の各History bufferへコピーする。同じ初期値のseedを共有し、独立したdisjoint buffer copyとTransfer依存で最後のpixelまで展開する。zero初期値は従来のfillを維持する。従来の `Vector4.Zero` 比較によるsigned-zeroの扱いも変更しない。
- Resetの成功したFence完了後にseedを解放し、失敗時は既存poison／terminal teardown規約に従う。`LastColorHistoryInitialization()` は実upload bytes／allocation、Reset前・upload中・解放後の現在allocation、対象buffer数・bytes、copy／fill数・完了submissionを返す。constructor途中の観測と完全構築後のwarm Resetを区別する。
- DeferredのGeometry／Lighting／Guide／Shadowの要求時診断stagingをRenderer所有のTensor／History readback poolへ統合する。各取得はGPU完了後に独立CPU配列へコピーし、次の要求へ再利用する。公開GPU出力は共有・上書きしない。完全ColorとDepth／IDの同時診断用stagingは別に保持する。新しい `ReadDeferredGuides` は専用Guide producerの既存ROI契約へ接続する。
- Deferredで使わない旧Forward UI vertex bufferを16bytesのplaceholderへ縮小する。通常Pipeline UIのbuffer／描画は維持する。
- History／Motion付きDeferredの公開 `DrawPipeline`／`DrawComposition` 完了metadataと入力を私有copyで保持し、後続の同じ入力の完全Development Captureをcopy-onlyへ接続する。再描画によるHistory advanceを防ぎ、値変更・新描画・Resetで保持cacheを無効化する。保持入力と異なるMesh／Materialの未通知変更は既存の `RELOAD_UNANNOUNCED_ASSET` で拒否する。Consoleの共有Draw経路へ毎frameの全入力copyは追加しない。
- 全GPU計測はowned宣言からGeometry、各Cascade Shadow、Lighting、必要Guideの期待Pass IDを取得し、同submissionの複数map／LightingをQuery順の完了差分で集計する。各mapとShadow合計、Post、区間合計、全spanを区別する。

比較用の `ENGINE_DEFERRED_LEGACY_HISTORY_INITIALIZATION=1` と `ENGINE_DEFERRED_LEGACY_DIAGNOSTIC_STAGING=1` は前回までのfull upload／producer別staging・旧UI容量を再現する。旧 `ENGINE_DEFERRED_LEGACY_ALLOCATIONS` は両条件で未設定とし、v1の削減を維持する。DPV／Shader ABI／ゲーム保存schemaを変更しない。

## 今回の確認と容量の意味

CoreCLR／NativeAOTのbounded Direct比較で4frameの全Color／Depth／ID／互換Shadow、16Tensor、4History、各ROIのraw値を比較する。保持取得の非advance、pool再利用、warm Reset後の全initial raw／非2冪の末尾、8handleの維持、GPU回収を確認する。

別の1080p Direct比較は1frameだけ描き、通常allocation、256×256のHDR／Guide／Geometry ROIと最大Tensor／4History読出後の現在allocation、warm Resetの一時upload容量を測る。必要raw hashとReset全pixel比較、正常回収を保存する。通常容量の削減は小さな未使用UIのみで、約63MiBの初期化upload削減や診断pool削減を常駐VRAM削減と称しない。

最新owned Cascade構成を実Consoleへ適用し、CoreCLR before／after、NativeAOT afterを2秒warmup＋6秒で計測する。全実frameのraw Query・実Pass ID・submissionとconsumer Presentを対応付け、通常画像転送0、GPU／共有handle回収を確認する。短時間の平均Present回数を安定60FPSや物理scanoutの認証へ広げない。

新しいworkspace内runへ出力し、既存証拠を保持する。Build／GPUは排他。関連する検査が通ったら追加の全旧回帰・Clone／CI・正式保存点監査は行わず、結果と制約を記載する。
