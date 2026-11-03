# GPU frame 私有コピーの検査証明（2026-11-03）

`RenderSceneFrame` の完全検証済み私有 mesh／instance receipt を、GPU2 owner の私有コピーに対して再利用する。mesh の metadata と全 payload byte の一致、現在 Camera・budget、instance の参照と既存の World／Camera 証明を確認し、成立しない場合は完全走査する。[契約](../spec/render-owned-validation-copy-v1.md)。公開 mutable 入力は従来どおり完全検査する。

CoreCLR の moving-camera preparation probe は155条件成功。完全 validator を oracle に非有限 vertex、index、provenance、normal、変換 overflow、instance、material、変更済み正常 copy、失敗後の旧 frame、異なる入力への proof 使用拒否を確認した。初回 probe の overflow fixture は入力が実際には overflow しなかったため失敗原本を保持し、正しい fixture で再実行した。render-thread CPU 確認は成功。GPU2 の実画面測定・基準との比較、統合前GPU1／GPU2全 frame 一致、統合・公開の成否は共通 root の `artifacts/ocean-gpu/stage16/report.md` を参照。入力検査・History・所有権・frames in flight・Present mode は維持し、長期60 FPS・全 Scene／Target の受理は含まない。
