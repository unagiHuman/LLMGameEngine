# Three.js G10a-3 の作業経過

基点は origin/engine `f7c15a4b` と公開 SDK `20261126-200453-f7c15a4`。

- Windows Forward の異方性 GGX と UV0 接線の生成、Belcour の薄膜干渉、クリアコート・鏡面反射の画像マップを C#、Scene JSON、glTF の既定アダプターに接続した。
- Windows HDR Forward の lit GLSL に、物理フィールドを出力する明示 API を追加した。
- 実機、r187 の比較、検証と公開は[専用報告](../artifacts/threejs-physical-extras-3/report.md)を参照。

[材質仕様](../spec/forward-physical-extras-v1.md)
