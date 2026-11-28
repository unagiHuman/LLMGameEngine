# エンジン固定 GPU 費用 P1

基点 `d5bfd478` と公開 SDK `20261127-230514-d5bfd47` を使用した。対象は Windows Vulkan の C2、渓流、SDK の既定 skeleton。確認・計測・統合の結果は[専用報告](../artifacts/fixed-gpu-cost/p1/report.md)に記録する。

`ENGINE_GPU_PROFILE_DIRECTORY` に加えて `ENGINE_GPU_PROFILE_VIEWS=1` を指定すると、producer の `detailTimestamps` に主ビュー・追加 2D ビュー・画像 UI・共有転送の GPU 区間が出る。オフスクリーンビューの値は不透明パスの内訳なので、フレーム合計に重ねて足さない。

- 標準のバイリニア拡縮と UI pack を同一 dispatch にまとめ、公開診断用の拡縮後 float4 は保持する。明示した空間アップスケーラや保存済みプログラムは従来の経路を使う。候補の証明は従来の拡縮と pack を再生し、一時予算と有限性検査を維持する。
- 同じ extent の GPU1 共有画像に、packed RGBA8 を直接コピーする。画像 UI 合成やサイズ変換を伴うフレームは既存の経路を使う。共有画像の format、所有権移譲、semaphore と fence の契約は共通。
- 追加 2D ビューは未公開の Object ID をクリア・保存せず、保持指定のない深度を保存しない。カラー、深度テスト、既存の材質パイプラインは共通。

## P2

基点は `f2d0f879`、公開 SDK は `20261128-020059-f2d0f87`。C2、渓流、skeleton の主ビューを描画別に測定した。C2 の移動では主ビュー4.23 msのうち地形の draw が4.02 msを占めた。同じ形状を標準材質で描く測定用コピーでは地形0.35 msだった。 [計測・検証・公開記録](../artifacts/fixed-gpu-cost/p2/report.md)

- `ENGINE_GPU_PROFILE_DRAWS=1` で描画別 GPU 時刻、`ENGINE_GPU_PROFILE_DRAW_COVERAGE=1` も指定すると対応 GPU で深度を通過したサンプル数を記録する。いずれも GPU1 診断。 [GPU プロファイル仕様](../spec/gpu-profile-output-v2.md)
- Windows Vulkan Forward の標準フル解像度パスは `ENGINE_RENDER_FUSE_TONE_FXAA=1` で tone と FXAA、`ENGINE_RENDER_FUSE_EXTRACT_BLOOM=1` で HDR 抽出と Bloom を同一 dispatch にできる。既定は両方オフ。tone の後の値を FXAA の近傍で読み、抽出後の HDR と tone の中間面も書き出す。中間面を別のパスや History が読む構成、開発の非有限検査、旧 SDK のシェーダーセットは既存経路を使う。

## S4b

Windows Vulkan Forward は、対応する tone＋FXAA と HDR 抽出＋Bloom を既定で融合する。個別に従来の dispatch へ戻すには、起動前に `ENGINE_RENDER_FUSE_TONE_FXAA=0`、`ENGINE_RENDER_FUSE_EXTRACT_BLOOM=0` を指定する。対応しない構成は自動で従来経路を使う。 [計測・画像・公開記録](../artifacts/shader-budget/s4b/report.md)
