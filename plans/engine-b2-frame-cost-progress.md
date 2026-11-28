# B-2 のフレーム費用

基点は `origin/engine` の `635ac419` と公開SDK `20261128-094323-635ac41`。項目1の実行記録、比較表、統合、公開、残作業は[専用報告](../artifacts/frame-cost-b2/f1/report.md)に記録する。

`validate-assets-scene-uniforms` には主ビューのインスタンス抽出と並べ替え、追加ビューの可視性判定とインスタンス転送、主インスタンス転送が含まれる。B-2 の反射ビューは `PreparedRenderWorld.Extract` の全頂点走査を使う。主ビューの通常の色描画には既存の可視性判定が効く。画面外のインスタンスは共有リストの末尾に加わり、影の描画とインスタンス転送の対象に残る。場面の契約検査と mesh・材質の準備は、GPU 計測出力上では前の区間にある。

項目1の調査用に、同期 Vulkan Forward の `ENGINE_GPU_PROFILE_SCENE=1` で準備の部分区間、投入インスタンス数、カラー draw 数、カメラとシーンライトの影の draw 数およびインスタンス数を出力できる。計測の入力・計算・読み方は[GPU計測仕様](../spec/gpu-profile-output-v2.md)を参照。
