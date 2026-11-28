# B-2 のフレーム費用

基点は `origin/engine` の `635ac419` と公開SDK `20261128-094323-635ac41`。項目1の実行記録、比較表、統合、公開、残作業は[専用報告](../artifacts/frame-cost-b2/f1/report.md)に記録する。

`validate-assets-scene-uniforms` には主ビューのインスタンス抽出と並べ替え、追加ビューの可視性判定とインスタンス転送、主インスタンス転送が含まれる。B-2 の反射ビューは `PreparedRenderWorld.Extract` の全頂点走査を使う。主ビューの通常の色描画には既存の可視性判定が効く。画面外のインスタンスは共有リストの末尾に加わり、影の描画とインスタンス転送の対象に残る。場面の契約検査と mesh・材質の準備は、GPU 計測出力上では前の区間にある。

項目1の調査用に、同期 Vulkan Forward の `ENGINE_GPU_PROFILE_SCENE=1` で準備の部分区間、投入インスタンス数、カラー draw 数、カメラとシーンライトの影の draw 数およびインスタンス数を出力できる。計測の入力・計算・読み方は[GPU計測仕様](../spec/gpu-profile-output-v2.md)を参照。

## 第2回

主ビューと追加ビューでは、メッシュを転送したときに求めたローカル境界でクリップ座標を判定する。境界がクリップ面をまたぐ場合は従来の頂点判定で描画順と可視性を決める。影ではカスケード固有の投影を使い、側面の外に完全に収まる静的なキャスターを省く。カメラの外でも影の投影に入るキャスターは描く。動く頂点や生成ジオメトリを含む影は既存経路を使う。未計測の結果を含む確認状況は[第2回の報告](../artifacts/frame-cost-b2/f2/report.md)に記録する。

`RenderSceneBuilder.AddInstance`／`AddInstances` の `frustumCulled: false` で、該当インスタンスをビューと影の提出に残せる。直接 `ForwardScene` を組む場合は `ForwardInstance.DisableFrustumCulling` を指定する。既存の `ENGINE_GPU_PROFILE_SCENE=1` は影ごとの `culledInstances` を出す。

## 第3回

GPU1 の `BeginPresent` で反射などの追加ビューを送信し、次フレームの CPU 準備と重ねられるようにした。ビューの検査結果の確定と一時デスクリプターの復元は所有側のフェンス後に行う。プロファイルでも送信とフェンス待ちを区別する。計測、画像、互換性、統合と公開は[第3回の報告](../artifacts/frame-cost-b2/f3/report.md)に記録する。

## 第4回

GPU1 Forward の提示が、所有済みの `RenderSceneFrame` をフェンス完了まで参照する。GPU側にあるメッシュは、検証済みの同一参照が続く間、頂点とindexの再比較を省く。追加ビュー・環境・照明・HUD・名前付き材質の変更は、それぞれ変更された値と依存関係を検査する。計測、画像、保存IR、互換性、公開と残作業は[第4回の報告](../artifacts/frame-cost-b2/f4/report.md)に記録する。

B-2 の同一GPUクロックの組で、視点1は32.35→24.63 ms、視点4は29.04→22.09 ms、視点9は30.94→22.73 ms。ホストの待機、影のalpha評価、post中間面、開発計測は次の工程に残る。
