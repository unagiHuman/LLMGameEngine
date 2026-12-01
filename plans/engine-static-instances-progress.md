# 静的インスタンス S1

2026-12-01。作業ブランチ `codex/static-instances` の基点は `origin/engine` の `66e7d922`。

- `RetainedInstanceSet` と `RenderSceneBuilder.AddRetainedInstances` で、区画と LOD ごとの固定行を同じスナップショットとして再宣言できる。更新は同じ ID の新しいスナップショットを宣言する。境界が検査済みなら集合単位で選別し、境界が曖昧な投影では個別の判定を再利用する。
- Windows Vulkan Forward は、バイト一致した主ビューの行を次のフレームで再利用する。追加ビューは同じ行を束縛するか、断片化した可視列だけを既存のビュー用バッファに写す。詰めた行数・比較 byte・ビューごとの再利用を計測できる。
- SDK に [保持インスタンスの作例](../eng/binary-sdk/examples/retained-instances/README.md) と [Three.js の対応表](../eng/binary-sdk/docs/threejs-map.md#example-171) を追加。GPU1 の既存スロット制約と HDR Forward の GPU2 拒否を維持し、拒否の説明を追加した。

計測、候補 SDK、バイト照合、保持集合と既存の共有バッファの制約は [専用報告](../../../static-instances/s1/report.md) に記録。
