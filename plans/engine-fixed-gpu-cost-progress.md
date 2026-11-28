# エンジン固定 GPU 費用 P1

基点 `d5bfd478` と公開 SDK `20261127-230514-d5bfd47` を使用した。対象は Windows Vulkan の C2、渓流、SDK の既定 skeleton。確認・計測・統合の結果は[専用報告](../artifacts/fixed-gpu-cost/p1/report.md)に記録する。

`ENGINE_GPU_PROFILE_DIRECTORY` に加えて `ENGINE_GPU_PROFILE_VIEWS=1` を指定すると、producer の `detailTimestamps` に主ビュー・追加 2D ビュー・画像 UI・共有転送の GPU 区間が出る。オフスクリーンビューの値は不透明パスの内訳なので、フレーム合計に重ねて足さない。

- 標準のバイリニア拡縮と UI pack を同一 dispatch にまとめ、公開診断用の拡縮後 float4 は保持する。明示した空間アップスケーラや保存済みプログラムは従来の経路を使う。候補の証明は従来の拡縮と pack を再生し、一時予算と有限性検査を維持する。
- 同じ extent の GPU1 共有画像に、packed RGBA8 を直接コピーする。画像 UI 合成やサイズ変換を伴うフレームは既存の経路を使う。共有画像の format、所有権移譲、semaphore と fence の契約は共通。
- 追加 2D ビューは未公開の Object ID をクリア・保存せず、保持指定のない深度を保存しない。カラー、深度テスト、既存の材質パイプラインは共通。
