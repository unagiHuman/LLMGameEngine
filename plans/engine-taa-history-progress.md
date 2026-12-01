# 値を更新する場面の TAA 履歴

Windows HDR Forward の主ビューで `ForwardTemporalAntialiasingSettings.AppearancePolicy` を選べる。`PreserveOnValueChange` は色・深度・再投影を保持し、所有者、描画の同一性、カメラカット、主レイヤー、追加ビュー構成の変更で初期化する。作者の History は既存のスコープで処理する。Color Pipeline JSON の schema 42 は保持を選んだ場合だけ使用する。

明示合成の既定は従来のリセット。骨組みでは TAA を有効にしたときだけ保持が既定になる。値変更の履歴は `InspectAppearanceReset`、連続フレームは `InspectColorHistory` と `InspectRenderMotion` で確認できる。

GPU1 Immediate の保持モードでは、ジッターに依存しない追加ビューの CPU 準備を先行させる。主ビューのジッターとモーションは直前の完了フレームから求める。

検証、撮影、速度比較は共通ルートの `artifacts/taa-history/h1/report.md` に記録する。
