# Three.js G10a-2 の作業経過

origin/engine 2c5b0bb5 と公開 SDK 20261126-185337-2c5b0bb を基点とした。

- Windows HDR Forward に不透明 HDR 色の mip を使うスクリーン空間の透過、ローカル厚さと体積の吸収を追加した。
- Charlie 分布を使う布の sheen と、色・粗さのマップを追加した。
- C# の ForwardPbrMaps、Scene JSON、glTF の既定アダプター、SDK の Three.js 対応表に接続した。
- 今回の実機比較、候補拒否、性能と公開の記録は[専用報告](../artifacts/threejs-physical-extras-2/report.md)を参照。異方性、薄膜干渉、クリアコートと鏡面反射の画像マップ、lit GLSL の拡張出力、dispersion は残る。

[材質仕様](../spec/forward-physical-extras-v1.md)
