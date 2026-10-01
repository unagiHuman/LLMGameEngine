# ADR 0007: P6のWindows制作基盤と限定ゲーム

2026-10-01作成、2026-10-02（日本時間）更新。状態: Windows先行の実装受入と証拠保存を完了。保存Source `7cb0996` の新規clone両Runtime/実GPU・同Source hosted CPU CI、独立監査・証拠ZIP全entryの再展開照合が成功した。ユーザーがP6 W65〜W76への着手を指定した。全Target G7は未認証。

W1〜W28の保存Source `4f2dfd4`を基点に、描画・ゲーム基盤を新公開moduleへ分ける。既存renderer/Course/Reloadのgoldenを維持する。CPU Engine.RenderingはGraph/材料/mesh/skin/extractionの契約、Vulkanは実描画、Engine.GameplayはQ32.32のState/input/save/UI/asset契約、Windows adapterはOS入力/PCM/controlを持つ。ゲームSampleだけがraw Stateをfloatへ変換する。

原計画W65のW64依存、W68の汎用Physics、W71のMobile Hostは未達。Windowsで先行可能な部分を実装し、G5/G6や全Target G7の通過は主張しない。Gravity Gateは新たな1 dynamic sphereとfloor/static AABBの限定物理を使う。旧kinematic courseの改名で物理ゲームと扱わない。整数sqrt・closest point・sphere完全Stateを新契約に閉じ、general world/jobs/CCD/rotationは未実装として残す。

描画は単一graphics queue・一frame同期でShadow/Forward/Copyを実行する。opaque glTF metallic-roughnessの限定subset、CPU skin、実instancing、Color/Depth/ObjectIdとresource provenanceを受入する。Shadow MobilePreviewはWindows上の品質設定で、Mobile実機と区別する。先に凍結した[P6受入](../spec/p6-windows-acceptance.md)・[数値/描画詳細](../spec/p6-contract-details-v1.md)の独立基準で判定する。

ゲームは公開APIだけを使う別projectとtemplateから実buildし、CoreCLR/NativeAOTを確認する。Win32/PCM自動検証は人間の操作・可聴評価・実controller/touchの操作認証を含まない。初回visual captureはcandidate baseline、比較と採用を分け、承認済みbaselineへの昇格にはユーザー承認を必要とする。

formal Sourceはlocked restoreとfresh cloneの実GPU・同Source hosted CPU CI・独立原データ照合で保存する。今回の成功を、未実行Target・旧G2未測定やlog予算未達の解消として扱わない。
