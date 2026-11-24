# glTF の UV 回転と法線マップの向き

2026-11-24。共通ルートの `plans/engine-gltf-orientation-workorder.md` に沿って、Khronos の TextureTransformTest、NormalTangentTest、NormalTangentMirrorTest と Three.js r187 の既定ローダーを比較した。

Windows Forward の標準マップは、正の回転角で左上原点のサンプル座標の +U を −V へ回す。接線を省いた場合は法線マップの +Y が V の減る向きに合うよう補正する。静的・骨格付き glTF は同じ標準マップを使用する。渡された TANGENT の W と、既存の保存形式は従来の扱いを維持する。

SDK に回転先の色と、通常・鏡像 UV の法線照明を検査する自作 GLB の生成を追加した。`eng/verify-gltf-orientation.ps1` で配布 SDK から生成した製品を実 GPU で検査できる。Three.js の回転中心と軸別 repeat の移植式は SDK の標準 PBR 作例に記載した。

画像、byte 照合、確認の範囲、統合と SDK 公開は [専用報告](../artifacts/gltf-orientation/report.md)を参照。
